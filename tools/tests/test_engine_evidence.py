"""tools/check-engine-evidence.py の単体テスト（TS-M06 / TS-M07 陰性・正常系）。"""

from __future__ import annotations

import importlib.util
import json
from pathlib import Path
import sys
import tempfile
import unittest


REPO_ROOT = Path(__file__).resolve().parents[2]
SCRIPT_PATH = REPO_ROOT / "tools" / "check-engine-evidence.py"

spec = importlib.util.spec_from_file_location("check_engine_evidence", SCRIPT_PATH)
assert spec is not None and spec.loader is not None
mod = importlib.util.module_from_spec(spec)
sys.modules[spec.name] = mod
spec.loader.exec_module(mod)


def make_xml(cases: list[tuple[str, str, str]], root_result: str | None = None) -> str:
    """cases: [(assembly, fullname, result), ...]"""
    by_asm: dict[str, list[tuple[str, str]]] = {}
    for asm, full, res in cases:
        by_asm.setdefault(asm, []).append((full, res))

    total = len(cases)
    passed = sum(1 for _, _, r in cases if r == "Passed")
    failed = sum(1 for _, _, r in cases if r == "Failed")
    inconclusive = sum(1 for _, _, r in cases if r == "Inconclusive")
    skipped = sum(1 for _, _, r in cases if r == "Skipped")
    if root_result is None:
        if failed > 0:
            root_result = "Failed"
        elif passed > 0:
            root_result = "Passed"
        elif skipped > 0:
            root_result = "Skipped"
        else:
            root_result = "Passed"

    lines = [
        f'<test-run id="2" testcasecount="{total}" result="{root_result}" '
        f'total="{total}" passed="{passed}" failed="{failed}" inconclusive="{inconclusive}" skipped="{skipped}">'
    ]
    for asm, items in by_asm.items():
        at = len(items)
        ap = sum(1 for _, r in items if r == "Passed")
        af = sum(1 for _, r in items if r == "Failed")
        ai = sum(1 for _, r in items if r == "Inconclusive")
        as_ = sum(1 for _, r in items if r == "Skipped")
        ares = "Failed" if af > 0 else ("Passed" if ap > 0 else "Skipped")
        lines.append(
            f'  <test-suite type="Assembly" name="{asm}.dll" fullname="{asm}.dll" '
            f'result="{ares}" total="{at}" passed="{ap}" failed="{af}" inconclusive="{ai}" skipped="{as_}">'
        )
        for full, res in items:
            lines.append(f'    <test-case name="{full.split(".")[-1]}" fullname="{full}" result="{res}" />')
        lines.append("  </test-suite>")
    lines.append("</test-run>")
    return "\n".join(lines) + "\n"


def make_plan(
    req_id: str,
    platform: str,
    assemblies: list[str],
    required_leaves: list[dict[str, str]],
    allowed_skips: list[dict[str, str]] | None = None,
) -> dict:
    return {
        "schema": 1,
        "base": "0" * 40,
        "head": "1" * 40,
        "tree": "2" * 40,
        "run": "test-run-1",
        "changedPaths": ["packages/SaveData/a.cs"],
        "requirements": [
            {
                "id": req_id,
                "kind": "unity-test",
                "platform": platform,
                "target": "",
                "assemblies": assemblies,
                "filters": [],
                "requiredLeaves": required_leaves,
                "allowedSkips": allowed_skips or [],
            }
        ],
    }


class EngineEvidenceTests(unittest.TestCase):
    def setUp(self) -> None:
        self._tmp = tempfile.TemporaryDirectory()
        self.root = Path(self._tmp.name)

    def tearDown(self) -> None:
        self._tmp.cleanup()

    def _write(self, name: str, content: str) -> Path:
        p = self.root / name
        p.write_text(content, encoding="utf-8")
        return p

    def test_repo_allowed_skips_file_is_valid(self) -> None:
        rc = mod.main(["validate-allowed-skips", "--file", str(REPO_ROOT / "tools" / "verification-allowed-skips.json")])
        self.assertEqual(rc, 0)

    def test_allowed_skips_rejects_empty_reason_wildcard_unknown_key_duplicate(self) -> None:
        bad_cases = [
            {"schema": 1, "allowedSkips": [{"platform": "EditMode", "assembly": "A", "fullname": "A.B", "parameterCase": "", "reason": ""}]},
            {"schema": 1, "allowedSkips": [{"platform": "EditMode", "assembly": "A*", "fullname": "A.B", "parameterCase": "", "reason": "x"}]},
            {"schema": 1, "allowedSkips": [{"platform": "EditMode", "assembly": "A", "fullname": "A.B", "parameterCase": "", "reason": "x", "extra": "1"}]},
            {"schema": 1, "allowedSkips": [
                {"platform": "EditMode", "assembly": "A", "fullname": "A.B", "parameterCase": "", "reason": "x"},
                {"platform": "EditMode", "assembly": "A", "fullname": "A.B", "parameterCase": "", "reason": "y"},
            ]},
        ]
        for idx, payload in enumerate(bad_cases):
            p = self._write(f"bad_{idx}.json", json.dumps(payload))
            self.assertEqual(mod.main(["validate-allowed-skips", "--file", str(p)]), 2, f"case {idx}")

    def test_plan_passes_when_all_required_leaves_pass_and_records_plan_sha(self) -> None:
        xml = self._write(
            "res.xml",
            make_xml([
                ("UnityKits.SaveData.Unity.Tests.EditMode", "NS.T.TestA", "Passed"),
                ("UnityKits.SaveData.Unity.Tests.EditMode", "NS.T.TestB", "Passed"),
            ]),
        )
        log = self._write("unity.log", "Unity finished cleanly\n")
        plan = self._write(
            "plan.json",
            json.dumps(
                make_plan(
                    "smoke",
                    "EditMode",
                    ["UnityKits.SaveData.Unity.Tests.EditMode"],
                    [
                        {"platform": "EditMode", "assembly": "UnityKits.SaveData.Unity.Tests.EditMode", "fullname": "NS.T.TestA", "parameterCase": ""},
                        {"platform": "EditMode", "assembly": "UnityKits.SaveData.Unity.Tests.EditMode", "fullname": "NS.T.TestB", "parameterCase": ""},
                    ],
                )
            ),
        )
        ev = self.root / "ev"
        rc = mod.main([
            "verify-unity-test",
            "--xml", str(xml),
            "--log", str(log),
            "--platform", "EditMode",
            "--exit-code", "0",
            "--assembly", "UnityKits.SaveData.Unity.Tests.EditMode",
            "--plan", str(plan),
            "--requirement", "smoke",
            "--evidence-dir", str(ev),
        ])
        self.assertEqual(rc, 0)
        attempt = json.loads((ev / "attempt.json").read_text(encoding="utf-8"))
        self.assertEqual(attempt["planSha256"], mod.sha256_file(plan))
        self.assertTrue(attempt["passed"])

    def test_missing_one_required_leaf_even_with_consistent_totals_fails(self) -> None:
        xml = self._write(
            "res.xml",
            make_xml([("UnityKits.SaveData.Unity.Tests.EditMode", "NS.T.TestA", "Passed")]),
        )
        log = self._write("unity.log", "ok\n")
        plan = self._write(
            "plan.json",
            json.dumps(
                make_plan(
                    "smoke",
                    "EditMode",
                    ["UnityKits.SaveData.Unity.Tests.EditMode"],
                    [
                        {"platform": "EditMode", "assembly": "UnityKits.SaveData.Unity.Tests.EditMode", "fullname": "NS.T.TestA", "parameterCase": ""},
                        {"platform": "EditMode", "assembly": "UnityKits.SaveData.Unity.Tests.EditMode", "fullname": "NS.T.TestB", "parameterCase": ""},
                    ],
                )
            ),
        )
        rc = mod.main([
            "verify-unity-test",
            "--xml", str(xml),
            "--log", str(log),
            "--platform", "EditMode",
            "--exit-code", "0",
            "--assembly", "UnityKits.SaveData.Unity.Tests.EditMode",
            "--plan", str(plan),
            "--requirement", "smoke",
        ])
        self.assertEqual(rc, 1)

    def test_unexpected_skip_and_all_skipped_and_stale_allowed_skip_fail(self) -> None:
        log = self._write("unity.log", "ok\n")

        # 予定外 skip
        xml_unexp = self._write(
            "unexp.xml",
            make_xml([
                ("A", "NS.T.Pass1", "Passed"),
                ("A", "NS.T.Skip1", "Skipped"),
            ]),
        )
        plan_unexp = self._write(
            "plan_unexp.json",
            json.dumps(make_plan("r1", "EditMode", ["A"], [{"platform": "EditMode", "assembly": "A", "fullname": "NS.T.Pass1", "parameterCase": ""}])),
        )
        self.assertEqual(
            mod.main(["verify-unity-test", "--xml", str(xml_unexp), "--log", str(log), "--platform", "EditMode", "--exit-code", "0", "--assembly", "A", "--plan", str(plan_unexp), "--requirement", "r1"]),
            1,
        )

        # 許可 skip は別計上で合格
        plan_allow = self._write(
            "plan_allow.json",
            json.dumps(
                make_plan(
                    "r1",
                    "EditMode",
                    ["A"],
                    [{"platform": "EditMode", "assembly": "A", "fullname": "NS.T.Pass1", "parameterCase": ""}],
                    [{"platform": "EditMode", "assembly": "A", "fullname": "NS.T.Skip1", "parameterCase": "", "reason": "意図的"}],
                )
            ),
        )
        self.assertEqual(
            mod.main(["verify-unity-test", "--xml", str(xml_unexp), "--log", str(log), "--platform", "EditMode", "--exit-code", "0", "--assembly", "A", "--plan", str(plan_allow), "--requirement", "r1"]),
            0,
        )

        # 許可 skip が Passed になったら陳腐化で非 0
        xml_stale = self._write(
            "stale.xml",
            make_xml([
                ("A", "NS.T.Pass1", "Passed"),
                ("A", "NS.T.Skip1", "Passed"),
            ]),
        )
        self.assertEqual(
            mod.main(["verify-unity-test", "--xml", str(xml_stale), "--log", str(log), "--platform", "EditMode", "--exit-code", "0", "--assembly", "A", "--plan", str(plan_allow), "--requirement", "r1"]),
            1,
        )

        # 全件 skip は非 0
        xml_all_skip = self._write("allskip.xml", make_xml([("A", "NS.T.Skip1", "Skipped")]))
        self.assertEqual(
            mod.main(["verify-unity-test", "--xml", str(xml_all_skip), "--log", str(log), "--platform", "EditMode", "--exit-code", "0", "--assembly", "A"]),
            1,
        )

    def test_own_cs_and_unt_warning_in_unity_log_fails(self) -> None:
        xml = self._write("ok.xml", make_xml([("A", "NS.T.Pass1", "Passed")]))
        log_cs = self._write("cs.log", "packages/SaveData/Unity/Runtime/Foo.cs(12,5): warning CS0168: unused var\n")
        self.assertEqual(
            mod.main(["verify-unity-test", "--xml", str(xml), "--log", str(log_cs), "--platform", "EditMode", "--exit-code", "0", "--assembly", "A"]),
            1,
        )
        log_unt = self._write("unt.log", "sandbox/Assets/Demo/Bar.cs(8,1): warning UNT0001: Empty Unity message\n")
        self.assertEqual(
            mod.main(["verify-unity-test", "--xml", str(xml), "--log", str(log_unt), "--platform", "EditMode", "--exit-code", "0", "--assembly", "A"]),
            1,
        )

    def test_player_build_verification_positive_and_negatives(self) -> None:
        log_ok = self._write("p_ok.log", "[PlayerBuildCheck] success\n")
        rep_ok = self._write("p_ok.json", json.dumps({"run": "r-1", "target": "StandaloneLinux64", "result": "Succeeded", "errors": 0, "warnings": 0}))
        self.assertEqual(
            mod.main(["verify-player-build", "--report", str(rep_ok), "--log", str(log_ok), "--expected-run", "r-1", "--expected-target", "StandaloneLinux64", "--exit-code", "0"]),
            0,
        )

        # レポート欠落（終了 0 でも落とす）
        self.assertEqual(
            mod.main(["verify-player-build", "--report", str(self.root / "missing.json"), "--log", str(log_ok), "--expected-run", "r-1", "--expected-target", "StandaloneLinux64", "--exit-code", "0"]),
            1,
        )

        # 別 target
        rep_target = self._write("p_tgt.json", json.dumps({"run": "r-1", "target": "StandaloneWindows64", "result": "Succeeded", "errors": 0, "warnings": 0}))
        self.assertEqual(
            mod.main(["verify-player-build", "--report", str(rep_target), "--log", str(log_ok), "--expected-run", "r-1", "--expected-target", "StandaloneLinux64", "--exit-code", "0"]),
            1,
        )

        # 別試行 run
        rep_run = self._write("p_run.json", json.dumps({"run": "old-run", "target": "StandaloneLinux64", "result": "Succeeded", "errors": 0, "warnings": 0}))
        self.assertEqual(
            mod.main(["verify-player-build", "--report", str(rep_run), "--log", str(log_ok), "--expected-run", "r-1", "--expected-target", "StandaloneLinux64", "--exit-code", "0"]),
            1,
        )

        # 自前警告のみ
        log_warn = self._write("p_warn.log", "packages/Movement/Unity/Runtime/Foo.cs(3,1): warning CS0219: unused\n")
        self.assertEqual(
            mod.main(["verify-player-build", "--report", str(rep_ok), "--log", str(log_warn), "--expected-run", "r-1", "--expected-target", "StandaloneLinux64", "--exit-code", "0"]),
            1,
        )


if __name__ == "__main__":
    unittest.main()
