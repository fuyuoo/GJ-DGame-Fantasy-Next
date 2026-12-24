# 按固定时刻和点按跑一次“性能记录”（约 4 分钟），改前改后用同一套才可比；改前改后各跑 3 次，取中位。
# 用法：R=.agents/runs/<run-id> bash Tools/MuMu/perf.sh <名>。前提：1440×2560，离线棋盘开着、没有弹窗，存档已备份。
# 坐标跟着性能记录的临时棋盘走：初始棋盘、GM 面板排版或 PerfRecordTimings 变了要重新取，跑完看截图确认每段都做到了。
. Tools/MuMu/mumu.sh
N=${1:?要给这次记录起个名字}
tap 1320 265; sleep 2.5; tap 274 1326; sleep 2.5; a logcat -c; tap 720 1590
T0=$(date +%s%N)
at() { local left=$(( $1 * 1000 - ($(date +%s%N) - T0) / 1000000 )); if [ $left -gt 0 ]; then sleep $(awk "BEGIN{print $left/1000}"); else echo "迟到 $((-left)) 毫秒：第 $1 秒那步"; fi; }
MOVES='e(){ input tap 1202 1810; sleep 0.8; }; m(){ input swipe $1 $2 $3 $4 400; sleep 0.8; }
'
# 1–3 自动进出棋盘、静置：不碰屏幕
at 27; shot $N-idle
# 4 拖动
at 51; a shell 'for i in 1 2 3 4 5 6 7 8 9 10 11 12; do input swipe 231 843 718 843 700; sleep 0.3; input swipe 718 843 231 843 700; sleep 0.3; done'; shot $N-drag
# 5 点发射器与合成
at 96; a shell "$MOVES"'e;e;m 558 1486 718 1486;e;e;m 231 843 558 1003;e;m 882 843 1042 1163;e;m 1042 843 558 1326;e;m 718 1163 1042 1646;e;m 882 1646 558 1810;e;e;e'
at 124; a shell "$MOVES"'m 718 1810 718 1970;e;e;m 718 843 718 1003;e;m 718 1646 1202 1646;e;m 882 1326 1202 1326;e;m 882 1646 1042 1810;e;e;e;e'; shot $N-operate
at 150; a shell "$MOVES"'m 718 843 718 1163; m 718 1810 882 1810; m 882 1326 1202 1326'
# 6 背包、7 商店，各开关 3 次
at 171; a shell 'for i in 1 2 3; do input tap 125 2390; sleep 2; input tap 1227 348; sleep 1.7; done'; sleep 1; shot $N-shop
at 188; a shell 'for i in 1 2 3; do input tap 1320 115; sleep 2; input tap 1320 125; sleep 1.8; done'; sleep 3; shot $N-result
a shell cat "$PERF/$(a shell "ls -t $PERF | head -1" | tr -d '\r')" | tee $R/$N-perf.txt
log $N
tap 720 2387 # 返回棋盘
