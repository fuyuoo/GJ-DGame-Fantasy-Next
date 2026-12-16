// Test-AndroidPatch.ps1 用的本机模拟 COS 端点（只监听 127.0.0.1）：按 COS 请求签名（q-sign-algorithm=sha1）独立验签，
// 公有读、私有写；带签名的列目录与 DELETE 默认 403（与目标权限一致，可改开关模拟权限过宽）。
// PUT 认 x-cos-forbid-overwrite 与 Content-MD5，不理会 If-Match（与真实桶实测一致）。另有中断与写后回读失败注入。
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace DGame.PatchTest
{
    public sealed class CosMock : IDisposable
    {
        private sealed class Item
        {
            public byte[] Body;
            public string ETag;
            public Dictionary<string, string> Headers;
        }

        private readonly string _id;
        private readonly string _key;
        private readonly HttpListener _listener = new HttpListener();
        private readonly Dictionary<string, Item> _objects = new Dictionary<string, Item>();
        private readonly object _gate = new object();

        public string Endpoint { get; private set; }
        public bool AllowList;
        public bool AllowDelete;
        public bool AnonymousListRoot;
        // 成功写入这么多个对象后，其余 PUT 返回 500（-1 不注入）。
        public int FailPutAfter = -1;
        // 写后回读失败：这个键每被 PUT 一次，之后的 FailReadbackCount 次 GET 返回 500。
        public string FailReadbackKey;
        public int FailReadbackCount;
        private int _readbackArmed;
        public int Puts;
        public readonly List<string> Log = new List<string>();
        public readonly List<string> Rejected = new List<string>();

        public CosMock(string secretId, string secretKey)
        {
            _id = secretId;
            _key = secretKey;
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            Endpoint = "http://127.0.0.1:" + port;
            _listener.Prefixes.Add(Endpoint + "/");
            _listener.Start();
            new Thread(Loop) { IsBackground = true }.Start();
        }

        public bool Has(string key) { lock (_gate) return _objects.ContainsKey(key); }
        public string Header(string key, string name) { lock (_gate) return _objects.TryGetValue(key, out var i) && i.Headers.TryGetValue(name, out var v) ? v : null; }
        public byte[] Body(string key) { lock (_gate) return _objects.TryGetValue(key, out var i) ? i.Body : null; }
        public void Put(string key, byte[] body) { lock (_gate) _objects[key] = new Item { Body = body, ETag = Md5Hex(body), Headers = new Dictionary<string, string>() }; }
        public string[] Keys(string prefix) { lock (_gate) return _objects.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).OrderBy(k => k, StringComparer.Ordinal).ToArray(); }

        private void Loop()
        {
            while (_listener.IsListening)
            {
                HttpListenerContext context;
                try { context = _listener.GetContext(); } catch { return; }
                try { Handle(context); } catch { context.Response.StatusCode = 500; }
                try { context.Response.Close(); } catch { }
            }
        }

        private void Handle(HttpListenerContext context)
        {
            var request = context.Request;
            var response = context.Response;
            string raw = request.RawUrl;
            int q = raw.IndexOf('?');
            string path = q < 0 ? raw : raw.Substring(0, q);
            string key = Uri.UnescapeDataString(path.TrimStart('/'));
            byte[] body;
            using (var ms = new System.IO.MemoryStream()) { request.InputStream.CopyTo(ms); body = ms.ToArray(); }
            string auth = request.Headers["Authorization"];
            bool signed = auth != null;
            int status;
            byte[] payload = null;
            if (signed && !Verify(request, path, auth, body)) status = 403;
            else status = Route(request.HttpMethod, key, signed, request, body, response, out payload);
            response.StatusCode = status;
            if (payload != null) response.OutputStream.Write(payload, 0, payload.Length);
            lock (_gate) Log.Add(request.HttpMethod + " " + (key.Length == 0 ? "/" : key) + " " + status);
        }

        private int Route(string method, string key, bool signed, HttpListenerRequest request, byte[] body, HttpListenerResponse response, out byte[] payload)
        {
            payload = null;
            lock (_gate)
            {
                if (key.Length == 0)
                {
                    if (method != "GET") return 405;
                    return (signed ? AllowList : AnonymousListRoot) ? 200 : 403;
                }
                switch (method)
                {
                    case "GET":
                    case "HEAD":
                        if (method == "GET" && key == FailReadbackKey && _readbackArmed > 0) { _readbackArmed--; return 500; }
                        if (!_objects.TryGetValue(key, out var item)) return 404;
                        response.Headers["ETag"] = "\"" + item.ETag + "\"";
                        foreach (var h in item.Headers)
                            if (h.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)) response.ContentType = h.Value;
                            else response.Headers[h.Key] = h.Value;
                        if (method == "GET") payload = item.Body;
                        return 200;
                    case "PUT":
                        if (!signed) return 403;
                        if (FailPutAfter >= 0 && Puts >= FailPutAfter) return 500;
                        string md5 = request.Headers["Content-MD5"];
                        if (md5 != null && md5 != Convert.ToBase64String(MD5.HashData(body))) return 400;
                        if (request.Headers["x-cos-forbid-overwrite"] == "true" && _objects.ContainsKey(key)) return 409;
                        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        foreach (string name in request.Headers.AllKeys)
                            if (name.Equals("Cache-Control", StringComparison.OrdinalIgnoreCase) || name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase) || name.StartsWith("x-cos-meta-", StringComparison.OrdinalIgnoreCase))
                                headers[name] = request.Headers[name];
                        _objects[key] = new Item { Body = body, ETag = Md5Hex(body), Headers = headers };
                        Puts++;
                        if (key == FailReadbackKey) _readbackArmed = FailReadbackCount;
                        response.Headers["ETag"] = "\"" + _objects[key].ETag + "\"";
                        return 200;
                    case "DELETE":
                        if (!signed || !AllowDelete) return 403;
                        _objects.Remove(key);
                        return 204;
                }
                return 405;
            }
        }

        // 独立验签：所有 x-cos-*、Content-MD5 与 Host 都必须在签名头列表里。
        private bool Verify(HttpListenerRequest request, string path, string auth, byte[] body)
        {
            var parts = auth.Split('&').Select(p => p.Split(new[] { '=' }, 2)).Where(p => p.Length == 2).ToDictionary(p => p[0], p => p[1]);
            string Get(string n) => parts.TryGetValue(n, out var v) ? v : "";
            if (Get("q-sign-algorithm") != "sha1" || Get("q-ak") != _id) return Reject("ak");
            string keyTime = Get("q-key-time");
            var span = keyTime.Split(';');
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (span.Length != 2 || long.Parse(span[0]) > now || long.Parse(span[1]) < now) return Reject("time");
            var headerList = Get("q-header-list").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string name in request.Headers.AllKeys)
            {
                string lower = name.ToLowerInvariant();
                if ((lower.StartsWith("x-cos-") || lower == "content-md5" || lower == "host") && !headerList.Contains(lower)) return Reject("unsigned " + lower);
            }
            var query = new Dictionary<string, string>();
            string raw = request.RawUrl;
            int q = raw.IndexOf('?');
            if (q >= 0)
                foreach (var pair in raw.Substring(q + 1).Split('&').Where(s => s.Length > 0))
                {
                    var kv = pair.Split(new[] { '=' }, 2);
                    query[Uri.UnescapeDataString(kv[0]).ToLowerInvariant()] = kv.Length > 1 ? Uri.UnescapeDataString(kv[1]) : "";
                }
            var paramList = Get("q-url-param-list").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            string Join(IEnumerable<string> names, Func<string, string> value) => string.Join("&", names.OrderBy(n => n, StringComparer.Ordinal).Select(n => n + "=" + Uri.EscapeDataString(value(n))));
            string httpString = request.HttpMethod.ToLowerInvariant() + "\n" + path + "\n"
                + Join(paramList, n => query.TryGetValue(n, out var v) ? v : "") + "\n"
                + Join(headerList, n => request.Headers[n] ?? "") + "\n";
            string toSign = "sha1\n" + keyTime + "\n" + Hex(SHA1.HashData(Encoding.UTF8.GetBytes(httpString))) + "\n";
            string signKey = Hex(HMACSHA1.HashData(Encoding.UTF8.GetBytes(_key), Encoding.UTF8.GetBytes(keyTime)));
            string expected = Hex(HMACSHA1.HashData(Encoding.UTF8.GetBytes(signKey), Encoding.UTF8.GetBytes(toSign)));
            return expected == Get("q-signature") || Reject("signature");
        }

        private bool Reject(string reason) { lock (_gate) Rejected.Add(reason); return false; }
        private static string Hex(byte[] bytes) => Convert.ToHexString(bytes).ToLowerInvariant();
        private static string Md5Hex(byte[] body) => Hex(MD5.HashData(body));

        public void Dispose() { try { _listener.Stop(); _listener.Close(); } catch { } }
    }
}
