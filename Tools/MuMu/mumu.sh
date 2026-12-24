# MuMu 实测的共用函数，在仓库根目录的 Git Bash 里：
#   R=.agents/runs/<run-id>; mkdir -p $R; . Tools/MuMu/mumu.sh
# 输出都写进 $R。实例和安装包默认是 DGame-QA 上的内测包，改用别的先设 VM、SERIAL、PKG。
: "${R:?先设 R=.agents/runs/<run-id>}"
VM=${VM:-1} SERIAL=${SERIAL:-127.0.0.1:16416} PKG=${PKG:-com.dgame.fantasy.qa}
MUMU="/c/Program Files/Netease/MuMu/nx_main"
SHARED="$USERPROFILE/Documents/MuMu共享文件夹"
SAVES=/sdcard/Android/data/$PKG/files/GM
PERF=/sdcard/Android/data/$PKG/files/PerfRecord
export ANDROID_ADB_SERVER_PORT=5047 # 默认端口 5037 会被本机别的 adb 版本抢走
export MSYS_NO_PATHCONV=1

adb() { "$MUMU/adb.exe" "$@"; }
# 每条命令前确认连着，断了重连；都带超时。
conn() { for _ in 1 2 3; do [ "$(timeout 8 "$MUMU/adb.exe" -s $SERIAL get-state 2>/dev/null | tr -d '\r')" = device ] && return; timeout 10 "$MUMU/adb.exe" connect $SERIAL >/dev/null 2>&1; sleep 1; done; echo "adb 未连接" >&2; return 1; }
a() { conn && timeout 60 "$MUMU/adb.exe" -s $SERIAL "$@"; }
# 宿主通道：root，不经模拟器网络，断网时只能用它。
msh() { timeout 60 "$MUMU/MuMuManager.exe" sh -v $VM -c "$*"; }

up() { "$MUMU/MuMuManager.exe" control -v $VM launch; for _ in $(seq 40); do "$MUMU/MuMuManager.exe" info -v $VM | grep -q '"is_android_started": true' && break; sleep 3; done; sleep 5; conn && a get-state; }
down() { adb disconnect $SERIAL; "$MUMU/MuMuManager.exe" control -v $VM shutdown; }

# 强停 → 清日志 → 启动。go gl 用 OpenGL 启动：MuMu 默认的 Vulkan 下看不到开场视频。
go() { a shell "am force-stop $PKG; sleep 1; logcat -c; am start -n $PKG/com.unity3d.player.UnityPlayerActivity $([ "$1" = gl ] && echo "-e unity '-force-gles30'")"; }
tap() { a shell input tap $1 $2; }
shot() { a exec-out screencap -p > $R/$1.png; }
mshot() { msh "screencap -p /mnt/shared/MuMuShared/$1.png"; mv "$SHARED/$1.png" $R/; }
# 日志取回后脱敏：主机名、IP、测试账号口令。
log() { a logcat -d -v time > $R/$1.log; python -X utf8 Tools/MuMu/sanitize.py $R/$1.log; }

hashes() { a shell "cd $SAVES && sha256sum * | sort -k2" | tr -d '\r' | tee $R/$1.sha; }
# 离线存档：测前 savebak，测完 saverestore。只写回备份里的文件并逐个核对，多出来的文件只列出、不删。
savebak() { mkdir -p $R/save-$1; a pull $SAVES $R/save-$1/; hashes save-$1; }
saverestore() { a shell am force-stop $PKG; for f in $R/save-$1/GM/*; do a push "$f" $SAVES/; done; hashes save-$1-after; diff $R/save-$1.sha $R/save-$1-after.sha && echo 存档与备份一致; }

# 断网跑一段设备命令再恢复：offline <秒> '<设备命令>'。命令经共享目录的脚本执行，避免引号被吃掉。
# 网络恢复后 adb 显示 device，但旧连接的首条命令回 error: closed，所以重连到命令真能执行为止。
offline() {
    printf '%s\n' "svc wifi disable" "sleep 1" "$2" "sleep $1" "svc wifi enable" > "$SHARED/dgame-offline.sh"
    msh "sh /mnt/shared/MuMuShared/dgame-offline.sh"; rm "$SHARED/dgame-offline.sh"
    for _ in 1 2 3 4 5; do sleep 2; adb disconnect $SERIAL >/dev/null 2>&1; [ "$(a shell echo ok 2>/dev/null | tr -d '\r')" = ok ] && return; done
    echo "网络恢复后 adb 没有连上" >&2; return 1
}

# 登录弹窗已打开时代输账号口令：login <账号> <用户授权的入口主机名>。先有用户授权；核对不过就不输入，弹出键盘期间不截图。
login() {
    [ -z "$(msh 'pidof screenrecord' | tr -dc 0-9)" ] || { echo "录屏进行中，停下"; return 1; }
    tap 853 1195; sleep 1.5; a shell input keyevent KEYCODE_MOVE_END $(printf "KEYCODE_DEL %.0s" $(seq 12)); a shell input text $1; a shell input keyevent 66; sleep 1.5
    tap 853 1376; sleep 2
    python -X utf8 Tools/MuMu/type_password.py $1 $2 $SERIAL $PKG || return 1
    a shell input keyevent 66; sleep 2
    a shell dumpsys input_method | grep -q mInputShown=false && tap 720 1600
}

# 某个操作的最长停顿：frames <名> <次数> '<操作>' '<还原操作>'。读系统帧时间，每次操作后 1.3 秒取最近 127 帧。
frames() {
    printf '%s\n' "L=\$(dumpsys SurfaceFlinger --list | grep -o '[0-9a-f]* SurfaceView\\[$PKG.*(BLAST)#[0-9]*')" \
        "for i in \$(seq $2); do $3; sleep 1.3; echo \"@ \$i\"; dumpsys SurfaceFlinger --latency \"\$L\"; sleep 0.8; $4; sleep 2.1; done" > $R/$1.sh
    a push $R/$1.sh /sdcard/dgame-frames.sh >/dev/null; a shell "sh /sdcard/dgame-frames.sh; rm /sdcard/dgame-frames.sh" > $R/$1.txt
    python -X utf8 Tools/MuMu/frames.py $R/$1.txt
}
