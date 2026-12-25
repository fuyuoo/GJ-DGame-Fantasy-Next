"""读 mumu.sh 的 frames 取回的 SurfaceFlinger 帧时间，列出每次操作的最长停顿（毫秒）。用法：python frames.py <文件>"""

import statistics
import sys

runs = []
for line in open(sys.argv[1], encoding="utf-8", errors="replace"):
    if line.startswith("@"):
        runs.append((line[1:].strip(), []))
    elif runs and line.count("\t") == 2:
        ready = int(line.split("\t")[2])
        if 0 < ready < 2 ** 62:  # 还没显示的帧是最大值
            runs[-1][1].append(ready)
longest = []
for name, frames in runs:
    gaps = sorted(((later - earlier) / 1e6 for earlier, later in zip(frames, frames[1:])), reverse=True)
    if not gaps:
        sys.exit(f"第 {name} 次没有读到帧时间：应用不在前台，或图层名变了")
    longest.append(gaps[0])
    print(f"第 {name} 次：最长 {gaps[0]:.1f}，超过 25 毫秒的 {sum(gap > 25 for gap in gaps)} 帧，共 {len(frames)} 帧")
print(f"最长停顿：中位 {statistics.median(longest):.1f}，范围 {min(longest):.1f}–{max(longest):.1f}")
