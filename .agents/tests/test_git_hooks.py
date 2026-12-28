"""Optional Git hooks: install, block and allow commits, block pushes, refuse foreign hooks, uninstall and status.

Each test runs in a temporary `git init` repository that carries a copy of the Workflow scripts and a minimal
project passing `verify --profile commit`; user and system Git configuration are isolated.
"""

import os
from pathlib import Path
import shutil
import subprocess
import sys
import unittest

from workflow_testing import REPO, TempProjectTestCase
from workflow_lib.checks import ONLINE_SKIP

ONLINE_TESTS = "GameUnity/Assets/Tests/PlayMode/OnlineMergeBoardTests.cs"
SCRIPTS = REPO / ".agents" / "scripts"
SKILL = "---\nname: demo\ndescription: 演示技能\n---\n\n# 演示\n"
FIXTURE = {
    "AGENTS.md": "# 规则\n",
    "CLAUDE.md": "@AGENTS.md\n",
    "README.md": "# 项目\n\n## AI 工作流\n\n见 AGENTS.md。\n",
    ".gitignore": ".agents/runs/\n__pycache__/\n",
    ".mcp.json": '{"mcpServers": {}}\n',
    ".codex/config.toml": "",
    "GameUnity/AGENTS.md": "# Unity\n",
    "GameUnity/CLAUDE.md": "@AGENTS.md\n",
    "GameServer/AGENTS.md": "# 服务端\n",
    "GameServer/CLAUDE.md": "@AGENTS.md\n",
    ONLINE_TESTS: f'Assert.Ignore("{ONLINE_SKIP}");\n',
    "GameUnity/Packages/com.unity.pipeline/package.json": "{}\n",
    "GameUnity/Packages/com.dgame.shared-gameplay/Runtime/Rules.cs": "public static class Rules { }\n",
    ".agents/skills/demo/SKILL.md": SKILL,
    ".agents/skills/demo/agents/openai.yaml": (
        'interface:\n  short_description: "演示技能：只用于提交前钩子单测里的临时 Git 工程"\n'
        '  default_prompt: "使用 $demo。"\npolicy:\n  allow_implicit_invocation: true\n'),
}


class GitHooksTests(TempProjectTestCase):
    def setUp(self):
        super().setUp()
        self.repo = Path(self.tmp.name) / "repo"
        self.repo.mkdir()
        empty = Path(self.tmp.name) / "gitconfig"
        empty.write_text("", encoding="utf-8")
        # 钩子单测可能在 pre-push 钩子里运行：去掉继承的 GIT_*，并隔离用户级与系统级 Git 配置。
        self.env = {key: value for key, value in os.environ.items() if not key.startswith("GIT_")}
        self.env.update(GIT_CONFIG_GLOBAL=str(empty), GIT_CONFIG_NOSYSTEM="1",
                        GIT_CEILING_DIRECTORIES=self.tmp.name)
        target = self.repo / ".agents" / "scripts"
        shutil.copytree(SCRIPTS / "workflow_lib", target / "workflow_lib",
                        ignore=shutil.ignore_patterns("__pycache__"))
        for name in ("workflow.py", "git_hooks.py", "tool-versions.json"):
            shutil.copy2(SCRIPTS / name, target / name)
        self.hooks = self.repo / ".git" / "hooks"

    def run_in(self, cwd, *args):
        return subprocess.run(args, cwd=cwd, env=self.env, capture_output=True, text=True,
                              encoding="utf-8", errors="replace", stdin=subprocess.DEVNULL, timeout=120)

    def git(self, *args, cwd=None):
        return self.run_in(cwd or self.repo, "git", *args)

    def script(self, action):
        return self.run_in(self.repo, sys.executable, "-X", "utf8", ".agents/scripts/git_hooks.py", action)

    def init(self, project=False):
        if project:
            for name, text in FIXTURE.items():
                path = self.repo / name
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_text(text, encoding="utf-8", newline="\n")
            for folder in ("Assets", "ProjectSettings"):
                (self.repo / "GameUnity" / folder).mkdir(parents=True, exist_ok=True)
        self.git("init", "-q", "-b", "main")
        self.git("config", "user.name", "t")
        self.git("config", "user.email", "t@t")
        self.git("add", "-A")
        self.assertEqual(self.git("commit", "-qm", "base").returncode, 0)

    def hooks_path(self):
        result = self.git("config", "--get", "core.hooksPath")
        return result.returncode, result.stdout

    def head(self):
        return self.git("rev-parse", "HEAD").stdout.strip()

    def test_installed_hooks_block_broken_commit_and_push_and_allow_fixed_commit(self):
        self.init(project=True)
        before = self.hooks_path()
        installed = self.script("install")
        self.assertEqual(installed.returncode, 0, installed.stderr)
        self.assertEqual(self.hooks_path(), before)
        python = Path(sys.executable).resolve().as_posix()
        for name, profile in (("pre-commit", "commit"), ("pre-push", "pre-merge")):
            lines = (self.hooks / name).read_text(encoding="utf-8").splitlines()
            self.assertEqual(lines[0], "#!/bin/sh")
            self.assertTrue(lines[1].startswith("# dgame-workflow-hook"))
            self.assertEqual(lines[2], f'exec "{python}" -X utf8 .agents/scripts/workflow.py verify --profile {profile}')

        skill = self.repo / ".agents/skills/demo/SKILL.md"
        skill.write_text(SKILL + "\n[参考](references/missing.md)\n", encoding="utf-8", newline="\n")
        self.git("add", "-A")
        base = self.head()
        rejected = self.git("commit", "-qm", "broken reference")
        self.assertNotEqual(rejected.returncode, 0)
        self.assertIn("Broken reference", rejected.stdout + rejected.stderr)
        self.assertEqual(self.head(), base)

        (skill.parent / "references").mkdir()
        (skill.parent / "references/missing.md").write_text("# 参考\n", encoding="utf-8", newline="\n")
        online = self.repo / ONLINE_TESTS
        online.write_text('Assert.Ignore("改过的原因");\n', encoding="utf-8", newline="\n")
        self.git("add", "-A")
        rejected = self.git("commit", "-qm", "changed skip reason")
        self.assertNotEqual(rejected.returncode, 0)
        self.assertIn("checks.ONLINE_SKIP", rejected.stdout + rejected.stderr)

        online.write_text(FIXTURE[ONLINE_TESTS], encoding="utf-8", newline="\n")
        self.git("add", "-A")
        accepted = self.git("commit", "-qm", "fixed reference")
        self.assertEqual(accepted.returncode, 0, accepted.stdout + accepted.stderr)
        self.assertNotEqual(self.head(), base)

        # 临时工程没有单测与 .NET 工程，pre-merge 必然非零：推送应被拒，远端不出现分支。
        remote = Path(self.tmp.name) / "remote.git"
        self.git("init", "-q", "--bare", str(remote))
        pushed = self.git("push", str(remote), "HEAD:refs/heads/main")
        self.assertNotEqual(pushed.returncode, 0)
        self.assertIn("headless-replay", pushed.stdout + pushed.stderr)  # pre-merge 才有的步骤
        self.assertNotEqual(self.git("rev-parse", "--verify", "-q", "refs/heads/main", cwd=remote).returncode, 0)
        self.assertEqual(self.hooks_path(), before)

    def test_install_refuses_foreign_hook_and_leaves_it_unchanged(self):
        self.init()
        before = self.hooks_path()
        foreign = self.hooks / "pre-commit"
        foreign.write_bytes(b"#!/bin/sh\r\necho mine\r\n")
        refused = self.script("install")
        self.assertEqual(refused.returncode, 2)
        self.assertIn("拒绝覆盖", refused.stderr)
        self.assertEqual(foreign.read_bytes(), b"#!/bin/sh\r\necho mine\r\n")
        self.assertFalse((self.hooks / "pre-push").exists())
        self.assertEqual(self.hooks_path(), before)

    def test_status_reports_three_states_and_uninstall_keeps_foreign_hook(self):
        self.init()
        before = self.hooks_path()
        python = Path(sys.executable).resolve().as_posix()
        self.assertEqual(self.script("status").stdout.splitlines(), ["pre-commit：未安装", "pre-push：未安装"])
        self.assertEqual(self.script("install").returncode, 0)
        foreign = self.hooks / "pre-commit"
        foreign.write_bytes(b"#!/bin/sh\necho mine\n")
        self.assertEqual(self.script("status").stdout.splitlines(),
                         ["pre-commit：其他钩子", f"pre-push：本脚本安装（{python}）"])

        removed = self.script("uninstall")
        self.assertEqual(removed.returncode, 0)
        self.assertEqual(foreign.read_bytes(), b"#!/bin/sh\necho mine\n")
        self.assertFalse((self.hooks / "pre-push").exists())
        self.assertEqual(self.script("status").stdout.splitlines(), ["pre-commit：其他钩子", "pre-push：未安装"])
        self.assertEqual(self.hooks_path(), before)

    def test_outside_a_git_repository_exits_2(self):
        refused = self.script("install")
        self.assertEqual(refused.returncode, 2)
        self.assertIn("不在 Git 仓库", refused.stderr)
        self.assertFalse(self.hooks.exists())


if __name__ == "__main__":
    unittest.main()
