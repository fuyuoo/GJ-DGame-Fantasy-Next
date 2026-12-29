"""workflow.py csc: a fake project with Library/Bee response files; the compiler process is a stand-in."""

import contextlib
import io
import os
from pathlib import Path
import types
import unittest
from unittest import mock

from workflow_testing import TempProjectTestCase, write_files
from workflow_lib import core

VERSION = "2022.3.62f3"
BEE = "Library/Bee/artifacts"
DATA = f"Unity {VERSION}/Editor/Data"


def response(*sources, editor=True, name="Game"):
    return "\n".join(["-target:library", f'-out:"{BEE}/E.dag/{name}.dll"', f'-refout:"{BEE}/E.dag/{name}.ref.dll"',
                      *(["-define:UNITY_EDITOR"] if editor else []), f'-r:"{BEE}/E.dag/Proto.ref.dll"', "-langversion:9.0",
                      *(f'"{path}"' for path in sources), ""])


class CscTests(TempProjectTestCase):
    def setUp(self):
        super().setUp()
        self.unity = self.project()
        self.programs = Path(self.tmp.name) / "Programs"
        write_files(self.programs, {f"{DATA}/NetCoreRuntime/dotnet.exe": "", f"{DATA}/DotNetSdkRoslyn/csc.dll": ""})
        write_files(self.unity, {
            "ProjectSettings/ProjectVersion.txt": f"m_EditorVersion: {VERSION}\n",
            "Assets/Game/Game.asmdef": '{"name": "Game"}', "Assets/Game/Kept.cs": "", "Assets/Game/Sub/New.cs": "",
            "Assets/Game/Editor/Tool.asmdef": '{"name": "Tool"}', "Assets/Game/Editor/Tool.cs": "",
            "Assets/Game/Docs~/Sample.cs": "",
            "Assets/More/More.asmref": '{"reference": "Game"}', "Assets/More/Joined.cs": "",
            "Library/PackageCache/pkg/Outside.cs": "",
            f"{BEE}/E.dag/Game.rsp": response("Assets/Game/Kept.cs", "Assets/Game/Gone.cs", "Assets/Game/Editor/Tool.cs",
                                              "Library/PackageCache/pkg/Outside.cs"),
        })
        self.outputs, self.commands = {}, []

    def execute(self, run, args, cwd=None, timeout=None):
        """Records the response file; `outputs` maps an assembly to its compiler output (then the exit code is 1)."""
        path = Path(str(args[-1])[1:])
        self.commands.append((list(map(str, args)), path.read_text(encoding="utf-8").splitlines(), run.path))
        output = self.outputs.get(path.stem, "")
        return types.SimpleNamespace(returncode=int(bool(output)), stdout=output, stderr="")

    def csc(self, *names):
        import workflow
        output = io.StringIO()
        with mock.patch.object(core.Run, "execute", lambda run, *a, **k: self.execute(run, *a, **k)), \
                mock.patch.dict(os.environ, {"ProgramFiles": str(self.programs)}), contextlib.redirect_stdout(output):
            code = workflow.main(["--project", str(self.unity), "csc", *names])
        return code, output.getvalue()

    def test_sources_follow_the_definition_folders_and_the_name_is_kept(self):
        code, out = self.csc("Game")
        self.assertEqual(code, 0, out)
        [(command, lines, folder)] = self.commands
        self.assertEqual([Path(part).name for part in command[:3]], ["dotnet.exe", "exec", "csc.dll"])
        self.assertEqual([line for line in lines if line.endswith('.cs"')],
                         [f'"{path}"' for path in ("Assets/Game/Kept.cs", "Assets/Game/Sub/New.cs", "Assets/More/Joined.cs",
                                                   "Library/PackageCache/pkg/Outside.cs")])
        self.assertEqual([line for line in lines if "out:" in line], [f'-out:"{(folder / "Game.dll").as_posix()}"'])
        self.assertIn(f'-r:"{BEE}/E.dag/Proto.ref.dll"', lines)
        self.assertIn("新增 2、去掉 2", out)
        self.assertIn("不代替 Unity 编译", out)

    def test_errors_are_printed_once_with_counts_and_stop_the_later_assemblies(self):
        error = "Assets\\Game\\Kept.cs(1,1): error CS0246: missing"
        self.outputs["Game"] = f"{error}\nAssets\\Game\\Kept.cs(2,1): warning CS0168: unused\n{error}\n"
        code, out = self.csc("Game", "Tool")
        self.assertEqual((code, len(self.commands)), (1, 1), out)
        self.assertEqual(out.count("error CS0246"), 1)
        self.assertNotIn("CS0168", out)
        self.assertIn("错误 1，警告 1", out)
        self.assertNotIn("asmdef 引用了", out)

    def test_a_failure_names_references_added_since_the_last_unity_compile(self):
        write_files(self.unity, {"Assets/Game/Game.asmdef": '{"name": "Game", "references": ["Proto", "Added", "GUID:12"]}'})
        self.outputs["Game"] = "Assets\\Game\\Kept.cs(1,1): error CS0246: missing"
        code, out = self.csc("Game")
        self.assertEqual(code, 1, out)
        self.assertIn("asmdef 引用了 Added，上次 Unity 编译时还没有", out)

    def test_the_newest_editor_compile_is_used_and_player_builds_are_not(self):
        write_files(self.unity, {f"{BEE}/P.dag/Game.rsp": response(editor=False),
                                 f"{BEE}/Old.dag/Game.rsp": response() + "-define:OLD\n"})
        os.utime(self.unity / BEE / "Old.dag" / "Game.rsp", (1, 1))
        self.assertEqual(self.csc("Game")[0], 0)
        self.assertIn("-define:UNITY_EDITOR", self.commands[0][1])
        self.assertNotIn("-define:OLD", self.commands[0][1])

    def test_an_assembly_named_first_replaces_the_reference_to_its_last_build(self):
        write_files(self.unity, {"Assets/Proto/Proto.asmdef": '{"name": "Proto"}',
                                 f"{BEE}/E.dag/Proto.rsp": response(name="Proto").replace('-r:', '-r:"x.dll"\n#')})
        code, out = self.csc("Proto", "Game")
        self.assertEqual(code, 0, out)
        _, lines, folder = self.commands[1]
        self.assertEqual([line for line in lines if line.startswith("-r:")], [f'-r:"{(folder / "Proto.dll").as_posix()}"'])

    def test_no_response_file_or_no_unity_is_blocked(self):
        code, out = self.csc("Nope")
        self.assertEqual((code, self.commands), (2, []), out)
        self.assertIn("没有 Nope 的 Editor 编译参数", out)
        (self.programs / DATA / "DotNetSdkRoslyn" / "csc.dll").unlink()
        self.assertEqual((self.csc("Game")[0], self.commands), (2, []))


if __name__ == "__main__":
    unittest.main()
