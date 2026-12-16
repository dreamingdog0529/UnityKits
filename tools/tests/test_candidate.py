"""tools/check-candidate.py の単体テスト（plan / verify / record-ci-attempt の正常系・陰性系）。"""

from __future__ import annotations

import hashlib
import importlib.util
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest


REPO_ROOT = Path(__file__).resolve().parents[2]
SCRIPT_PATH = REPO_ROOT / "tools" / "check-candidate.py"

spec = importlib.util.spec_from_file_location("check_candidate", SCRIPT_PATH)
assert spec is not None and spec.loader is not None
mod = importlib.util.module_from_spec(spec)
sys.modules[spec.name] = mod
spec.loader.exec_module(mod)


def sha256_bytes(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def git_run(cwd: Path, *args: str) -> str:
    env = dict(os.environ)
    env["GIT_CONFIG_GLOBAL"] = "/dev/null"
    env["GIT_CONFIG_NOSYSTEM"] = "1"
    proc = subprocess.run(
        ["git", "-c", "core.hooksPath=/dev/null", *args],
        cwd=str(cwd),
        env=env,
        capture_output=True,
        text=True,
        check=True,
    )
    return proc.stdout.strip()


def write_file(root: Path, rel: str, content: str) -> Path:
    path = root / rel
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(content, encoding="utf-8")
    return path


def make_valid_nunit_xml(req: dict) -> str:
    asm = req["assemblies"][0]
    cases = []
    for leaf in req["requiredLeaves"]:
        fn = leaf["fullname"] + leaf.get("parameterCase", "")
        cases.append(f'      <test-case name="{fn}" fullname="{fn}" result="Passed" />')
    body = "\n".join(cases)
    return (
        '<?xml version="1.0" encoding="utf-8"?>\n'
        '<test-run result="Passed">\n'
        f'  <test-suite type="Assembly" name="{asm}.dll" fullname="{asm}.dll" result="Passed">\n'
        f"{body}\n"
        "  </test-suite>\n"
        "</test-run>\n"
    )


def make_valid_player_report(req: dict) -> str:
    return json.dumps(
        {
            "target": req.get("target", "StandaloneLinux64"),
            "succeeded": True,
            "result": "Succeeded",
            "totalErrors": 0,
            "totalWarnings": 0,
            "outputPath": "Builds/player",
        }
    )


def make_valid_trx(project_path: str) -> str:
    stem = Path(project_path).stem
    return (
        '<?xml version="1.0" encoding="utf-8"?>\n'
        '<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">\n'
        "  <TestDefinitions>\n"
        f'    <UnitTest name="Smoke"><TestMethod codeBase="/tmp/{stem}.dll" className="T" name="Smoke" /></UnitTest>\n'
        "  </TestDefinitions>\n"
        '  <ResultSummary outcome="Completed">\n'
        '    <Counters total="1" executed="1" passed="1" failed="0" error="0" />\n'
        "  </ResultSummary>\n"
        "</TestRun>\n"
    )


def make_valid_files_for_req(req: dict) -> dict[str, str]:
    kind = req["kind"]
    if kind == "unity-test":
        return {"results.xml": make_valid_nunit_xml(req), "unity.log": "Batchmode finished cleanly.\n"}
    if kind == "player-build":
        return {"player-report.json": make_valid_player_report(req), "unity.log": "Player build succeeded.\n"}
    if kind == "godot-test":
        cases = [{"Name": c, "Passed": True, "Frames": 2, "ElapsedMs": 5.0, "Error": None} for c in req["requiredCases"]]
        results_payload = json.dumps({"Total": len(cases), "Passed": len(cases), "Failed": 0, "Cases": cases})
        return {"build.log": "Build succeeded.\n", "godot.log": "[PASS] all cases\n", "results.json": results_payload}
    if kind == "dotnet-test":
        return {f"{Path(p).stem}.trx": make_valid_trx(p) for p in req["projects"]}
    if kind == "static-check":
        checks = {c: {"passed": True, "exit": 0} for c in req["checks"]}
        return {"static-check-report.json": json.dumps({"checks": checks})}
    return {}


def create_mini_repo(root: Path) -> str:
    """Movement / Core / sandbox / sandbox-godot を持つ最小構成のテスト用 Git リポジトリを作成する。"""
    git_run(root, "init", "-b", "main")
    git_run(root, "config", "user.email", "test@example.com")
    git_run(root, "config", "user.name", "Test User")

    write_file(
        root,
        "UnityKits.slnx",
        """<Solution>
  <Folder Name="/Core/">
    <Project Path="packages/Core/src/UnityKits.Core/UnityKits.Core.csproj" />
    <Project Path="packages/Core/Godot/UnityKits.Core.Godot.csproj" />
    <Project Path="packages/Core/tests/UnityKits.Core.Tests/UnityKits.Core.Tests.csproj" />
  </Folder>
</Solution>
""",
    )
    write_file(
        root,
        "packages/Core/src/UnityKits.Core/UnityKits.Core.csproj",
        """<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="..\\..\\Unity\\Runtime\\Time\\*.cs" />
  </ItemGroup>
</Project>
""",
    )
    write_file(
        root,
        "packages/Core/Godot/UnityKits.Core.Godot.csproj",
        """<Project Sdk="Microsoft.NET.Sdk">
  <ItemGroup>
    <ProjectReference Include="..\\src\\UnityKits.Core\\UnityKits.Core.csproj" />
  </ItemGroup>
</Project>
""",
    )
    write_file(
        root,
        "packages/Core/Godot/GodotTimeDriverNode.cs",
        "namespace UnityKits.Time { public class GodotTimeDriverNode {} }\n",
    )
    write_file(
        root,
        "packages/Core/tests/UnityKits.Core.Tests/UnityKits.Core.Tests.csproj",
        """<Project Sdk="Microsoft.NET.Sdk">
  <ItemGroup>
    <ProjectReference Include="..\\..\\src\\UnityKits.Core\\UnityKits.Core.csproj" />
  </ItemGroup>
</Project>
""",
    )
    write_file(
        root,
        "packages/Core/Unity/package.json",
        json.dumps({"name": "com.dreamingdog0529.core", "version": "0.1.0"}),
    )
    write_file(
        root,
        "packages/Core/Unity/Runtime/UnityKits.Core.asmdef",
        json.dumps({"name": "UnityKits.Core", "references": [], "includePlatforms": []}),
    )
    write_file(
        root,
        "packages/Core/Unity/Runtime/Time/Time.cs",
        "namespace UnityKits.Time { public class TimeClock { public int Tick => 1; } }\n",
    )
    write_file(
        root,
        "packages/Core/Unity/Tests/EditMode/UnityKits.Core.Tests.EditMode.asmdef",
        json.dumps(
            {
                "name": "UnityKits.Core.Tests.EditMode",
                "references": ["UnityKits.Core"],
                "includePlatforms": ["Editor"],
                "defineConstraints": ["UNITY_INCLUDE_TESTS"],
            }
        ),
    )
    write_file(
        root,
        "packages/Core/Unity/Tests/EditMode/TimeTests.cs",
        """using NUnit.Framework;
namespace UnityKits.Core.Tests
{
    public sealed class TimeTests
    {
        [Test]
        public void Tick_Works() {}
    }
}
""",
    )
    write_file(
        root,
        "packages/Movement/Unity/package.json",
        json.dumps({"name": "com.dreamingdog0529.movement", "version": "0.9.0"}),
    )
    write_file(
        root,
        "packages/Movement/Unity/Runtime/UnityKits.Movement.asmdef",
        json.dumps({"name": "UnityKits.Movement", "references": [], "includePlatforms": []}),
    )
    write_file(
        root,
        "packages/Movement/Unity/Runtime/CharacterMotor.cs",
        "namespace UnityKits.Movement { public class CharacterMotor { public float Speed = 5f; } }\n",
    )
    write_file(
        root,
        "packages/Movement/Unity/Editor/UnityKits.Movement.Editor.asmdef",
        json.dumps(
            {
                "name": "UnityKits.Movement.Editor",
                "references": ["UnityKits.Movement"],
                "includePlatforms": ["Editor"],
            }
        ),
    )
    write_file(
        root,
        "packages/Movement/Unity/Editor/CharacterMotorEditor.cs",
        "namespace UnityKits.Movement.Editor { public class CharacterMotorEditor {} }\n",
    )
    write_file(
        root,
        "packages/Movement/Unity/Tests/EditMode/UnityKits.Movement.Tests.EditMode.asmdef",
        json.dumps(
            {
                "name": "UnityKits.Movement.Tests.EditMode",
                "references": ["UnityKits.Movement", "UnityKits.Movement.Editor"],
                "includePlatforms": ["Editor"],
                "defineConstraints": ["UNITY_INCLUDE_TESTS"],
            }
        ),
    )
    write_file(
        root,
        "packages/Movement/Unity/Tests/EditMode/MotorTests.cs",
        """using NUnit.Framework;
namespace UnityKits.Movement.Tests
{
    public sealed class MotorTests
    {
        [Test]
        public void Motor_Moves() {}

        [Test]
        public void Motor_OptionalSkip() {}
    }
}
""",
    )
    write_file(
        root,
        "packages/Movement/Unity/Tests/PlayMode/UnityKits.Movement.Tests.PlayMode.asmdef",
        json.dumps(
            {
                "name": "UnityKits.Movement.Tests.PlayMode",
                "references": ["UnityKits.Movement"],
                "includePlatforms": [],
                "defineConstraints": ["UNITY_INCLUDE_TESTS"],
            }
        ),
    )
    write_file(
        root,
        "packages/Movement/Unity/Tests/PlayMode/MotorPlayModeTests.cs",
        """using System.Collections;
using UnityEngine.TestTools;
namespace UnityKits.Movement.Tests
{
    public sealed class MotorPlayModeTests
    {
        [UnityTest]
        public IEnumerator Motor_StepsInPlayMode() { yield break; }
    }
}
""",
    )
    write_file(
        root,
        "sandbox/Packages/manifest.json",
        json.dumps(
            {
                "dependencies": {
                    "com.dreamingdog0529.core": "file:../../packages/Core/Unity",
                    "com.dreamingdog0529.movement": "file:../../packages/Movement/Unity",
                },
                "testables": [
                    "com.dreamingdog0529.core",
                    "com.dreamingdog0529.movement",
                ],
            }
        ),
    )
    write_file(
        root,
        "sandbox-godot/SandboxGodot.csproj",
        """<Project Sdk="Godot.NET.Sdk/4.7.2">
  <ItemGroup>
    <ProjectReference Include="..\\packages\\Core\\src\\UnityKits.Core\\UnityKits.Core.csproj" />
    <ProjectReference Include="..\\packages\\Core\\Godot\\UnityKits.Core.Godot.csproj" />
  </ItemGroup>
</Project>
""",
    )
    write_file(
        root,
        "sandbox-godot/Scripts/TestRunnerNode.cs",
        'namespace UnityKits.SandboxGodot { class C { public const string CaseName = "Core.Godot_Smoke"; } }\n',
    )
    write_file(
        root,
        "sandbox-godot/Scripts/AudioGodotTestCase.cs",
        'namespace UnityKits.SandboxGodot { class A { public const string CaseName = "Audio.Godot_Play"; } }\n',
    )
    write_file(
        root,
        "tools/verification-allowed-skips.json",
        json.dumps(
            {
                "schema": 1,
                "allowedSkips": [
                    {
                        "platform": "EditMode",
                        "assembly": "UnityKits.Movement.Tests.EditMode",
                        "fullname": "UnityKits.Movement.Tests.MotorTests.Motor_OptionalSkip",
                        "parameterCase": "",
                        "reason": "環境依存スキップのテスト用定義",
                    }
                ],
            }
        ),
    )

    git_run(root, "add", ".")
    git_run(root, "commit", "-m", "chore: initial fixture")
    return git_run(root, "rev-parse", "HEAD")


def write_attempt(
    evidence_root: Path,
    subdir: str,
    plan: dict,
    plan_sha256: str,
    req: dict,
    files: dict[str, str],
    overrides: dict | None = None,
) -> Path:
    attempt_dir = evidence_root / subdir
    attempt_dir.mkdir(parents=True, exist_ok=True)
    ev_entries: list[dict[str, str]] = []
    for rel, content in files.items():
        p = attempt_dir / rel
        p.parent.mkdir(parents=True, exist_ok=True)
        raw = content.encode("utf-8")
        p.write_bytes(raw)
        ev_entries.append({"path": rel, "sha256": sha256_bytes(raw)})

    kind = req["kind"]
    meta: dict = {
        "schema": 1,
        "kind": kind,
        "head": plan["head"],
        "tree": plan["tree"],
        "run": plan["run"],
        "id": req["id"],
        "attempt": 1,
        "exit": 0,
        "planSha256": plan_sha256,
        "passed": True,
        "evidence": ev_entries,
    }
    if kind == "unity-test":
        meta["platform"] = req["platform"]
        meta["summary"] = {"total": len(req.get("requiredLeaves", [])), "passed": len(req.get("requiredLeaves", [])), "failed": 0, "inconclusive": 0, "skipped": 0}
    elif kind == "player-build":
        meta["player"] = {"run": plan["run"], "target": "StandaloneLinux64", "result": "Succeeded", "errors": 0, "warnings": 0}
    elif kind == "godot-test":
        meta["summary"] = {"total": len(req.get("requiredCases", [])), "passed": len(req.get("requiredCases", [])), "failed": 0}

    if overrides:
        meta.update(overrides)

    attempt_path = attempt_dir / "attempt.json"
    attempt_path.write_text(json.dumps(meta, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    return attempt_path


class CandidateTests(unittest.TestCase):
    def setUp(self) -> None:
        self._tmp = tempfile.TemporaryDirectory()
        self.root = Path(self._tmp.name)
        self.repo = self.root / "repo"
        self.repo.mkdir()
        self.base_sha = create_mini_repo(self.repo)

    def tearDown(self) -> None:
        self._tmp.cleanup()

    def _commit_change(self, rel: str, content: str, msg: str = "fix: change") -> str:
        write_file(self.repo, rel, content)
        git_run(self.repo, "add", rel)
        git_run(self.repo, "commit", "-m", msg)
        return git_run(self.repo, "rev-parse", "HEAD")

    def _run_plan(self, base: str, head: str, out: Path, extra: list[str] | None = None) -> int:
        argv = ["plan", "--base", base, "--head", head, "--out", str(out), "--repo-root", str(self.repo)]
        if extra:
            argv.extend(extra)
        return mod.main(argv)

    def _run_verify(self, plan_path: Path, ev: Path, extra: list[str] | None = None) -> int:
        argv = ["verify", "--plan", str(plan_path), "--evidence", str(ev), "--repo-root", str(self.repo)]
        if extra:
            argv.extend(extra)
        return mod.main(argv)

    def test_plan_movement_runtime_emits_per_assembly_ids_and_excludes_allowed_skip(self) -> None:
        head_sha = self._commit_change(
            "packages/Movement/Unity/Runtime/CharacterMotor.cs",
            "namespace UnityKits.Movement { public class CharacterMotor { public float Speed = 8f; } }\n",
        )
        plan_path = self.root / "plan.json"
        self.assertEqual(self._run_plan(self.base_sha, head_sha, plan_path, ["--run", "run-move-1"]), 0)

        plan = json.loads(plan_path.read_text(encoding="utf-8"))
        req_by_id = {r["id"]: r for r in plan["requirements"]}
        self.assertIn("unity-editmode:UnityKits.Movement.Tests.EditMode", req_by_id)
        self.assertIn("unity-playmode:UnityKits.Movement.Tests.PlayMode", req_by_id)
        self.assertIn("unity-player-build", req_by_id)
        self.assertNotIn("dotnet-test", req_by_id)
        self.assertNotIn("godot-headless-test", req_by_id)

        edit_req = req_by_id["unity-editmode:UnityKits.Movement.Tests.EditMode"]
        req_fullnames = {l["fullname"] for l in edit_req["requiredLeaves"]}
        skip_fullnames = {s["fullname"] for s in edit_req["allowedSkips"]}
        self.assertIn("UnityKits.Movement.Tests.MotorTests.Motor_Moves", req_fullnames)
        self.assertNotIn("UnityKits.Movement.Tests.MotorTests.Motor_OptionalSkip", req_fullnames)
        self.assertIn("UnityKits.Movement.Tests.MotorTests.Motor_OptionalSkip", skip_fullnames)

    def test_plan_editor_only_requires_only_editmode(self) -> None:
        head_sha = self._commit_change(
            "packages/Movement/Unity/Editor/CharacterMotorEditor.cs",
            "namespace UnityKits.Movement.Editor { public class CharacterMotorEditor { public int X => 1; } }\n",
        )
        plan_path = self.root / "plan_editor.json"
        self.assertEqual(self._run_plan(self.base_sha, head_sha, plan_path), 0)
        plan = json.loads(plan_path.read_text(encoding="utf-8"))
        req_ids = {r["id"] for r in plan["requirements"]}
        self.assertEqual(req_ids, {"unity-editmode:UnityKits.Movement.Tests.EditMode"})

    def test_plan_core_shared_runtime_discovers_all_godot_script_cases(self) -> None:
        head_sha = self._commit_change(
            "packages/Core/Unity/Runtime/Time/Time.cs",
            "namespace UnityKits.Time { public class TimeClock { public int Tick => 2; } }\n",
        )
        plan_path = self.root / "plan_core.json"
        self.assertEqual(self._run_plan(self.base_sha, head_sha, plan_path), 0)
        plan = json.loads(plan_path.read_text(encoding="utf-8"))
        req_by_id = {r["id"]: r for r in plan["requirements"]}
        self.assertIn("dotnet-test", req_by_id)
        self.assertIn("unity-editmode:UnityKits.Core.Tests.EditMode", req_by_id)
        self.assertIn("unity-player-build", req_by_id)
        self.assertIn("godot-headless-test", req_by_id)
        # J-094: 別ファイル AudioGodotTestCase.cs のケースも収録される
        self.assertEqual(
            req_by_id["godot-headless-test"]["requiredCases"],
            ["Audio.Godot_Play", "Core.Godot_Smoke"],
        )

    def test_plan_reads_head_tree_ignoring_dirty_working_tree(self) -> None:
        head_sha = self._commit_change(
            "packages/Movement/Unity/Runtime/CharacterMotor.cs",
            "namespace UnityKits.Movement { public class CharacterMotor { public float Speed = 12f; } }\n",
        )
        # 作業ツリーだけを壊してテストメソッドを削除しても head のツリーから正しく導出される
        write_file(self.repo, "packages/Movement/Unity/Tests/EditMode/MotorTests.cs", "// dirty\n")
        plan_path = self.root / "plan_dirty.json"
        self.assertEqual(self._run_plan(self.base_sha, head_sha, plan_path), 0)
        plan = json.loads(plan_path.read_text(encoding="utf-8"))
        edit_req = next(r for r in plan["requirements"] if r["id"] == "unity-editmode:UnityKits.Movement.Tests.EditMode")
        req_fullnames = {l["fullname"] for l in edit_req["requiredLeaves"]}
        self.assertIn("UnityKits.Movement.Tests.MotorTests.Motor_Moves", req_fullnames)

    def test_plan_fails_closed_on_malformed_asmdef(self) -> None:
        head_sha = self._commit_change(
            "packages/Movement/Unity/Runtime/UnityKits.Movement.asmdef",
            "{ invalid json",
        )
        plan_path = self.root / "plan_bad_asmdef.json"
        self.assertEqual(self._run_plan(self.base_sha, head_sha, plan_path), 2)

    def test_plan_engine_evidence_change_requires_playmode_too(self) -> None:
        head_sha = self._commit_change("tools/check-engine-evidence.py", "# edit\n")
        plan_path = self.root / "plan_tools.json"
        self.assertEqual(self._run_plan(self.base_sha, head_sha, plan_path), 0)
        plan = json.loads(plan_path.read_text(encoding="utf-8"))
        req_ids = {r["id"] for r in plan["requirements"]}
        self.assertIn("unity-editmode:UnityKits.Movement.Tests.EditMode", req_ids)
        self.assertIn("unity-playmode:UnityKits.Movement.Tests.PlayMode", req_ids)
        self.assertIn("unity-player-build", req_ids)

    def test_plan_rejects_missing_base_and_unclassified_path(self) -> None:
        plan_path = self.root / "plan_bad_base.json"
        self.assertEqual(self._run_plan("0" * 40, self.base_sha, plan_path), 2)
        self.assertEqual(self._run_plan("nonexistent-ref", self.base_sha, plan_path), 2)
        head_sha = self._commit_change("unclassified_blob.bin", "raw-data\n")
        self.assertEqual(self._run_plan(self.base_sha, head_sha, self.root / "plan_unclassified.json"), 2)

    def test_verify_positive_and_rejects_empty_xml_or_warnings(self) -> None:
        head_sha = self._commit_change(
            "packages/Movement/Unity/Runtime/CharacterMotor.cs",
            "namespace UnityKits.Movement { public class CharacterMotor { public float Speed = 9f; } }\n",
        )
        plan_path = self.root / "plan.json"
        self.assertEqual(self._run_plan(self.base_sha, head_sha, plan_path, ["--run", "r-ok"]), 0)
        plan = json.loads(plan_path.read_text(encoding="utf-8"))
        plan_sha = mod.sha256_file(plan_path)

        # 正常な実 XML / player-report / log で合格
        ev_ok = self.root / "evidence_ok"
        for req in plan["requirements"]:
            write_attempt(ev_ok, req["id"].replace(":", "_"), plan, plan_sha, req, make_valid_files_for_req(req))
        self.assertEqual(self._run_verify(plan_path, ev_ok), 0)

        # R19: 空の <test-run/> と {} は不合格になる
        ev_hollow = self.root / "evidence_hollow"
        for req in plan["requirements"]:
            files = {"results.xml": "<test-run/>", "unity.log": "ok\n"} if req["kind"] == "unity-test" else {"player-report.json": "{}", "unity.log": "ok\n"}
            write_attempt(ev_hollow, req["id"].replace(":", "_"), plan, plan_sha, req, files)
        self.assertEqual(self._run_verify(plan_path, ev_hollow), 1)

        # R19: unity.log に警告があると不合格になる
        ev_warn = self.root / "evidence_warn"
        for req in plan["requirements"]:
            files = make_valid_files_for_req(req)
            if req["kind"] == "unity-test":
                files["unity.log"] = "Assets/Foo.cs(10,5): warning CS0168: unused\n"
            write_attempt(ev_warn, req["id"].replace(":", "_"), plan, plan_sha, req, files)
        self.assertEqual(self._run_verify(plan_path, ev_warn), 1)

    def test_verify_negative_dropped_requirement_in_plan_fails_rederivation(self) -> None:
        head_sha = self._commit_change(
            "packages/Movement/Unity/Runtime/CharacterMotor.cs",
            "namespace UnityKits.Movement { public class CharacterMotor { public float Speed = 13f; } }\n",
        )
        plan_path = self.root / "plan_tampered.json"
        self.assertEqual(self._run_plan(self.base_sha, head_sha, plan_path, ["--run", "r-drop"]), 0)
        plan = json.loads(plan_path.read_text(encoding="utf-8"))
        # player-build 要件を plan から削っても verify の再導出で検知する
        plan["requirements"] = [r for r in plan["requirements"] if r["id"] != "unity-player-build"]
        plan_path.write_text(json.dumps(plan, indent=2) + "\n", encoding="utf-8")
        plan_sha = mod.sha256_file(plan_path)
        ev = self.root / "ev_drop"
        for req in plan["requirements"]:
            write_attempt(ev, req["id"].replace(":", "_"), plan, plan_sha, req, make_valid_files_for_req(req))
        self.assertEqual(self._run_verify(plan_path, ev), 1)

    def test_verify_negative_orphan_unknown_id_and_later_failure(self) -> None:
        head_sha = self._commit_change(
            "packages/Movement/Unity/Editor/CharacterMotorEditor.cs",
            "namespace UnityKits.Movement.Editor { public class CharacterMotorEditor { public int X => 2; } }\n",
        )
        plan_path = self.root / "plan_retry.json"
        self.assertEqual(self._run_plan(self.base_sha, head_sha, plan_path, ["--run", "r-retry"]), 0)
        plan = json.loads(plan_path.read_text(encoding="utf-8"))
        plan_sha = mod.sha256_file(plan_path)
        req = plan["requirements"][0]

        # 壊れた attempt.json が混ざっていると不合格 (R43)
        ev_orphan = self.root / "ev_orphan"
        write_attempt(ev_orphan, "a1", plan, plan_sha, req, make_valid_files_for_req(req))
        (ev_orphan / "broken").mkdir(parents=True)
        (ev_orphan / "broken" / "attempt.json").write_text("{broken", encoding="utf-8")
        self.assertEqual(self._run_verify(plan_path, ev_orphan), 1)

        # 未知 id の attempt.json が混ざっていると不合格 (R43)
        ev_unknown = self.root / "ev_unknown"
        write_attempt(ev_unknown, "a1", plan, plan_sha, req, make_valid_files_for_req(req))
        write_attempt(ev_unknown, "u1", plan, plan_sha, {"id": "unknown-req", "kind": "static-check"}, {"static-check-report.json": "{}"})
        self.assertEqual(self._run_verify(plan_path, ev_unknown), 1)

        # attempt=1 合格の後に attempt=2 が失敗したら不合格 (R43)
        ev_regress = self.root / "ev_regress"
        write_attempt(ev_regress, "a1", plan, plan_sha, req, make_valid_files_for_req(req), overrides={"attempt": 1})
        write_attempt(ev_regress, "a2", plan, plan_sha, req, {"results.xml": "<test-run/>", "unity.log": "ok\n"}, overrides={"attempt": 2, "passed": False, "exit": 1})
        self.assertEqual(self._run_verify(plan_path, ev_regress), 1)

        # attempt=1 失敗の後に attempt=2 が合格なら通過 (R43)
        ev_recovered = self.root / "ev_recovered"
        write_attempt(ev_recovered, "a1", plan, plan_sha, req, {"results.xml": "<test-run/>", "unity.log": "ok\n"}, overrides={"attempt": 1, "passed": False, "exit": 1})
        write_attempt(ev_recovered, "a2", plan, plan_sha, req, make_valid_files_for_req(req), overrides={"attempt": 2})
        self.assertEqual(self._run_verify(plan_path, ev_recovered), 0)

    def test_verify_godot_log_error_fails_and_full_godot_passes(self) -> None:
        head_sha = self._commit_change(
            "sandbox-godot/Scripts/TestRunnerNode.cs",
            'namespace UnityKits.SandboxGodot { class C { public const string CaseName = "Core.Godot_Smoke"; /* edit */ } }\n',
        )
        plan_path = self.root / "plan_godot.json"
        self.assertEqual(self._run_plan(self.base_sha, head_sha, plan_path, ["--run", "r-godot"]), 0)
        plan = json.loads(plan_path.read_text(encoding="utf-8"))
        plan_sha = mod.sha256_file(plan_path)
        godot_req = next(r for r in plan["requirements"] if r["id"] == "godot-headless-test")

        # Godot log に ERROR: があると不合格
        ev_err = self.root / "ev_godot_err"
        files = make_valid_files_for_req(godot_req)
        files["godot.log"] = "ERROR: something failed\n"
        write_attempt(ev_err, "godot", plan, plan_sha, godot_req, files)
        self.assertEqual(self._run_verify(plan_path, ev_err), 1)

        # 正常な Godot 証跡で合格
        ev_ok = self.root / "ev_godot_ok"
        write_attempt(ev_ok, "godot", plan, plan_sha, godot_req, make_valid_files_for_req(godot_req))
        self.assertEqual(self._run_verify(plan_path, ev_ok), 0)

    def test_record_ci_attempt_verifies_trx_and_static_report(self) -> None:
        head_sha = self._commit_change("README.md", "# updated\n")
        head_sha = self._commit_change(
            "packages/Core/Unity/Runtime/Time/Time.cs",
            "namespace UnityKits.Time { public class TimeClock { public int Tick => 3; } }\n",
        )
        plan_path = self.root / "plan_ci.json"
        self.assertEqual(self._run_plan(self.base_sha, head_sha, plan_path, ["--run", "r-ci"]), 0)
        plan = json.loads(plan_path.read_text(encoding="utf-8"))

        trx_dir = self.root / "trx"
        trx_dir.mkdir()
        (trx_dir / "UnityKits.Core.Tests.trx").write_text(
            make_valid_trx("packages/Core/tests/UnityKits.Core.Tests/UnityKits.Core.Tests.csproj"),
            encoding="utf-8",
        )
        static_rep = self.root / "static-report.json"
        static_rep.write_text(
            json.dumps(
                {
                    "checks": {
                        "csharpier": {"passed": True, "exit": 0},
                        "uss": {"passed": True, "exit": 0},
                        "repo-consistency": {"passed": True, "exit": 0},
                        "python-unit-tests": {"passed": True, "exit": 0},
                    }
                }
            ),
            encoding="utf-8",
        )

        ev_ci = self.root / "ev_ci"
        self.assertEqual(
            mod.main(
                [
                    "record-ci-attempt",
                    "--plan",
                    str(plan_path),
                    "--requirement",
                    "static-check",
                    "--evidence-dir",
                    str(ev_ci / "static-check"),
                    "--static-report",
                    str(static_rep),
                ]
            ),
            0,
        )
        self.assertEqual(
            mod.main(
                [
                    "record-ci-attempt",
                    "--plan",
                    str(plan_path),
                    "--requirement",
                    "dotnet-test",
                    "--evidence-dir",
                    str(ev_ci / "dotnet-test"),
                    "--trx-dir",
                    str(trx_dir),
                ]
            ),
            0,
        )
        self.assertEqual(self._run_verify(plan_path, ev_ci, ["--allow-kinds", "static-check,dotnet-test"]), 0)


if __name__ == "__main__":
    unittest.main()
