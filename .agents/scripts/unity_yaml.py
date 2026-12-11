#!/usr/bin/env python3
"""只读解析 Unity YAML：Prefab 节点树（tree）与 Timeline 绑定（timeline），不需要 Unity Editor。

tree      每行一个节点路径：激活、组件（脚本 GUID 按工程 .meta 解析成文件名）、矩形；嵌套实例展开并标出来源 Prefab。
timeline  Director 的 Timeline GUID 是否与 .playable.meta 一致；每条轨道的类型、绑定节点、片段区间、动画曲线是否解析到
          节点与组件、Control 目标；末尾汇总全部轨道的空绑定与未解析曲线（不受 --filter 影响）。
--project 默认取 Prefab 所在工程（路径里 Assets 的上一级）；GUID 在 Assets、Packages、Library/PackageCache 的 .meta 里查。
用法：python -X utf8 .agents/scripts/unity_yaml.py <tree|timeline> -h
"""

from __future__ import annotations

import argparse
from functools import lru_cache
import json
import os
from pathlib import Path
import re
import sys

MASK = 0x7FFFFFFFFFFFFFFF
HEADER = re.compile(r"^--- !u!(\d+) &(-?\d+)( stripped)?[^\n]*\n", re.M)
CURVE = re.compile(r"attribute: (.*)\n\s+path: (.*)\n\s+classID: (\d+)\n\s+script: \{fileID: -?\d+(?:, guid: (\w+))?")
CLASS_NAMES = {
    "1": "GameObject", "4": "Transform", "20": "Camera", "23": "MeshRenderer", "33": "MeshFilter", "82": "AudioSource",
    "95": "Animator", "111": "Animation", "198": "ParticleSystem", "199": "ParticleSystemRenderer",
    "212": "SpriteRenderer", "222": "CanvasRenderer", "223": "Canvas", "224": "RectTransform", "225": "CanvasGroup",
    "320": "PlayableDirector",
}
TRANSFORMS = ("4", "224")
RECT_FIELDS = {
    "224": (("aMin", "m_AnchorMin"), ("aMax", "m_AnchorMax"), ("pos", "m_AnchoredPosition"), ("size", "m_SizeDelta"),
            ("piv", "m_Pivot"), ("scale", "m_LocalScale")),
    "4": (("pos", "m_LocalPosition"), ("scale", "m_LocalScale")),
}
NO_BINDING = ("GroupTrack", "ControlTrack")


class Doc:
    def __init__(self, cls: str, stripped: bool, body: str):
        self.cls, self.stripped, self.body = cls, stripped, body


@lru_cache(maxsize=None)
def parse_docs(path: str) -> dict[str, Doc]:
    text = Path(path).read_text(encoding="utf-8")
    heads = list(HEADER.finditer(text))
    docs = {}
    for i, m in enumerate(heads):
        end = heads[i + 1].start() if i + 1 < len(heads) else len(text)
        docs[m.group(2)] = Doc(m.group(1), bool(m.group(3)), text[m.end():end])
    return docs


def scalar(raw: str) -> str:
    raw = raw.strip()
    if raw.startswith('"'):
        try:
            return json.loads(raw)
        except ValueError:
            return raw[1:-1]
    if raw.startswith("'"):
        return raw[1:-1].replace("''", "'")
    return raw


def field(body: str, name: str) -> str | None:
    m = re.search(rf"^  {name}: (.*)$", body, re.M)
    return scalar(m.group(1)) if m else None


def ref(body: str, name: str) -> tuple[str, str | None]:
    """顶层字段 `{fileID: X, guid: G}` → (X, G)。"""
    m = re.search(rf"^  {name}: \{{fileID: (-?\d+)(?:, guid: (\w+))?", body, re.M)
    return (m.group(1), m.group(2)) if m else ("0", None)


def block(body: str, name: str) -> str:
    """字段 `name:` 之下的内容：缩进更深的行，以及同缩进的列表项。"""
    m = re.search(rf"^( *){name}:[^\n]*\n", body, re.M)
    if not m:
        return ""
    indent, lines = len(m.group(1)), []
    for line in body[m.end():].splitlines():
        text = line.lstrip(" ")
        depth = len(line) - len(text)
        if depth < indent or (depth == indent and not text.startswith("- ")):
            break
        lines.append(line)
    return "\n".join(lines) + "\n"


def file_ids(text: str) -> list[str]:
    return re.findall(r"- \{fileID: (-?\d+)", text)


def vector(body: str, name: str) -> dict[str, str] | None:
    m = re.search(rf"^  {name}: \{{([^}}]*)\}}", body, re.M)
    return dict(kv.split(": ", 1) for kv in m.group(1).split(", ")) if m else None


def num(value: str) -> str:
    try:
        text = f"{round(float(value), 2):.2f}".rstrip("0").rstrip(".")
    except ValueError:
        return value
    return "0" if text == "-0" else text


class GuidIndex:
    """按需扫描工程 .meta，找到要的 GUID 就停。"""

    def __init__(self, project: Path | None):
        self.project = project
        self.paths: dict[str, Path] = {}
        self._pending = self._scan()

    def _scan(self):
        if self.project is None:
            return
        for sub in ("Assets", "Packages", "Library/PackageCache"):
            for folder, _, files in os.walk(self.project / sub):
                for name in files:
                    if not name.endswith(".meta"):
                        continue
                    meta = Path(folder) / name
                    with open(meta, encoding="utf-8", errors="ignore") as fh:
                        m = re.search(r"^guid: (\w{32})", fh.read(256), re.M)
                    if m:
                        self.paths.setdefault(m.group(1), meta.with_suffix(""))
                        yield m.group(1)

    def path(self, guid: str | None) -> Path | None:
        if not guid:
            return None
        while guid not in self.paths:
            if next(self._pending, None) is None:
                return None
        return self.paths[guid]

    def label(self, path: Path) -> str:
        try:
            return path.relative_to(self.project).as_posix()
        except ValueError:
            return path.as_posix()

    def script(self, guid: str | None) -> str:
        path = self.path(guid)
        return path.stem if path else f"Script:{guid[:8] if guid else '缺失'}"


class Node:
    def __init__(self, name: str, active: bool):
        self.name, self.active = name, active
        self.parent: Node | None = None
        self.children: list[Node] = []
        self.comps: list[tuple[str, str | None]] = []
        self.rect_cls: str | None = None
        self.rect: dict[str, dict[str, str]] = {}
        self.source: str | None = None

    def path(self) -> str:
        names, node = [], self
        while node:
            names.append(node.name)
            node = node.parent
        return "/".join(reversed(names))

    def child(self, name: str) -> Node | None:
        return next((c for c in self.children if c.name == name), None)

    def find(self, path: str) -> Node | None:
        node = self
        for part in path.split("/") if path else ():
            node = node.child(part)
            if node is None:
                return None
        return node

    def has(self, cls: str, script: str | None) -> bool:
        if cls == "1":
            return True
        if cls in TRANSFORMS:
            return self.rect_cls is not None
        return any(c == cls and (cls != "114" or s == script) for c, s in self.comps)

    def walk(self):
        yield self
        for c in self.children:
            yield from c.walk()


def attach(child: Node, parent: Node) -> None:
    if child.parent is parent or child is parent:
        return
    if child.parent:
        child.parent.children.remove(child)
    child.parent = parent
    parent.children.append(child)


def load(path: Path, index: GuidIndex, depth: int = 0) -> tuple[list[Node], dict[str, tuple[Node, str, str | None]]]:
    """返回根节点与 ids：本文件 fileID → (节点, 类型 ID, 脚本 GUID)，嵌套实例里的对象按 Unity 的异或规则登记。"""
    docs = parse_docs(str(path))
    ids: dict[str, tuple[Node, str, str | None]] = {}
    for fid, d in docs.items():
        if d.cls == "1" and not d.stripped:
            ids[fid] = (Node(field(d.body, "m_Name") or "", field(d.body, "m_IsActive") != "0"), "1", None)

    instances: dict[str, tuple[Node, dict | None, str]] = {}
    for fid, d in docs.items():
        if d.cls == "1001" and not d.stripped:
            instances[fid] = expand(fid, d, ids, index, depth)
    for fid, d in docs.items():
        if d.stripped:
            inst = ref(d.body, "m_PrefabInstance")[0]
            if inst not in instances:
                continue
            root, sub_ids, _ = instances[inst]
            src = ref(d.body, "m_CorrespondingSourceObject")[0]
            ids[fid] = sub_ids[src] if sub_ids and src in sub_ids else (root, d.cls, None)

    links = []
    for fid, d in docs.items():
        if d.stripped or d.cls in ("1", "1001"):
            continue
        go = ref(d.body, "m_GameObject")[0]
        if go not in ids:
            continue
        node = ids[go][0]
        script = ref(d.body, "m_Script")[1] if d.cls == "114" else None
        node.comps.append((d.cls, script))
        ids[fid] = (node, d.cls, script)
        if d.cls in TRANSFORMS:
            node.rect_cls = d.cls
            node.rect = {name: v for _, name in RECT_FIELDS[d.cls] if (v := vector(d.body, name))}
            links.append((node, ref(d.body, "m_Father")[0], file_ids(block(d.body, "m_Children"))))

    for node, _, kids in links:
        for kid in kids:
            if kid in ids:
                attach(ids[kid][0], node)
    for node, father, _ in links:
        if node.parent is None and father in ids:
            attach(node, ids[father][0])
    for root, _, parent in instances.values():
        if root.parent is None and parent in ids:
            attach(root, ids[parent][0])

    nodes = {entry[0] for entry in ids.values()}
    roots = [n for n in nodes if n.parent is None]
    roots.sort(key=lambda n: n.name)
    return roots, ids


def expand(fid: str, d: Doc, ids: dict, index: GuidIndex, depth: int) -> tuple[Node, dict | None, str]:
    parent = re.search(r"m_TransformParent: \{fileID: (-?\d+)", d.body)
    parent = parent.group(1) if parent else "0"
    guid = ref(d.body, "m_SourcePrefab")[1]
    mods = [(t, p.strip(), scalar(v)) for t, p, v in re.findall(
        r"- target: \{fileID: (-?\d+)[^}]*\}\n\s+propertyPath: (.*)\n\s+value: (.*)", d.body)]
    source = index.path(guid)
    if source is None or not source.exists() or depth > 8:
        name = next((v for _, p, v in mods if p == "m_Name"), "?")
        root = Node(name, True)
        root.source = f"guid {guid}（工程内找不到）"
        return root, None, parent

    roots, sub_ids = load(source, index, depth + 1)
    root = roots[0]
    root.source = index.label(source)
    for target, prop, value in mods:
        if target not in sub_ids:
            continue
        node, cls, _ = sub_ids[target]
        if cls == "1" and prop == "m_Name":
            node.name = value
        elif cls == "1" and prop == "m_IsActive":
            node.active = value != "0"
        elif cls in TRANSFORMS:
            name, _, axis = prop.partition(".")
            if axis in node.rect.get(name, {}):
                node.rect[name][axis] = value
    for k, entry in sub_ids.items():
        ids.setdefault(str((int(fid) ^ int(k)) & MASK), entry)
    return root, sub_ids, parent


def comp_name(cls: str, script: str | None, index: GuidIndex) -> str:
    return index.script(script) if cls == "114" else CLASS_NAMES.get(cls, f"Class{cls}")


def rect_text(node: Node) -> str:
    parts = []
    for label, name in RECT_FIELDS.get(node.rect_cls, ()):
        if name in node.rect:
            parts.append(f"{label}=({','.join(num(v) for v in node.rect[name].values())})")
    return " ".join(parts)


def default_project(path: Path) -> Path | None:
    for parent in path.resolve().parents:
        if parent.name == "Assets":
            return parent.parent
    return None


def run_tree(prefab: Path, flt: str, index: GuidIndex) -> None:
    roots, _ = load(prefab, index)
    nodes = [n for r in roots for n in r.walk()]
    keep = set()
    for n in nodes:
        if flt in n.path():
            while n and n not in keep:
                keep.add(n)
                n = n.parent
    for n in nodes:
        if n not in keep:
            continue
        parts = [n.path()]
        if not n.active:
            parts.append("[off]")
        parts.append("[" + ", ".join(comp_name(c, s, index) for c, s in n.comps) + "]")
        if n.rect:
            parts.append(rect_text(n))
        if n.source:
            parts.append(f"<= {n.source}")
        print(" ".join(parts))


class Timeline:
    def __init__(self, path: Path, index: GuidIndex):
        self.docs = parse_docs(str(path))
        self.index = index
        root = next((f for f, d in self.docs.items() if d.cls == "114" and "\n  m_Tracks:" in "\n" + d.body), None)
        self.order: list[str] = []
        self._collect(file_ids(block(self.docs[root].body, "m_Tracks")) if root else [])

    def _collect(self, fids: list[str]) -> None:
        for fid in fids:
            if fid in self.docs:
                self.order.append(fid)
                self._collect(file_ids(block(self.docs[fid].body, "m_Children")))

    def parent(self, fid: str) -> str | None:
        p = ref(self.docs[fid].body, "m_Parent")[0]
        return p if p in self.order else None

    def path(self, fid: str) -> str:
        names = []
        while fid:
            names.append(field(self.docs[fid].body, "m_Name") or "")
            fid = self.parent(fid)
        return "/".join(reversed(names))

    def clips(self, fid: str) -> list[dict[str, str]]:
        items = re.split(r"^  - ", block(self.docs[fid].body, "m_Clips"), flags=re.M)[1:]
        result = []
        for item in items:
            body = "  " + item.replace("\n    ", "\n  ")
            start, duration = float(field(body, "m_Start") or 0), float(field(body, "m_Duration") or 0)
            result.append(dict(asset=ref(body, "m_Asset")[0], name=field(body, "m_DisplayName") or "",
                               span=f"{num(str(start))}–{num(str(start + duration))}"))
        return result

    def kind(self, fid: str) -> str:
        path = self.index.path(ref(self.docs[fid].body, "m_Script")[1])
        if path:
            return path.stem
        body = self.docs[fid].body
        if "m_InfiniteClip" in body:
            return "AnimationTrack"
        if "m_PostPlaybackState" in body:
            return "ActivationTrack"
        assets = [self.docs.get(c["asset"]) for c in self.clips(fid)]
        if any(a and "sourceGameObject" in a.body for a in assets):
            return "ControlTrack"
        return "GroupTrack" if file_ids(block(body, "m_Children")) else "Track"

    def animation(self, ref_id: str, guid: str | None) -> Doc | None:
        if guid:
            path = self.index.path(guid)
            return parse_docs(str(path)).get(ref_id) if path and path.exists() else None
        return self.docs.get(ref_id)


def curve_bindings(clip: Doc) -> list[tuple[str, str, str, str | None]]:
    seen = []
    for section in ("m_EditorCurves", "m_PPtrCurves"):
        for attr, path, cls, script in CURVE.findall(block(clip.body, section)):
            key = (scalar(path), attr.strip(), cls, script or None)
            if key not in seen:
                seen.append(key)
    return seen


def run_timeline(prefab: Path, playable: Path, flt: str, index: GuidIndex) -> None:
    _, ids = load(prefab, index)
    meta = Path(str(playable) + ".meta")
    m = re.search(r"^guid: (\w+)", meta.read_text(encoding="utf-8"), re.M) if meta.exists() else None
    guid = m.group(1) if m else None
    directors = [d for d in parse_docs(str(prefab)).values() if d.cls == "320" and not d.stripped]
    if not directors:
        sys.exit(f"{prefab} 里没有 PlayableDirector")
    director = next((d for d in directors if ref(d.body, "m_PlayableAsset")[1] == guid), directors[0])
    asset = ref(director.body, "m_PlayableAsset")[1]
    owner = ids.get(ref(director.body, "m_GameObject")[0])
    print(f"Director {owner[0].path() if owner else '?'}：m_PlayableAsset guid {asset}，.playable.meta guid {guid}，"
          + ("一致" if asset == guid else "不一致"))

    bindings = {k: v for k, g, v in re.findall(
        r"- key: \{fileID: (-?\d+), guid: (\w+)[^}]*\}\n\s+value: \{fileID: (-?\d+)",
        block(director.body, "m_SceneBindings")) if g == guid}
    exposed = {scalar(k): v for k, v in re.findall(
        r"^\s+- (.+?): \{fileID: (-?\d+)", block(director.body, "m_References"), re.M)}

    tl = Timeline(playable, index)
    kinds = {fid: tl.kind(fid) for fid in tl.order}

    def target(fid: str) -> Node | None:
        parent = tl.parent(fid)
        if parent and kinds[parent] == "AnimationTrack":
            return target(parent)
        entry = ids.get(bindings.get(fid, "0"))
        return entry[0] if entry else None

    empty, unresolved, no_target = [], [], []
    for fid in tl.order:
        kind = kinds[fid]
        if kind == "GroupTrack":
            continue
        tpath, clips = tl.path(fid), tl.clips(fid)
        lines = []
        spans = "，".join(c["span"] for c in clips) or "无"
        if kind == "ControlTrack":
            lines.append(f"{tpath}  {kind}  片段 {spans}")
            for c in clips:
                asset_doc = tl.docs.get(c["asset"])
                src = re.search(r"exposedName: (.*)\n\s+defaultValue: \{fileID: (-?\d+)", asset_doc.body) \
                    if asset_doc else None
                value = (exposed.get(scalar(src.group(1)), "0") if src else "0")
                if value == "0" and src:
                    value = src.group(2)
                entry = ids.get(value)
                lines.append(f"    {c['span']} → {entry[0].path() if entry else '空'}")
                if not entry:
                    no_target.append(f"{tpath} {c['span']}")
        else:
            node = target(fid)
            lines.append(f"{tpath}  {kind}  → {node.path() if node else '空'}  片段 {spans}")
            infinite = ref(tl.docs[fid].body, "m_InfiniteClip")
            if node is None:
                empty.append(f"{tpath}（片段 {len(clips)} 个{'，有无限片段' if infinite[0] != '0' else ''}）")
            if kind == "AnimationTrack":
                anims = [(c["name"], ref(tl.docs[c["asset"]].body, "m_Clip")) for c in clips if c["asset"] in tl.docs]
                if infinite[0] != "0":
                    anims.append(("无限片段", infinite))
                for label, (clip_id, clip_guid) in anims:
                    clip = tl.animation(clip_id, clip_guid)
                    if clip is None:
                        lines.append(f"    {label}: 动画片段找不到（fileID {clip_id}）")
                        continue
                    name = field(clip.body, "m_Name")
                    lines.append(f"    {label}{'' if name == label else f'（{name}）'}:")
                    for cpath, attr, cls, script in curve_bindings(clip):
                        what = f"'{cpath}' {comp_name(cls, script, index)}.{attr}"
                        if node is None:
                            status = "未查（轨道空绑定）"
                        else:
                            hit = node.find(cpath)
                            status = "已解析" if hit and hit.has(cls, script) else ("节点不存在" if hit is None else "组件不存在")
                            if status != "已解析":
                                unresolved.append(f"{tpath}/{label}: {what} {status}")
                        lines.append(f"        {what}  {status}")
        if flt in tpath:
            print("\n".join(lines))

    print(f"汇总（全部 {sum(k != 'GroupTrack' for k in kinds.values())} 条轨道，不受 --filter 影响）："
          f"空绑定 {len(empty)} 条，未解析曲线 {len(unresolved)} 条，Control 空目标 {len(no_target)} 个")
    for label, items in (("空绑定", empty), ("未解析曲线", unresolved), ("Control 空目标", no_target)):
        for item in items:
            print(f"    {label}：{item}")


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    sub = parser.add_subparsers(dest="command", required=True)
    tree = sub.add_parser("tree", help="Prefab 节点树")
    tree.add_argument("prefab", type=Path)
    timeline = sub.add_parser("timeline", help="Timeline 绑定与曲线解析")
    timeline.add_argument("prefab", type=Path)
    timeline.add_argument("playable", type=Path)
    for p in (tree, timeline):
        p.add_argument("--filter", default="", help="只列路径含此子串的节点（tree 连同祖先）或轨道（timeline）")
        p.add_argument("--project", type=Path, help="工程根目录，默认取 Prefab 所在工程")
    args = parser.parse_args(argv)
    for path in (args.prefab, getattr(args, "playable", None)):
        if path is not None and not path.exists():
            parser.error(f"文件不存在：{path}")
    index = GuidIndex(args.project or default_project(args.prefab))
    if args.command == "tree":
        run_tree(args.prefab, args.filter, index)
    else:
        run_timeline(args.prefab, args.playable, args.filter, index)
    return 0


if __name__ == "__main__":
    sys.exit(main())
