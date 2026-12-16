#!/usr/bin/env bash
# Publish-AndroidPatch.ps1 的远端操作（ssh <别名> sudo -n bash -s -- <命令> <发布根> ...）。
# 发布根下只有入口 entry.json 可替换；releases/ 下的文件写入后不再覆盖，同名不同内容即拒绝（同号异物）。
#   inspect <根> <端口>                      根目录归属、HTTP 服务与端口监听
#   place   <根> <暂存目录>                   先整批检查冲突，再落盘；release.json 最后落盘
#   swap    <根> <入口键> <临时文件> <期望 sha256|absent>   入口比较后替换（flock 串行）
#   serve   <根> <端口> <patch-http.py 临时路径>            安装并启动只读 HTTP 服务
set -euo pipefail
cmd=$1
root=$2
marker="$root/dgame-patch-store.marker"

claim_root() {
    if [ -f "$marker" ]; then return; fi
    if [ -d "$root" ] && [ -n "$(ls -A "$root")" ]; then echo "foreign $root 非空且没有发布目录标记"; exit 4; fi
    install -d -m 755 "$root"
    : > "$marker"
}

case "$cmd" in
inspect)
    port=$3
    if [ -f "$marker" ]; then echo "root ours"
    elif [ -d "$root" ] && [ -z "$(ls -A "$root")" ]; then echo "root empty"
    elif [ -d "$root" ]; then echo "root foreign"
    else echo "root absent"; fi
    echo "service $(systemctl is-active dgame-patch-http 2>/dev/null || true)"
    echo "listen $(ss -ltnH "( sport = :$port )" | wc -l)"
    ;;
place)
    staging=$3
    claim_root
    conflicts=0
    while IFS= read -r -d '' file; do
        rel=${file#"$staging"/}
        target="$root/$rel"
        if [ -e "$target" ] && ! cmp -s "$file" "$target"; then echo "conflict $rel"; conflicts=1; fi
    done < <(find "$staging" -type f -print0)
    if [ "$conflicts" -ne 0 ]; then rm -rf "$staging"; exit 5; fi
    written=0; same=0
    place_one() {
        local rel=${1#"$staging"/} target
        target="$root/$rel"
        if [ -e "$target" ]; then same=$((same + 1)); return; fi
        install -D -m 644 "$1" "$target.part"
        mv -n "$target.part" "$target"
        written=$((written + 1))
    }
    while IFS= read -r -d '' file; do place_one "$file"; done < <(find "$staging" -type f ! -name release.json -print0 | sort -z)
    while IFS= read -r -d '' file; do place_one "$file"; done < <(find "$staging" -type f -name release.json -print0)
    rm -rf "$staging"
    echo "placed $written $same"
    ;;
swap)
    key=$3; tmp=$4; expected=$5
    claim_root
    exec 9>"$root/.entry.lock"
    flock -w 10 9
    current=absent
    if [ -f "$root/$key" ]; then current=$(sha256sum "$root/$key" | cut -d' ' -f1); fi
    if [ "$current" != "$expected" ]; then rm -f "$tmp"; echo "changed $current"; exit 3; fi
    install -D -m 644 "$tmp" "$root/$key.part"
    mv -f "$root/$key.part" "$root/$key"
    rm -f "$tmp"
    echo "swapped"
    ;;
serve)
    port=$3; script=$4
    claim_root
    install -D -m 755 "$script" /usr/local/lib/dgame-patch/patch-http.py
    rm -f "$script"
    cat > /etc/systemd/system/dgame-patch-http.service <<UNIT
[Unit]
Description=DGame patch HTTP (read-only, TCP $port)
After=network-online.target

[Service]
ExecStart=/usr/bin/python3 /usr/local/lib/dgame-patch/patch-http.py --root $root --port $port
DynamicUser=yes
ProtectSystem=strict
ProtectHome=yes
PrivateTmp=yes
NoNewPrivileges=yes
ReadOnlyPaths=$root
Restart=on-failure

[Install]
WantedBy=multi-user.target
UNIT
    systemctl daemon-reload
    systemctl enable dgame-patch-http >/dev/null 2>&1
    systemctl restart dgame-patch-http
    sleep 1
    echo "service $(systemctl is-active dgame-patch-http || true)"
    echo "listen $(ss -ltnH "( sport = :$port )" | wc -l)"
    ;;
*)
    echo "unknown $cmd"; exit 2 ;;
esac
