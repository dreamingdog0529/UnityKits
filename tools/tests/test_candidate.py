"""tools/check-candidate.py の単体テスト（plan / verify の正常系・陰性系）。"""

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


def create_mini_repo(root: Path) -> str:
    """Movement / Core / sandbox / sandbox-godot を持つ最小構成のテスト用 Git リポジトリを作成する。"""
    git_run(root, "init", "-b", "main")
    git_run(root, "config", "user.email", "test@example.com")
    git_run(root, "config", "user.name", "Test User")

    # UnityKits.slnx (Core のみ収録、Movement は非収録)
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

    # Movement (Unity 専用、slnx 非収録)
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

    # sandbox/Packages/manifest.json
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

    # sandbox-godot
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

    # allowed-skips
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
        "exit": 0,
        "planSha256": plan_sha256,
        "passed": True,
        "evidence": ev_entries,
    }
    if kind == "unity-test":
        meta["platform"] = req["platform"]
        meta["summary"] = {"total": 1, "passed": 1, "failed": 0, "inconclusive": 0, "skipped": 0}
    elif kind == "player-build":
        meta["player"] = {"run": plan["run"], "target": "StandaloneLinux64", "result": "Succeeded", "errors": 0, "warnings": 0}
    elif kind == "godot-test":
        meta["summary"] = {"total": 1, "passed": 1, "failed": 0}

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
        argv = [
            "plan",
            "--base",
            base,
            "--head",
            head,
            "--out",
            str(out),
            "--repo-root",
            str(self.repo),
        ]
        if extra:
            argv.extend(extra)
        return mod.main(argv)

    def test_plan_movement_runtime_requires_editmode_playmode_player_and_excludes_allowed_skip(self) -> None:
        head_sha = self._commit_change(
            "packages/Movement/Unity/Runtime/CharacterMotor.cs",
            "namespace UnityKits.Movement { public class CharacterMotor { public float Speed = 8f; } }\n",
        )
        plan_path = self.root / "plan.json"
        rc = self._run_plan(self.base_sha, head_sha, plan_path, ["--run", "run-move-1"])
        self.assertEqual(rc, 0)

        plan = json.loads(plan_path.read_text(encoding="utf-8"))
        self.assertEqual(plan["schema"], 1)
        self.assertEqual(plan["base"], self.base_sha)
        self.assertEqual(plan["head"], head_sha)
        self.assertEqual(plan["run"], "run-move-1")

        req_by_id = {r["id"]: r for r in plan["requirements"]}
        self.assertIn("unity-editmode", req_by_id)
        self.assertIn("unity-playmode", req_by_id)
        self.assertIn("unity-player-build", req_by_id)
        self.assertNotIn("dotnet-test", req_by_id)
        self.assertNotIn("godot-headless-test", req_by_id)

        edit_req = req_by_id["unity-editmode"]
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
        rc = self._run_plan(self.base_sha, head_sha, plan_path)
        self.assertEqual(rc, 0)

        plan = json.loads(plan_path.read_text(encoding="utf-8"))
        req_ids = {r["id"] for r in plan["requirements"]}
        self.assertEqual(req_ids, {"unity-editmode"})

    def test_plan_core_shared_runtime_requires_dotnet_unity_and_godot(self) -> None:
        head_sha = self._commit_change(
            "packages/Core/Unity/Runtime/Time/Time.cs",
            "namespace UnityKits.Time { public class TimeClock { public int Tick => 2; } }\n",
        )
        plan_path = self.root / "plan_core.json"
        rc = self._run_plan(self.base_sha, head_sha, plan_path)
        self.assertEqual(rc, 0)

        plan = json.loads(plan_path.read_text(encoding="utf-8"))
        req_ids = {r["id"] for r in plan["requirements"]}
        self.assertIn("dotnet-test", req_ids)
        self.assertIn("unity-editmode", req_ids)
        self.assertIn("unity-player-build", req_ids)
        self.assertIn("godot-headless-test", req_ids)

    def test_plan_rejects_missing_base_and_unclassified_path(self) -> None:
        # 無効な基点
        plan_path = self.root / "plan_bad_base.json"
        self.assertEqual(self._run_plan("0" * 40, self.base_sha, plan_path), 2)
        self.assertEqual(self._run_plan("nonexistent-ref", self.base_sha, plan_path), 2)

        # 未分類パス
        head_sha = self._commit_change("unclassified_blob.bin", "raw-data\n")
        self.assertEqual(self._run_plan(self.base_sha, head_sha, self.root / "plan_unclassified.json"), 2)

    def test_verify_positive_movement_all_requirements_satisfied(self) -> None:
        head_sha = self._commit_change(
            "packages/Movement/Unity/Runtime/CharacterMotor.cs",
            "namespace UnityKits.Movement { public class CharacterMotor { public float Speed = 9f; } }\n",
        )
        plan_path = self.root / "plan.json"
        self.assertEqual(self._run_plan(self.base_sha, head_sha, plan_path, ["--run", "r-ok"]), 0)
        plan = json.loads(plan_path.read_text(encoding="utf-8"))
        plan_sha = mod.sha256_file(plan_path)

        ev = self.root / "evidence"
        for req in plan["requirements"]:
            if req["kind"] == "unity-test":
                write_attempt(ev, req["id"], plan, plan_sha, req, {"results.xml": "<test-run/>", "unity.log": "ok\n"})
            elif req["kind"] == "player-build":
                write_attempt(ev, req["id"], plan, plan_sha, req, {"player-report.json": "{}", "unity.log": "ok\n"})

        self.assertEqual(mod.main(["verify", "--plan", str(plan_path), "--evidence", str(ev)]), 0)

    def test_verify_negative_movement_change_with_dotnet_only_fails(self) -> None:
        head_sha = self._commit_change(
            "packages/Movement/Unity/Runtime/CharacterMotor.cs",
            "namespace UnityKits.Movement { public class CharacterMotor { public float Speed = 10f; } }\n",
        )
        plan_path = self.root / "plan.json"
        self.assertEqual(self._run_plan(self.base_sha, head_sha, plan_path, ["--run", "r-dotnet-only"]), 0)
        plan = json.loads(plan_path.read_text(encoding="utf-8"))
        plan_sha = mod.sha256_file(plan_path)

        ev = self.root / "evidence_dotnet_only"
        # .NET の attempt だけ置いても Movement の Unity 要件を満たさないため非 0
        write_attempt(
            ev,
            "dotnet-test",
            plan,
            plan_sha,
            {"id": "dotnet-test", "kind": "dotnet-test"},
            {"test.trx": "<TestRun/>"},
        )
        self.assertEqual(mod.main(["verify", "--plan", str(plan_path), "--evidence", str(ev)]), 1)

    def test_verify_negative_godot_build_only_fails_and_full_godot_passes(self) -> None:
        head_sha = self._commit_change(
            "sandbox-godot/Scripts/TestRunnerNode.cs",
            'namespace UnityKits.SandboxGodot { class C { public const string CaseName = "Core.Godot_Smoke"; /* edit */ } }\n',
        )
        plan_path = self.root / "plan_godot.json"
        self.assertEqual(self._run_plan(self.base_sha, head_sha, plan_path, ["--run", "r-godot"]), 0)
        plan = json.loads(plan_path.read_text(encoding="utf-8"))
        plan_sha = mod.sha256_file(plan_path)
        godot_req = next(r for r in plan["requirements"] if r["id"] == "godot-headless-test")

        # Godot build だけ（results.json / godot.log 欠落）→ 非 0
        ev_build_only = self.root / "ev_godot_build_only"
        write_attempt(ev_build_only, "godot", plan, plan_sha, godot_req, {"build.log": "Build succeeded.\n"})
        self.assertEqual(mod.main(["verify", "--plan", str(plan_path), "--evidence", str(ev_build_only)]), 1)

        # 正常な Godot 証跡（build.log + godot.log + results.json）→ 0
        ev_ok = self.root / "ev_godot_ok"
        results_payload = json.dumps(
            {
                "Total": 1,
                "Passed": 1,
                "Failed": 0,
                "ElapsedMs": 12.5,
                "Cases": [{"Name": "Core.Godot_Smoke", "Passed": True, "Frames": 2, "ElapsedMs": 5.0, "Error": None}],
            }
        )
        write_attempt(
            ev_ok,
            "godot",
            plan,
            plan_sha,
            godot_req,
            {"build.log": "Build succeeded.\n", "godot.log": "[PASS] Core.Godot_Smoke\n", "results.json": results_payload},
        )
        self.assertEqual(mod.main(["verify", "--plan", str(plan_path), "--evidence", str(ev_ok)]), 0)

    def test_verify_negative_wrong_sha_plan_modified_evidence_tampered_missing_req(self) -> None:
        head_sha = self._commit_change(
            "packages/Movement/Unity/Runtime/CharacterMotor.cs",
            "namespace UnityKits.Movement { public class CharacterMotor { public float Speed = 11f; } }\n",
        )
        plan_path = self.root / "plan.json"
        self.assertEqual(self._run_plan(self.base_sha, head_sha, plan_path, ["--run", "r-neg"]), 0)
        plan = json.loads(plan_path.read_text(encoding="utf-8"))
        plan_sha = mod.sha256_file(plan_path)

        # 1. 別 SHA の attempt → 非 0
        ev_wrong_sha = self.root / "ev_wrong_sha"
        for req in plan["requirements"]:
            files = {"results.xml": "<test-run/>", "unity.log": "ok\n"} if req["kind"] == "unity-test" else {"player-report.json": "{}", "unity.log": "ok\n"}
            write_attempt(ev_wrong_sha, req["id"], plan, plan_sha, req, files, overrides={"head": self.base_sha})
        self.assertEqual(mod.main(["verify", "--plan", str(plan_path), "--evidence", str(ev_wrong_sha)]), 1)

        # 2. 未実施 requirement（unity-player-build を欠落）→ 非 0
        ev_missing = self.root / "ev_missing"
        for req in plan["requirements"]:
            if req["id"] == "unity-player-build":
                continue
            write_attempt(ev_missing, req["id"], plan, plan_sha, req, {"results.xml": "<test-run/>", "unity.log": "ok\n"})
        self.assertEqual(mod.main(["verify", "--plan", str(plan_path), "--evidence", str(ev_missing)]), 1)

        # 3. 証跡ファイル改ざん → 非 0
        ev_tamper = self.root / "ev_tamper"
        for req in plan["requirements"]:
            files = {"results.xml": "<test-run/>", "unity.log": "ok\n"} if req["kind"] == "unity-test" else {"player-report.json": "{}", "unity.log": "ok\n"}
            write_attempt(ev_tamper, req["id"], plan, plan_sha, req, files)
        (ev_tamper / "unity-editmode" / "results.xml").write_text("<test-run tampered='1'/>", encoding="utf-8")
        self.assertEqual(mod.main(["verify", "--plan", str(plan_path), "--evidence", str(ev_tamper)]), 1)

        # 4. plan.json 改変 → 非 0
        ev_plan_mod = self.root / "ev_plan_mod"
        for req in plan["requirements"]:
            files = {"results.xml": "<test-run/>", "unity.log": "ok\n"} if req["kind"] == "unity-test" else {"player-report.json": "{}", "unity.log": "ok\n"}
            write_attempt(ev_plan_mod, req["id"], plan, plan_sha, req, files)
        # 改変前の plan では合格する
        self.assertEqual(mod.main(["verify", "--plan", str(plan_path), "--evidence", str(ev_plan_mod)]), 0)
        # plan.json に 1 文字追記して改変すると planSha256 不一致で非 0
        plan_path.write_text(plan_path.read_text(encoding="utf-8") + " ", encoding="utf-8")
        self.assertEqual(mod.main(["verify", "--plan", str(plan_path), "--evidence", str(ev_plan_mod)]), 1)


if __name__ == "__main__":
    unittest.main()
