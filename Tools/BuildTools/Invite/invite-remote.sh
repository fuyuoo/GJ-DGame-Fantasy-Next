#!/usr/bin/env bash
# 云端内测服务的远端操作（#287），由 Tools/BuildTools/Deploy-Invite.ps1 经 ssh 以 sudo 调用。
# 用法：invite-remote.sh <根目录> <游戏单元> <数据库单元> <数据库端口> <动作> [参数...]
#   inspect <接入方式>      只读核对：根目录、单元、端口占用、能否取到对外绑定地址（Preview 与 Upload 前调用，不写任何东西）
#   upload <版本名>         把 /tmp/<版本名>.tgz 解到版本目录并核对摘要，不动正在跑的服务；不符时不留半份，同名版本不覆盖
#   install <版本名> <接入方式> <入口地址> <目标发布号> <代次>
#                           切到主机上已有的版本并重启（数据库、签发材料已存在时保留）；先核对摘要，以及版本里的目标发布号和代次，不过就什么都不改
#                           接入方式 tailscale 绑隧道地址；public 绑出网网卡的内网地址（公网经 NAT 映射，明文，#282 偏差）
#   status                  服务状态、PID、内存、监听范围与当前版本
#   sample <秒数>           每秒采样游戏与数据库进程的 CPU 节拍和常驻内存、主机可用内存，结束时报告期间的错误日志条数与重启次数
#   backup                  导出内测库到备份目录，打印归档名、大小、摘要和各集合文档数
#   restore-check <归档名>  把归档恢复到临时隔离实例的另一组库，与备份时的文档数和确认序号比对后删除临时实例
#   stop | start            停止游戏单元（数据库单元保持运行）/ 启用并启动两个单元（撤回后恢复也用它）
#   withdraw                撤回：先备份内测库（数据库在运行时），再停止并停用游戏与数据库单元，保留版本、数据和备份
#   block <端口> | unblock  演练用：在除回环外的网卡上临时丢弃某个 UDP 端口 / 删除该规则
#   gameplay admit <候选名>        把 /tmp/<候选名>.tgz 放进准入目录（已有同名候选时拒绝），不切换
#   gameplay activate <候选名>     在运行中的 Game 里激活同规则的候选；gameplay withdraw <新代次> 撤回到同规则的上一版本；gameplay status 查当前路由
#   gameplay switch <代次> <候选名|-> <有结清能力的客户端发布号,...> [不必等的角色,...]
#                           发起一批规则切换，先结清旧分支；候选名给 - 时撤回到上一次切换之前的规则。
#                           正在执行的必须是候选（status 的 current.candidate 不为空）：随程序的玩法先补成候选并激活
#   gameplay release <代次> <客户端发布号>   全部结清、两端就绪后放行；先把 /tmp/<客户端发布号>.release.json（补丁的签名清单）放进玩法目录供服务端核对
#   gameplay cancel <代次>         放行之前取消这一批
#                           退出码：3 放行复检不过、整批已取消；4 放行写到一半、服务自动补完，用 status 看结论；其余失败为 1
#                           只经本机目录 <根目录>/gameplay 交命令、取结果（服务端 GameplayHome），不重启、不开端口
#   invite add|revoke|show <账号>  调邀请工具；add 的口令由工具随机生成，单独一行返回给调用方
# 输出不含地址、口令或签发材料；入口与绑定地址只写进本机的 net.env。
# 同机多实例（B1 dgame-invite、B2 dgame-invite-b2）：运行环境目录、系统用户和演练规则表都按游戏单元名区分，
# 只共用 $OPT 下的 MongoDB 程序；B1 的单元名推出的名字与原先相同。
set -euo pipefail

ROOT=$1 SERVICE=$2 MONGO_SERVICE=$3 MONGO_PORT=$4 ACTION=$5
shift 5
# 根目录标记记录所属游戏单元；空标记是多实例之前部署的 B1，只认 dgame-invite。
MARKER="$ROOT/.dgame-invite"
ETC=/etc/$SERVICE
OPT=/opt/dgame-invite
GAME_USER=$SERVICE
DB_USER=$SERVICE-db
MONGO_VERSION=8.0.40
MONGO_TGZ=mongodb-linux-x86_64-ubuntu2404-$MONGO_VERSION
TOOLS_VERSION=100.20.1
TOOLS_DEB=mongodb-database-tools_${TOOLS_VERSION}_amd64.deb
TOOLS_REPO=https://repo.mongodb.org/apt/ubuntu/dists/resolute/mongodb-org/8.0/multiverse/binary-amd64
MONGO_BIN=$OPT/$MONGO_TGZ/bin
TOOLS_BIN=$OPT/mongodb-database-tools-$TOOLS_VERSION/usr/bin
MONGO_URI="mongodb://127.0.0.1:$MONGO_PORT"
# 放存档的游戏库，新旧都列：备份后逐个比对，备份里没有的跳过。
SAVE_DATABASES=(dgame_invite_game dgame_invite_game_r19)
PROBE_TABLE=${SERVICE//-/_}_probe

say() { echo "$*"; }
die() { echo "FAIL $*"; exit 1; }
unit_owned() { [ ! -e "/etc/systemd/system/$1.service" ] || grep -q '^# dgame-invite' "/etc/systemd/system/$1.service"; }
root_owned() {
    local owner; owner=$(cat "$MARKER" 2>/dev/null || true)
    [ "$owner" = "$SERVICE" ] || { [ -z "$owner" ] && [ "$SERVICE" = dgame-invite ]; }
}

# 对外 KCP 的本机绑定地址：tailscale 取隧道地址；public 取默认出网网卡的内网地址（云主机公网地址经 NAT，不在网卡上）；其余按字面地址。
# 不给接入方式时取已部署的 net.env。
bind_address() {
    case ${1:-} in
        tailscale) tailscale ip -4 2>/dev/null | head -1 || true ;;
        public) ip -4 route get 1.1.1.1 2>/dev/null | sed -nE 's/.* src ([0-9.]+).*/\1/p' ;;
        '') sed -n 's/^DGAME_INVITE_BIND_IP=//p' "$ETC/net.env" 2>/dev/null || true ;;
        *) echo "$1" ;;
    esac
}

inspect() {
    if [ ! -e "$ROOT" ]; then say "root absent"
    elif [ -f "$MARKER" ] && root_owned; then say "root ours"
    else say "root foreign"; fi
    for unit in "$SERVICE" "$MONGO_SERVICE"; do
        if [ ! -e "/etc/systemd/system/$unit.service" ]; then say "unit $unit absent"
        elif unit_owned "$unit"; then say "unit $unit ours $(systemctl is-active "$unit" || true)"
        else say "unit $unit foreign"; fi
    done
    local ours=" "
    for unit in "$SERVICE" "$MONGO_SERVICE"; do
        local pid; pid=$(systemctl show -p MainPID --value "$unit" 2>/dev/null || echo 0)
        [ "$pid" != 0 ] && ours+="$pid "
    done
    # 端口占用：协议、端口、绑定范围（本机/对外绑定地址/全部/其他），以及是否属于本服务。
    local bind; bind=$(bind_address "${1:-}")
    ss -tulnpH | while read -r proto _ _ _ local _ users; do
        local address=${local%:*} port=${local##*:} scope=other owner=other
        case $address in 127.0.0.1|\[::1\]|*%lo) scope=loopback ;; 0.0.0.0|\*|\[::\]) scope=any ;; esac
        [ -n "$bind" ] && [ "$address" = "$bind" ] && scope=outer
        local pid; pid=$(sed -nE 's/.*pid=([0-9]+).*/\1/p' <<<"$users")
        [[ -n "$pid" && "$ours" == *" $pid "* ]] && owner=ours
        say "port $proto $port $scope $owner"
    done | sort -u
    [ -n "$bind" ] && say "bind yes" || say "bind no"
}

install_mongo() {
    if [ ! -x "$MONGO_BIN/mongod" ]; then
        local work; work=$(mktemp -d)
        curl -fsS --max-time 600 -o "$work/m.tgz" "https://fastdl.mongodb.org/linux/$MONGO_TGZ.tgz" || die "下载 MongoDB 失败"
        local expected; expected=$(curl -fsS --max-time 60 "https://fastdl.mongodb.org/linux/$MONGO_TGZ.tgz.sha256" | awk '{print $1}') || die "下载 MongoDB 摘要失败"
        echo "$expected  $work/m.tgz" | sha256sum -c --quiet || die "MongoDB 归档摘要不符"
        mkdir -p "$OPT" && tar -xzf "$work/m.tgz" -C "$OPT"
        rm -rf "$work"
        say "MongoDB $MONGO_VERSION 已解压到 $OPT（官方归档 sha256 $expected）"
    fi
    if [ ! -x "$TOOLS_BIN/mongodump" ]; then
        local work; work=$(mktemp -d)
        curl -fsS --max-time 600 -o "$work/t.deb" "$TOOLS_REPO/$TOOLS_DEB" || die "下载数据库工具失败"
        local expected; expected=$(curl -fsS --max-time 60 "$TOOLS_REPO/Packages.gz" | gunzip |
            awk -v f="Filename: dists/resolute/mongodb-org/8.0/multiverse/binary-amd64/$TOOLS_DEB" '$0==f{hit=1} hit&&/^SHA256:/{print $2; exit}') || die "下载数据库工具索引失败"
        echo "$expected  $work/t.deb" | sha256sum -c --quiet || die "数据库工具包摘要不符"
        dpkg-deb -x "$work/t.deb" "$OPT/mongodb-database-tools-$TOOLS_VERSION"
        rm -rf "$work"
        say "数据库工具 $TOOLS_VERSION 已解压到 $OPT（官方仓库索引 sha256 $expected）"
    fi
}

write_units() {
    cat >"$ETC/mongod.conf" <<EOF
# dgame-invite：内测私有库，只绑本机；2G 内存主机，WiredTiger 缓存上限 0.25G。
storage:
  dbPath: $ROOT/mongo
  wiredTiger:
    engineConfig:
      cacheSizeGB: 0.25
net:
  bindIp: 127.0.0.1
  port: $MONGO_PORT
systemLog:
  destination: syslog
EOF
    cat >"/etc/systemd/system/$MONGO_SERVICE.service" <<EOF
# dgame-invite：内测私有 MongoDB（#287）
[Unit]
Description=DGame invite MongoDB
After=network.target

[Service]
User=$DB_USER
Group=$DB_USER
ExecStart=$MONGO_BIN/mongod --config $ETC/mongod.conf
LimitNOFILE=64000
NoNewPrivileges=yes
ProtectSystem=strict
ProtectHome=yes
PrivateTmp=yes
ReadWritePaths=$ROOT/mongo

[Install]
WantedBy=multi-user.target
EOF
    cat >"/etc/systemd/system/$SERVICE.service" <<EOF
# dgame-invite：内测游戏服务（#287），Release 启动组 1，一个系统进程跑全部 Scene
[Unit]
Description=DGame invite server
Requires=$MONGO_SERVICE.service
After=network-online.target tailscaled.service $MONGO_SERVICE.service
Wants=network-online.target

[Service]
User=$GAME_USER
Group=$GAME_USER
EnvironmentFile=$ETC/net.env
EnvironmentFile=$ETC/secret.env
EnvironmentFile=$ROOT/current/release.env
WorkingDirectory=$ROOT/current
ExecStart=$ROOT/current/server/Main -m Release -g 1 -c $ROOT/current/Fantasy.invite.jsonc
Restart=on-failure
RestartSec=5
TimeoutStopSec=60
NoNewPrivileges=yes
ProtectSystem=strict
ProtectHome=yes
PrivateTmp=yes
ReadWritePaths=-$ROOT/gameplay/state

[Install]
WantedBy=multi-user.target
EOF
}

# 玩法目录：候选、客户端清单、命令和验签公钥只有 root 能写，游戏服务只写 state（激活指针与命令结果）。重新部署时保留已有内容。
prepare_gameplay() {
    local home="$ROOT/gameplay"
    install -d -m 755 -o root -g root "$home" "$home/candidates" "$home/clients"
    install -d -m 750 -o root -g "$GAME_USER" "$home/commands"
    install -d -m 700 -o "$GAME_USER" -g "$GAME_USER" "$home/state"
    install -m 644 -o root -g root "$1/signing.public.xml" "$home/signing.public.xml"
}

gameplay() {
    local action=${1:-} argument=${2:-} home="$ROOT/gameplay" body
    local name='[A-Za-z0-9][A-Za-z0-9._-]*'
    # 被拒或中途失败也不留先传上来的文件；名字不合法的没有对应的上传。
    case $action in
        admit) if [[ $argument =~ ^$name$ ]]; then trap "rm -f '/tmp/$argument.tgz'" EXIT; fi ;;
        release) if [[ ${3:-} =~ ^$name$ ]]; then trap "rm -f '/tmp/$3.release.json'" EXIT; fi ;;
    esac
    [ -d "$home/commands" ] || die "没有玩法目录：部署映射没有给 patchChannel"
    case $action in
        admit|activate) [[ $argument =~ ^$name$ ]] || die "候选名不合法" ;;
        withdraw|switch|release|cancel) [[ $argument =~ ^[1-9][0-9]{0,17}$ ]] || die "$action 要给出代次（正整数）" ;;
    esac
    case $action in
        admit) admit_candidate "$argument"; return ;;
        activate) body="{\"action\":\"activate\",\"candidate\":\"$argument\"}" ;;
        withdraw|cancel) body="{\"action\":\"$action\",\"generation\":$argument}" ;;
        switch)
            local candidate=${3:-} releases=${4:-} absent=${5:-}
            [[ $candidate == - || $candidate =~ ^$name$ ]] || die "候选名不合法；撤回规则时给 -"
            [[ $releases =~ ^$name(,$name)*$ ]] || die "要给出有结清能力的客户端发布号，多个用逗号隔开"
            [[ -z $absent || $absent =~ ^[0-9]+(,[0-9]+)*$ ]] || die "不必等的角色要给角色 ID，多个用逗号隔开"
            body="{\"action\":\"switch\",\"generation\":$argument,\"settleReleases\":[\"${releases//,/\",\"}\"],\"absent\":[$absent]"
            if [ "$candidate" != - ]; then body+=",\"candidate\":\"$candidate\""; fi
            body+="}" ;;
        release)
            local client=${3:-} upload="/tmp/${3:-}.release.json"
            [[ $client =~ ^$name$ ]] || die "客户端发布号不合法"
            [ -f "$upload" ] || die "缺少上传的客户端清单 $upload"
            install -d -m 755 -o root -g root "$home/clients"
            install -m 644 -o root -g root "$upload" "$home/clients/$client.json"
            body="{\"action\":\"release\",\"generation\":$argument,\"client\":\"$client\"}" ;;
        status) body='{"action":"status"}' ;;
        *) die "未知玩法动作 $action" ;;
    esac
    local id; id="$(date -u +%Y%m%dT%H%M%SZ)-$$"
    local command="$home/commands/$id" result="$home/state/results/$id.json"
    (umask 022; echo "$body" >"$command.tmp")
    mv "$command.tmp" "$command.json"
    for _ in $(seq 1 120); do [ -f "$result" ] && break; sleep 0.5; done
    rm -f "$command.json"
    [ -f "$result" ] || die "60 秒内没有结果，命令 $id 可能仍在执行：先用 gameplay status 查实际版本，不要直接重放"
    cat "$result"; echo
    local code; code=$(sed -nE 's/^  "code": ([0-9]+),?$/\1/p' "$result")
    case $code in
        0) ;;
        3) echo "FAIL 放行复检不过，这一批已取消，原规则接着服务"; exit 3 ;;
        1) die "执行中出错，原因见上面的 message：先用 gameplay status 看实际状态，再决定要不要重做" ;;
        4) echo "FAIL 写到一半出错，服务自动按数据库接着做：先用 gameplay status 看 switch.batch.state，Committed 等它补完，AllSettled 是没有放行、要重新 release，没有这一批时以 current 为准"; exit 4 ;;
        # 命令没做，但服务可能顺带补完了已放行的批次，所以不说路由没变。
        *) die "玩法命令没有执行（${code:-结果不可读}），实际版本看上面的 current" ;;
    esac
}

admit_candidate() {
    local name=$1 archive="/tmp/$1.tgz" target="$ROOT/gameplay/candidates/$1" work
    [ -f "$archive" ] || die "缺少上传的候选归档 $archive"
    [ ! -e "$target" ] || die "准入目录已有 $name，候选不可变"
    work=$(mktemp -d "$ROOT/gameplay/admit.XXXXXX")
    trap "rm -rf '$work' '$archive'" EXIT
    tar -xzf "$archive" -C "$work" --no-same-owner || die "解包失败"
    [ -f "$work/$name/candidate.json" ] || die "归档里没有 $name/candidate.json"
    chown -R root:root "$work/$name"
    chmod -R u=rwX,go=rX "$work/$name"
    # 同一文件系统内改名，服务端不会看到放到一半的候选。
    mv "$work/$name" "$target"
    say "已放入准入目录 $name"
}

wait_started() {
    local since=$1
    for _ in $(seq 1 60); do
        if journalctl -u "$SERVICE" --since "$since" -o cat --no-pager | grep -q 'Startup Complete'; then
            say "$SERVICE 已启动：$(journalctl -u "$SERVICE" --since "$since" -o cat --no-pager | grep -c 'Startup Complete') 条 Startup Complete"
            return 0
        fi
        systemctl is-failed -q "$SERVICE" && break
        sleep 1
    done
    journalctl -u "$SERVICE" --since "$since" -o cat --no-pager | grep -E '部署未就绪|Exception|缺少|不符' | head -5 || true
    die "$SERVICE 60 秒内未就绪"
}

check_owned() {
    [ -e "$ROOT" ] && { [ ! -f "$MARKER" ] || ! root_owned; } && die "根目录已存在且不属于本服务"
    unit_owned "$SERVICE" && unit_owned "$MONGO_SERVICE" || die "单元文件已存在且不属于本服务"
}

check_release_name() { [[ $1 =~ ^[A-Za-z0-9][A-Za-z0-9._-]*$ ]] || die "版本名不合法"; }

verify_release() { (cd "$ROOT/releases/$1" && sha256sum -c --quiet manifest.sha256) || die "版本文件摘要与清单不符"; }

upload_release() {
    local release=$1
    check_release_name "$release"
    local archive="/tmp/$release.tgz" target="$ROOT/releases/$release"
    [ -f "$archive" ] || die "缺少上传的版本归档 $archive"
    check_owned
    [ ! -e "$target" ] || die "版本 $release 已存在，不覆盖"

    install -d -m 755 -o root -g root "$ROOT" "$ROOT/releases"
    [ -s "$MARKER" ] || echo "$SERVICE" >"$MARKER"
    # 中途失败或断线都不留半份。
    trap "rm -rf '$target' '$archive'" EXIT
    tar -xzf "$archive" -C "$ROOT/releases" || die "解包失败"
    # 开发机（Windows）打的包不带执行位：版本目录统一只读，两个程序入口加执行位。
    chown -R root:root "$target"
    chmod -R u=rwX,go=rX "$target"
    chmod 755 "$target/server/Main" "$target/tools/InviteAccess"
    verify_release "$release"
    trap - EXIT
    rm -f "$archive"
    say "版本 $release 已核对，当前版本不变"
}

install_release() {
    local release=$1 mode=$2 entry=$3 target=$4 generation=$5 home="$ROOT/releases/$1"
    # 核对都在改动之前：有一项不过，线上什么都不变。
    check_release_name "$release"
    check_owned
    [ -d "$home" ] || die "主机上没有版本 $release，先 Upload"
    verify_release "$release"
    grep -qxF "DGAME_TARGET_RELEASE=$target" "$home/release.env" && grep -qxF "DGAME_RELEASE_GENERATION=$generation" "$home/release.env" ||
        die "版本 $release 的目标发布号或代次与当前映射不同（$(grep -E '^DGAME_(TARGET_RELEASE|RELEASE_GENERATION)=' "$home/release.env" | paste -sd' ')）"
    [[ $entry =~ ^[0-9]+\.[0-9]+\.[0-9]+\.[0-9]+$ ]] || die "入口地址不是 IPv4"
    local bind; bind=$(bind_address "$mode")
    [ -n "$bind" ] || die "本机取不到 $mode 方式的绑定地址"

    id -u "$GAME_USER" >/dev/null 2>&1 || useradd --system --no-create-home --shell /usr/sbin/nologin "$GAME_USER"
    id -u "$DB_USER" >/dev/null 2>&1 || useradd --system --no-create-home --shell /usr/sbin/nologin "$DB_USER"
    install -d -m 755 -o root -g root "$ETC"
    install -d -m 700 -o "$DB_USER" -g "$DB_USER" "$ROOT/mongo"
    install -d -m 700 -o root -g root "$ROOT/backup"
    install_mongo

    printf 'DGAME_INVITE_OUTER_IP=%s\nDGAME_INVITE_BIND_IP=%s\nDGAME_INVITE_MONGO=%s\n' "$entry" "$bind" "$MONGO_URI" >"$ETC/net.env"
    say "对外 KCP 接入方式 $mode"
    if [ ! -s "$ETC/secret.env" ]; then
        # 本环境新生成的签发材料（PKCS#1 RSA 2048，Base64），只在这里，不复用旧值，不出本机。
        (umask 077; printf 'DGAME_ACCOUNT_TOKEN_KEY=%s\n' \
            "$(openssl genrsa 2048 2>/dev/null | openssl rsa -traditional -outform DER 2>/dev/null | base64 -w0)" >"$ETC/secret.env")
        say "已生成本环境签发材料"
    fi
    chown root:"$GAME_USER" "$ETC/net.env" "$ETC/secret.env"
    chmod 640 "$ETC/net.env" "$ETC/secret.env"

    local previous; previous=$(readlink "$ROOT/current" 2>/dev/null || echo 无)
    if grep -q '^DGAME_GAMEPLAY_ROOT=' "$home/release.env"; then prepare_gameplay "$home"; fi
    ln -sfn "releases/$release" "$ROOT/current"
    # 重装同一版（上次断线或没起来）时，前一个指向就是它自己，不能当成退回目标。
    if [ "$previous" = "releases/$release" ]; then say "当前版本 $release（重装同一版）"
    else say "当前版本 $release（上一版本 ${previous#releases/}；要退回就 Install 上一版本）"; fi

    write_units
    systemctl daemon-reload
    systemctl enable --now "$MONGO_SERVICE" >/dev/null 2>&1 || die "数据库单元启动失败"
    for _ in $(seq 1 30); do
        "$MONGO_BIN/mongod" --version >/dev/null && (exec 3<>/dev/tcp/127.0.0.1/"$MONGO_PORT") 2>/dev/null && break
        sleep 1
    done
    local since; since=$(date '+%Y-%m-%d %H:%M:%S')
    systemctl enable "$SERVICE" >/dev/null 2>&1 || die "游戏单元启用失败"
    systemctl restart "$SERVICE" || die "游戏单元重启失败"
    wait_started "$since"
}

status() {
    say "当前版本 $(readlink "$ROOT/current" | sed 's#releases/##')"
    for unit in "$MONGO_SERVICE" "$SERVICE"; do
        say "$unit $(systemctl is-active "$unit" || true) $(systemctl is-enabled "$unit" 2>/dev/null || true) $(systemctl show "$unit" -p MainPID -p MemoryCurrent -p NRestarts | paste -sd' ')"
    done
    say "MongoDB $("$MONGO_BIN/mongod" --version | sed -n 's/^db version //p')"
    inspect | grep -E '^port .* ours$' || true
    free -m | awk 'NR==2{print "主机内存 MB：共 "$2"，可用 "$7}'
    df -h "$ROOT" | awk 'NR==2{print "磁盘：已用 "$3"，可用 "$4}'
    du -sh "$ROOT/mongo" "$ROOT/backup" 2>/dev/null | awk '{print "占用 "$2" "$1}'
}

sample() {
    local seconds=$1 since; since=$(date '+%Y-%m-%d %H:%M:%S')
    local game mongo; game=$(systemctl show -p MainPID --value "$SERVICE"); mongo=$(systemctl show -p MainPID --value "$MONGO_SERVICE")
    [ "$game" != 0 ] && [ "$mongo" != 0 ] || die "服务未运行"
    say "clk $(getconf CLK_TCK)"
    # 每行：游戏 CPU 节拍 游戏常驻 KB 数据库 CPU 节拍 数据库常驻 KB 主机可用 MB
    for _ in $(seq 1 "$seconds"); do
        say "sample $(awk '{print $14+$15}' /proc/"$game"/stat) $(awk '/^VmRSS/{print $2}' /proc/"$game"/status)" \
            "$(awk '{print $14+$15}' /proc/"$mongo"/stat) $(awk '/^VmRSS/{print $2}' /proc/"$mongo"/status)" \
            "$(awk '/^MemAvailable/{print int($2/1024)}' /proc/meminfo)"
        sleep 1
    done
    say "errors $(journalctl -u "$SERVICE" --since "$since" -o cat --no-pager | grep -ciE 'error|exception' || true)"
    say "restarts $(systemctl show -p NRestarts --value "$SERVICE")"
}

dump_saves() {
    # 备份日志里有存档集合的每个游戏库：MergeSaveData 的确认序号（导出后排序），供恢复后比对。有一个导不出就失败。
    # mongodump 的日志把集合名包在反引号里。
    local uri=$1 prefix=$2 log=$3
    for db in "${SAVE_DATABASES[@]}"; do
        grep -qE "done dumping \`?$db[.]MergeSaveData\`? \(" "$log" || continue
        "$TOOLS_BIN/mongoexport" --quiet --uri "$uri" --db "${db/dgame_invite/$prefix}" --collection MergeSaveData --fields _id,ConfirmedSequence --type csv |
            tail -n +2 | sort | sed "s/^/$db MergeSaveData /" || return 1
    done
}

backup() {
    local stamp; stamp=$(date -u +%Y%m%dT%H%M%SZ)
    local archive="$ROOT/backup/$stamp.archive.gz"
    # 私有实例只有内测库，整库导出；恢复时再按 dgame_invite_* 过滤。
    "$TOOLS_BIN/mongodump" --uri "$MONGO_URI" --archive="$archive" --gzip 2>"$ROOT/backup/$stamp.log" ||
        { tail -n 3 "$ROOT/backup/$stamp.log"; die "导出失败"; }
    dump_saves "$MONGO_URI" dgame_invite "$ROOT/backup/$stamp.log" >"$ROOT/backup/$stamp.saves" || die "存档确认点导出失败"
    chmod 600 "$archive" "$ROOT/backup/$stamp.log" "$ROOT/backup/$stamp.saves"
    say "备份 $stamp.archive.gz $(stat -c %s "$archive") 字节 sha256 $(sha256sum "$archive" | cut -c1-16)"
    grep -oE 'done dumping [^ ]+ \([0-9]+ documents?\)' "$ROOT/backup/$stamp.log" | sed 's/^done dumping /集合 /'
    say "存档确认点 $(wc -l <"$ROOT/backup/$stamp.saves") 个"
}

restore_check() {
    local name=$1 archive="$ROOT/backup/$1"
    [ -f "$archive" ] || die "备份不存在 $name"
    local port=$((MONGO_PORT + 1)) dir="$ROOT/restore-check"
    rm -rf "$dir" && install -d -m 700 -o "$DB_USER" -g "$DB_USER" "$dir"
    # 另起隔离实例：独立数据目录与端口，只绑本机，缓存取下限 0.25G；不碰在用的库。
    sudo -u "$DB_USER" "$MONGO_BIN/mongod" --dbpath "$dir" --bind_ip 127.0.0.1 --port "$port" \
        --wiredTigerCacheSizeGB 0.25 --fork --logpath "$dir/mongod.log" >/dev/null || die "临时隔离实例启动失败"
    local uri="mongodb://127.0.0.1:$port"
    "$TOOLS_BIN/mongorestore" --uri "$uri" --archive="$archive" --gzip --nsInclude 'dgame_invite_*.*' --nsFrom 'dgame_invite_$x$.$y$' --nsTo 'dgame_restore_$x$.$y$' 2>"$dir/restore.log" ||
        { tail -n 3 "$dir/restore.log"; die "恢复失败"; }
    grep -oE '[0-9]+ document\(s\) restored successfully.*' "$dir/restore.log" | head -n 1 | sed 's/^/恢复 /' || true
    local log="${archive%.archive.gz}.log" saves="${archive%.archive.gz}.saves" result=PASS want got
    # 导不出时按空的比，下面自然对不上；临时实例照样清理。
    dump_saves "$uri" dgame_restore "$log" >"$dir/restored.saves" || result=FAIL
    [ -s "$saves" ] || result=FAIL
    for db in "${SAVE_DATABASES[@]}"; do
        if ! grep -qE "done dumping \`?$db[.]" "$log"; then say "跳过 $db：备份里没有这个库"; continue; fi
        want=$(grep "^$db " "$saves" || true) got=$(grep "^$db " "$dir/restored.saves" || true)
        if [ "$want" = "$got" ]; then say "一致 $db：$(grep -c . <<<"$got" || true) 份存档"
        else say "不一致 $db：备份时 $(grep -c . <<<"$want" || true) 份，恢复后 $(grep -c . <<<"$got" || true) 份或确认序号不同"; result=FAIL; fi
    done
    say "$result 隔离库 dgame_restore_* 的存档确认点与备份时比对（$(wc -l <"$dir/restored.saves") 个）"
    sudo -u "$DB_USER" "$MONGO_BIN/mongod" --dbpath "$dir" --shutdown >/dev/null
    rm -rf "$dir"
    say "临时隔离实例已停止并删除"
    [ "$result" = PASS ]
}

invite() {
    local fantasy="$ROOT/current/Fantasy.invite.jsonc"
    # 邀请工具只需库连接：以游戏服务账号运行，环境取 net.env（不读签发材料）。
    sudo -u "$GAME_USER" env $(cat "$ETC/net.env") "$ROOT/current/tools/InviteAccess" --fantasy "$fantasy" "$@"
}

case $ACTION in
    inspect) inspect "${1:-}" ;;
    upload) upload_release "$1" ;;
    install) install_release "$1" "$2" "$3" "$4" "$5" ;;
    status) status ;;
    sample) sample "$1" ;;
    backup) backup ;;
    restore-check) restore_check "$1" ;;
    stop) systemctl stop "$SERVICE"; say "$SERVICE $(systemctl is-active "$SERVICE" || true)" ;;
    start)
        since=$(date '+%Y-%m-%d %H:%M:%S')
        # 撤回后恢复也走这里：重新启用两个单元。
        systemctl enable --now "$MONGO_SERVICE" >/dev/null 2>&1
        systemctl enable "$SERVICE" >/dev/null 2>&1
        systemctl start "$SERVICE"
        wait_started "$since" ;;
    withdraw)
        # 撤回顺序第 1 步：数据库在运行就先备份，备份失败即停止撤回；数据库已停时数据目录原样保留。
        if systemctl is-active -q "$MONGO_SERVICE"; then backup; else say "$MONGO_SERVICE 未运行，跳过备份（数据目录保留在 $ROOT/mongo）"; fi
        systemctl disable --now "$SERVICE" "$MONGO_SERVICE" >/dev/null 2>&1
        say "$SERVICE $(systemctl is-active "$SERVICE" || true)，$MONGO_SERVICE $(systemctl is-active "$MONGO_SERVICE" || true)；版本、数据与备份保留在 $ROOT" ;;
    block)
        nft add table inet "$PROBE_TABLE"
        nft add chain inet "$PROBE_TABLE" input '{ type filter hook input priority -10; policy accept; }'
        nft add rule inet "$PROBE_TABLE" input iifname != lo udp dport "$1" drop
        say "已在对外网卡上临时丢弃 UDP $1" ;;
    unblock) nft delete table inet "$PROBE_TABLE" 2>/dev/null || true; say "演练规则已删除" ;;
    gameplay) gameplay "$@" ;;
    invite) invite "$@" ;;
    *) die "未知动作 $ACTION" ;;
esac
