#!/bin/bash
# 向来源工程 Editor 的 Ticket9Bridge 发送一条指令并等待结果
# 截到的图用 .agents/scripts/compare_shots.py（sheet / side / zoom，输出 JPEG）拼图、并排、放大，不临时写脚本
IO=/d/Games/Client/GameClient-ticket9-io
rm -f $IO/result.txt
printf '%s' "$*" > $IO/cmd.txt
for i in $(seq 1 ${T9_WAIT:-120}); do [ -f $IO/result.txt ] && { sleep 0.3; cat $IO/result.txt; echo; exit 0; }; sleep 0.5; done
echo TIMEOUT; exit 1
