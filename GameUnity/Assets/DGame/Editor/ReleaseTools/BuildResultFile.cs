using System;
using System.IO;
using System.Threading;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace DGame
{
    /// <summary>
    /// 把一次构建的结果写成 build-result.json：BuildReport 摘要和第一条错误（#367 R4）。出包脚本在失败时打印它，不用再翻 Editor 日志。
    /// </summary>
    public static class BuildResultFile
    {
        /// <summary>执行构建并写结果，返回构建是否成功；构建抛出的异常写进结果后照样抛出。</summary>
        public static bool Run(string path, Func<bool> build)
        {
            bool ok = false;
            string firstError = null;
            // 构建有一部分在别的线程打日志。
            void OnLog(string message, string stackTrace, LogType type)
            {
                if (type != LogType.Log && type != LogType.Warning)
                {
                    Interlocked.CompareExchange(ref firstError, message, null);
                }
            }

            ReleaseTools.LastPlayerSummary = null;
            Application.logMessageReceivedThreaded += OnLog;
            try
            {
                return ok = build();
            }
            catch (Exception e)
            {
                firstError ??= $"{e.GetType().Name}: {e.Message}";
                throw;
            }
            finally
            {
                Application.logMessageReceivedThreaded -= OnLog;
                var summary = ReleaseTools.LastPlayerSummary;
                File.WriteAllText(path, new JObject
                {
                    ["ok"] = ok,
                    ["summary"] = summary == null ? null : new JObject
                    {
                        ["platform"] = summary.Value.platform.ToString(),
                        ["result"] = summary.Value.result.ToString(),
                        ["errors"] = summary.Value.totalErrors,
                        ["warnings"] = summary.Value.totalWarnings,
                        ["seconds"] = (int)summary.Value.totalTime.TotalSeconds,
                    },
                    ["firstError"] = firstError,
                }.ToString());
            }
        }
    }
}
