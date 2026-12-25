"""原地脱敏日志：入口主机名、服务器主机名、IPv4，和账号文件里的口令。只打印替换了几处。用法：python sanitize.py <文件>..."""

import json
import re
import sys
from pathlib import Path

PRIVATE = Path.home() / ".dgame-invite"
mapping = json.loads((PRIVATE / "invite-b2.json").read_text(encoding="utf-8-sig"))
passwords = list(json.loads((PRIVATE / mapping["accounts"]).read_text(encoding="utf-8-sig")).values())
RULES = [(re.escape(password), "<口令>") for password in passwords] + [
    (re.escape(mapping["entryHost"]), "<测试主机名>"),
    (r"\bVM-\d+-\d+-[A-Za-z0-9]+\b", "<服务器主机名>"),
    (r"(?<![\d.])(?:\d{1,3}\.){3}\d{1,3}(?![\d.])", "<ip>"),
]
for name in sys.argv[1:]:
    path = Path(name)
    text = path.read_text(encoding="utf-8", errors="replace")
    counts = {}
    for pattern, label in RULES:
        text, count = re.subn(pattern, lambda _: label, text)
        counts[label] = counts.get(label, 0) + count
    path.write_text(text, encoding="utf-8")
    print(f"{path.name}：" + "，".join(f"{label} {count}" for label, count in counts.items()))
