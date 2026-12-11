"""unity_yaml.py: tree and timeline over a minimal Unity project built in a temporary directory.

The fixture popup nests `Child.prefab` (renamed to `Gift`, moved to y -749) under the inactive `Panel`, references the
instance through stripped objects (Unity's XOR fileIDs), and adds `Extra删` under the instance root. Its Timeline has an
Animation track with two resolved and two unresolved curves, an Activation track bound to a stripped object, a Control
track, and an unbound Animation track with an infinite clip.
"""

from contextlib import redirect_stdout
import io
from pathlib import Path

from workflow_testing import TempProjectTestCase
import unity_yaml

MASK = 0x7FFFFFFFFFFFFFFF
TIMELINE_SCRIPTS = ("TimelineAsset", "GroupTrack", "AnimationTrack", "ActivationTrack", "ControlTrack",
                    "AnimationPlayableAsset", "ControlPlayableAsset", "ActivationPlayableAsset")
GUIDS = {"MyImage": "a" * 32, "MyText": "b" * 32, "Child": "c" * 32, "Pop": "d" * 32, "Popup": "9" * 32,
         **{name: f"e{i}" * 16 for i, name in enumerate(TIMELINE_SCRIPTS)}}
HEAD = "%YAML 1.1\n%TAG !u! tag:unity3d.com,2011:\n"
INSTANCE = 30
GIFT_RT = (INSTANCE ^ 101) & MASK
ICON_GO = (INSTANCE ^ 110) & MASK


def go(fid, name, active=1):
    return f"--- !u!1 &{fid}\nGameObject:\n  m_Name: {name}\n  m_IsActive: {active}\n"


def rect(fid, owner, father, children=(), pos=(0, 0), size=(100, 100)):
    kids = "".join(f"\n  - {{fileID: {c}}}" for c in children) if children else " []"
    return (f"--- !u!224 &{fid}\nRectTransform:\n  m_GameObject: {{fileID: {owner}}}\n"
            f"  m_LocalScale: {{x: 1, y: 1, z: 1}}\n  m_Children:{kids}\n  m_Father: {{fileID: {father}}}\n"
            f"  m_AnchorMin: {{x: 0.5, y: 0.5}}\n  m_AnchorMax: {{x: 0.5, y: 0.5}}\n"
            f"  m_AnchoredPosition: {{x: {pos[0]}, y: {pos[1]}}}\n  m_SizeDelta: {{x: {size[0]}, y: {size[1]}}}\n"
            f"  m_Pivot: {{x: 0.5, y: 0.5}}\n")


def script(fid, owner, name):
    return (f"--- !u!114 &{fid}\nMonoBehaviour:\n  m_GameObject: {{fileID: {owner}}}\n"
            f"  m_Script: {{fileID: 11500000, guid: {GUIDS[name]}, type: 3}}\n")


def component(fid, cls, owner, extra=""):
    return f"--- !u!{cls} &{fid}\nComponent:\n  m_GameObject: {{fileID: {owner}}}\n{extra}"


def stripped(fid, cls, source):
    return (f"--- !u!{cls} &{fid} stripped\nObject:\n  m_CorrespondingSourceObject: {{fileID: {source}, "
            f"guid: {GUIDS['Child']}, type: 3}}\n  m_PrefabInstance: {{fileID: {INSTANCE}}}\n")


def mod(target, prop, value):
    return (f"    - target: {{fileID: {target}, guid: {GUIDS['Child']}, type: 3}}\n      propertyPath: {prop}\n"
            f"      value: {value}\n      objectReference: {{fileID: 0}}\n")


CHILD = HEAD + go(100, "Child") + rect(101, 100, 0, [111]) + script(102, 100, "MyImage") + go(110, "Icon") \
    + rect(111, 110, 101)

POPUP = HEAD + go(1, "Popup") + rect(2, 1, 0, [11]) + component(3, 95, 1) + component(4, 320, 1, (
    f"  m_PlayableAsset: {{fileID: 11400000, guid: {GUIDS['Pop']}, type: 2}}\n"
    "  m_SceneBindings:\n"
    f"  - key: {{fileID: 501, guid: {GUIDS['Pop']}, type: 2}}\n    value: {{fileID: 3}}\n"
    f"  - key: {{fileID: 502, guid: {GUIDS['Pop']}, type: 2}}\n    value: {{fileID: {ICON_GO}}}\n"
    f"  - key: {{fileID: 504, guid: {GUIDS['Pop']}, type: 2}}\n    value: {{fileID: 0}}\n"
    "  m_ExposedReferences:\n    m_References:\n    - abc123: {fileID: 20}\n")) \
    + go(10, "Panel", 0) + rect(11, 10, 2, [21, GIFT_RT]) \
    + go(20, "Label") + rect(21, 20, 11) + script(22, 20, "MyText") \
    + (f"--- !u!1001 &{INSTANCE}\nPrefabInstance:\n  m_Modification:\n    m_TransformParent: {{fileID: 11}}\n"
       "    m_Modifications:\n" + mod(100, "m_Name", "Gift") + mod(101, "m_AnchoredPosition.y", -749)
       + f"  m_SourcePrefab: {{fileID: 100100000, guid: {GUIDS['Child']}, type: 3}}\n") \
    + stripped(GIFT_RT, 224, 101) + stripped(ICON_GO, 1, 110) \
    + go(40, '"Extra\\u5220"') + rect(41, 40, GIFT_RT)


def track(fid, kind, name, parent, clips=(), children=(), extra=""):
    items = "".join(f"  - m_Version: 1\n    m_Start: {s}\n    m_ClipIn: 0\n    m_Asset: {{fileID: {a}}}\n"
                    f"    m_Duration: {d}\n    m_DisplayName: {n}\n" for a, s, d, n in clips)
    kids = "".join(f"\n  - {{fileID: {c}}}" for c in children) if children else " []"
    return (f"--- !u!114 &{fid}\nMonoBehaviour:\n  m_Script: {{fileID: 11500000, guid: {GUIDS[kind]}, type: 3}}\n"
            f"  m_Name: {name}\n  m_Parent: {{fileID: {parent}}}\n  m_Children:{kids}\n"
            f"  m_Clips:{chr(10) + items if items else ' []' + chr(10)}{extra}")


def clip(fid, name, curves):
    entries = "".join(f"  - curve:\n      serializedVersion: 2\n    attribute: {attr}\n    path: {path}\n"
                      f"    classID: {cls}\n    script: {{fileID: {'11500000, guid: ' + GUIDS[s] + ', type: 3' if s else '0'}}}\n"
                      for path, cls, s, attr in curves)
    return f"--- !u!74 &{fid}\nAnimationClip:\n  m_Name: {name}\n  m_EditorCurves:\n{entries}  m_EulerEditorCurves: []\n"


def asset(fid, kind, body):
    return f"--- !u!114 &{fid}\nMonoBehaviour:\n  m_Script: {{fileID: 11500000, guid: {GUIDS[kind]}, type: 3}}\n{body}"


TIMELINE = HEAD + (
    f"--- !u!114 &11400000\nMonoBehaviour:\n  m_Script: {{fileID: 11500000, guid: {GUIDS['TimelineAsset']}, type: 3}}\n"
    "  m_Name: Pop\n  m_Tracks:\n  - {fileID: 500}\n  - {fileID: 504}\n  m_FixedDuration: 0\n") \
    + track(500, "GroupTrack", "open", 11400000, children=[501, 502, 503]) \
    + track(501, "AnimationTrack", "Animation Track", 500, [(601, 0.5, 0.25, "Recorded")],
            extra="  m_InfiniteClip: {fileID: 0}\n") \
    + track(502, "ActivationTrack", "Activation Track", 500, [(602, 0, 0.65, "Active")],
            extra="  m_PostPlaybackState: 3\n") \
    + track(503, "ControlTrack", "fx_glow", 500, [(603, 0, 1.8419441, "glow")]) \
    + track(504, "AnimationTrack", "Animation Track (1)", 11400000, extra="  m_InfiniteClip: {fileID: 702}\n") \
    + asset(601, "AnimationPlayableAsset", "  m_Clip: {fileID: 701}\n") \
    + asset(602, "ActivationPlayableAsset", "") \
    + asset(603, "ControlPlayableAsset", "  sourceGameObject:\n    exposedName: abc123\n    defaultValue: {fileID: 0}\n") \
    + clip(701, "Recorded", [("Panel/Label", 114, "MyText", "m_Color.a"), ("Panel/Gift/Icon", 224, None, "m_AnchoredPosition.x"),
                             ("Panel/Missing", 114, "MyImage", "m_Color.a"), ("Panel", 114, "MyText", "m_Color.a")]) \
    + clip(702, "Recorded_1", [("Nowhere", 114, "MyImage", "m_Color.a")])


class UnityYamlTestCase(TempProjectTestCase):
    def setUp(self):
        super().setUp()
        self.root = self.project()
        files = {
            "Assets/Scripts/MyImage.cs": "", "Assets/Scripts/MyText.cs": "", "Assets/Child.prefab": CHILD,
            "Assets/Pop.playable": TIMELINE, "Assets/Popup.prefab": POPUP,
            **{f"Library/PackageCache/com.unity.timeline@1.7.7/{k}.cs": "" for k in TIMELINE_SCRIPTS},
        }
        for rel, text in files.items():
            path = self.root / rel
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text(text, encoding="utf-8")
            path.with_name(path.name + ".meta").write_text(
                f"fileFormatVersion: 2\nguid: {GUIDS[path.stem]}\n", encoding="utf-8")
        unity_yaml.parse_docs.cache_clear()

    def run_cli(self, *args: str) -> list[str]:
        out = io.StringIO()
        with redirect_stdout(out):
            self.assertEqual(unity_yaml.main([str(a) for a in args]), 0)
        return out.getvalue().splitlines()

    def line(self, lines: list[str], start: str) -> str:
        hits = [x for x in lines if x.startswith(start)]
        self.assertEqual(len(hits), 1, f"{start!r} 应恰有一行：{lines}")
        return hits[0]


class TreeTests(UnityYamlTestCase):
    def test_lists_paths_activity_scripts_rects_and_nested_source(self):
        lines = self.run_cli("tree", self.root / "Assets/Popup.prefab")
        self.assertEqual([x.split(" ")[0] for x in lines],
                         ["Popup", "Popup/Panel", "Popup/Panel/Label", "Popup/Panel/Gift", "Popup/Panel/Gift/Icon",
                          "Popup/Panel/Gift/Extra删"])
        self.assertIn("[off]", self.line(lines, "Popup/Panel "))
        self.assertNotIn("[off]", self.line(lines, "Popup/Panel/Label "))
        self.assertIn("[RectTransform, MyText]", self.line(lines, "Popup/Panel/Label "))
        gift = self.line(lines, "Popup/Panel/Gift ")
        self.assertIn("[RectTransform, MyImage]", gift)
        self.assertIn("aMin=(0.5,0.5) aMax=(0.5,0.5) pos=(0,-749) size=(100,100)", gift)
        self.assertTrue(gift.endswith("<= Assets/Child.prefab"), gift)
        self.assertIn("[RectTransform, Animator, PlayableDirector]", self.line(lines, "Popup "))

    def test_filter_keeps_ancestors(self):
        lines = self.run_cli("tree", self.root / "Assets/Popup.prefab", "--filter", "Icon")
        self.assertEqual([x.split(" ")[0] for x in lines],
                         ["Popup", "Popup/Panel", "Popup/Panel/Gift", "Popup/Panel/Gift/Icon"])

    def test_missing_nested_source_keeps_instance_name_and_added_children(self):
        (self.root / "Assets/Child.prefab.meta").unlink()
        lines = self.run_cli("tree", self.root / "Assets/Popup.prefab")
        gift = self.line(lines, "Popup/Panel/Gift ")
        self.assertIn(f"guid {GUIDS['Child']}（工程内找不到）", gift)
        self.line(lines, "Popup/Panel/Gift/Extra删 ")


class TimelineTests(UnityYamlTestCase):
    def timeline(self, *extra: str) -> list[str]:
        return self.run_cli("timeline", self.root / "Assets/Popup.prefab", self.root / "Assets/Pop.playable", *extra)

    def test_bindings_spans_curves_control_and_summary(self):
        lines = self.timeline()
        self.assertIn("一致", self.line(lines, "Director Popup："))
        self.assertEqual(self.line(lines, "open/Animation Track "),
                         "open/Animation Track  AnimationTrack  → Popup  片段 0.5–0.75")
        self.assertEqual(self.line(lines, "open/Activation Track "),
                         "open/Activation Track  ActivationTrack  → Popup/Panel/Gift/Icon  片段 0–0.65")
        self.assertEqual(self.line(lines, "open/fx_glow "), "open/fx_glow  ControlTrack  片段 0–1.84")
        self.assertIn("    0–1.84 → Popup/Panel/Label", lines)
        self.assertIn("        'Panel/Label' MyText.m_Color.a  已解析", lines)
        self.assertIn("        'Panel/Gift/Icon' RectTransform.m_AnchoredPosition.x  已解析", lines)
        self.assertIn("        'Panel/Missing' MyImage.m_Color.a  节点不存在", lines)
        self.assertIn("        'Panel' MyText.m_Color.a  组件不存在", lines)
        self.assertEqual(self.line(lines, "Animation Track (1) "),
                         "Animation Track (1)  AnimationTrack  → 空  片段 无")
        self.assertIn("        'Nowhere' MyImage.m_Color.a  未查（轨道空绑定）", lines)
        self.assertEqual(self.line(lines, "汇总"),
                         "汇总（全部 4 条轨道，不受 --filter 影响）：空绑定 1 条，未解析曲线 2 条，Control 空目标 0 个")
        self.assertIn("    空绑定：Animation Track (1)（片段 0 个，有无限片段）", lines)
        self.assertEqual(len([x for x in lines if x.startswith("    未解析曲线：open/Animation Track/Recorded: ")]), 2)

    def test_filter_limits_tracks_but_not_summary(self):
        lines = self.timeline("--filter", "fx_glow")
        tracks = [x for x in lines if not x.startswith((" ", "Director", "汇总"))]
        self.assertEqual(tracks, ["open/fx_glow  ControlTrack  片段 0–1.84"])
        self.assertIn("空绑定 1 条，未解析曲线 2 条", self.line(lines, "汇总"))

    def test_track_types_fall_back_to_structure_without_package_meta(self):
        for meta in (self.root / "Library/PackageCache").rglob("*.meta"):
            meta.unlink()
        lines = self.timeline()
        self.assertIn("  AnimationTrack  → Popup  ", self.line(lines, "open/Animation Track "))
        self.assertIn("  ActivationTrack  → Popup/Panel/Gift/Icon  ", self.line(lines, "open/Activation Track "))
        self.assertIn("  ControlTrack  ", self.line(lines, "open/fx_glow "))
        self.assertIn("空绑定 1 条，未解析曲线 2 条", self.line(lines, "汇总"))

    def test_reports_director_guid_mismatch(self):
        meta = self.root / "Assets/Pop.playable.meta"
        meta.write_text(f"fileFormatVersion: 2\nguid: {'f' * 32}\n", encoding="utf-8")
        lines = self.timeline()
        self.assertTrue(self.line(lines, "Director Popup：").endswith("不一致"))
        self.assertIn("空绑定 3 条", self.line(lines, "汇总"))
