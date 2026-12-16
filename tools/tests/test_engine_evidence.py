"""tools/check-engine-evidence.py の単体テスト（TS-M06 / TS-M07 正常系・陰性系・B02 回帰）。"""

from __future__ import annotations

import contextlib
import importlib.util
import io
import json
from pathlib import Path
import sys
import tempfile
import unittest
from xml.sax.saxutils import escape as xml_escape


REPO_ROOT = Path(__file__).resolve().parents[2]
SCRIPT_PATH = REPO_ROOT / "tools" / "check-engine-evidence.py"

spec = importlib.util.spec_from_file_location("check_engine_evidence", SCRIPT_PATH)
assert spec is not None and spec.loader is not None
mod = importlib.util.module_from_spec(spec)
sys.modules[spec.name] = mod
spec.loader.exec_module(mod)


def current_git_head_and_tree() -> tuple[str, str]:
    head, tree = mod.git_head_and_tree()
    return (head or "1" * 40), (tree or "2" * 40)


def make_xml(
    cases: list[tuple[str, str, str] | tuple[str, str, str, str]],
    root_result: str | None = None,
) -> str:
    """cases: [(assembly, fullname, result[, reason]), ...]"""
    by_asm: dict[str, list[tuple[str, str, str]]] = {}
    for entry in cases:
        if len(entry) == 4:
            asm, full, res, reason = entry
        else:
            asm, full, res = entry
            reason = ""
        by_asm.setdefault(asm, []).append((full, res, reason))

    total = len(cases)
    passed = sum(1 for e in cases if e[2] == "Passed")
    failed = sum(1 for e in cases if e[2] == "Failed")
    inconclusive = sum(1 for e in cases if e[2] == "Inconclusive")
    skipped = sum(1 for e in cases if e[2] == "Skipped")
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
        ap = sum(1 for _, r, _ in items if r == "Passed")
        af = sum(1 for _, r, _ in items if r == "Failed")
        ai = sum(1 for _, r, _ in items if r == "Inconclusive")
        as_ = sum(1 for _, r, _ in items if r == "Skipped")
        ares = "Failed" if af > 0 else ("Passed" if ap > 0 else "Skipped")
        lines.append(
            f'  <test-suite type="Assembly" name="{asm}.dll" fullname="{asm}.dll" '
            f'result="{ares}" total="{at}" passed="{ap}" failed="{af}" inconclusive="{ai}" skipped="{as_}">'
        )
        for full, res, reason in items:
            name = full.split(".")[-1]
            if reason:
                lines.append(f'    <test-case name="{name}" fullname="{full}" result="{res}">')
                lines.append(f"      <reason><message>{xml_escape(reason)}</message></reason>")
                lines.append("    </test-case>")
            else:
                lines.append(f'    <test-case name="{name}" fullname="{full}" result="{res}" />')
        lines.append("  </test-suite>")
    lines.append("</test-run>")
    return "\n".join(lines) + "\n"


def make_plan(
    req_id: str,
    platform: str,
    assemblies: list[str],
    required_leaves: list[dict[str, str]],
    allowed_skips: list[dict[str, str]] | None = None,
    filters: list[str] | None = None,
    head: str | None = None,
    tree: str | None = None,
) -> dict:
    cur_head, cur_tree = current_git_head_and_tree()
    return {
        "schema": 1,
        "base": "a" * 40,
        "head": head if head is not None else cur_head,
        "tree": tree if tree is not None else cur_tree,
        "run": "test-run-1",
        "changedPaths": ["packages/SaveData/a.cs"],
        "requirements": [
            {
                "id": req_id,
                "kind": "unity-test",
                "platform": platform,
                "target": "",
                "assemblies": assemblies,
                "filters": filters or [],
                "requiredLeaves": required_leaves,
                "allowedSkips": allowed_skips or [],
            }
        ],
    }


def make_player_plan(
    req_id: str = "unity-player-build",
    target: str = "StandaloneLinux64",
    head: str | None = None,
    tree: str | None = None,
) -> dict:
    cur_head, cur_tree = current_git_head_and_tree()
    return {
        "schema": 1,
        "base": "a" * 40,
        "head": head if head is not None else cur_head,
        "tree": tree if tree is not None else cur_tree,
        "run": "player-plan-run-1",
        "changedPaths": ["packages/SaveData/a.cs"],
        "requirements": [
            {
                "id": req_id,
                "kind": "player-build",
                "target": target,
            }
        ],
    }


def make_godot_plan(
    req_id: str = "godot-headless-test",
    required_cases: list[str] | None = None,
    filters: list[str] | None = None,
    head: str | None = None,
    tree: str | None = None,
) -> dict:
    cur_head, cur_tree = current_git_head_and_tree()
    return {
        "schema": 1,
        "base": "a" * 40,
        "head": head if head is not None else cur_head,
        "tree": tree if tree is not None else cur_tree,
        "run": "godot-plan-run-1",
        "changedPaths": ["sandbox-godot/Scripts/TestRunnerNode.cs"],
        "requirements": [
            {
                "id": req_id,
                "kind": "godot-test",
                "project": "sandbox-godot/SandboxGodot.csproj",
                "filters": filters or [],
                "requiredCases": required_cases if required_cases is not None else ["Core.Smoke"],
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
        p.parent.mkdir(parents=True, exist_ok=True)
        p.write_text(content, encoding="utf-8")
        return p

    def _run_capture(self, argv: list[str]) -> tuple[int, str, str]:
        out = io.StringIO()
        err = io.StringIO()
        with contextlib.redirect_stdout(out), contextlib.redirect_stderr(err):
            rc = mod.main(argv)
        return rc, out.getvalue(), err.getvalue()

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
                    "unity-editmode:UnityKits.SaveData.Unity.Tests.EditMode",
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
            "--requirement", "unity-editmode:UnityKits.SaveData.Unity.Tests.EditMode",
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
                ("A", "NS.T.Skip1", "Skipped", "意図的"),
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

        # 許可 skip は理由一致で別計上合格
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
        xml_all_skip = self._write("allskip.xml", make_xml([("A", "NS.T.Skip1", "Skipped", "意図的")]))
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

    # --- R44: Unity 生ログ欠落・空ファイルは警告 0 件として合格させない ---
    def test_r44_missing_or_empty_unity_log_fails(self) -> None:
        xml = self._write("ok.xml", make_xml([("A", "NS.T.Pass1", "Passed")]))
        empty_log = self._write("empty.log", "")
        ws_log = self._write("ws.log", "   \n\t\n")
        missing_log = self.root / "does_not_exist.log"

        for bad_log in (missing_log, empty_log, ws_log):
            rc = mod.main([
                "verify-unity-test", "--xml", str(xml), "--log", str(bad_log),
                "--platform", "EditMode", "--exit-code", "0", "--assembly", "A",
            ])
            self.assertEqual(rc, 1, f"unity-test should fail for log={bad_log}")

        rep_ok = self._write("rep.json", json.dumps({"run": "r-1", "target": "StandaloneLinux64", "result": "Succeeded", "errors": 0, "warnings": 0}))
        for bad_log in (missing_log, empty_log, ws_log):
            rc = mod.main([
                "verify-player-build", "--report", str(rep_ok), "--log", str(bad_log),
                "--expected-run", "r-1", "--expected-target", "StandaloneLinux64", "--exit-code", "0",
            ])
            self.assertEqual(rc, 1, f"player-build should fail for log={bad_log}")

    # --- R45: 許可 skip の leaf 自体が消滅した場合の陳腐化検知 ---
    def test_r45_disappeared_allowed_skip_leaf_fails(self) -> None:
        log = self._write("unity.log", "ok\n")
        xml_only_pass = self._write("pass_only.xml", make_xml([("A", "NS.T.Pass1", "Passed")]))

        # plan 経路で許可 skip の leaf が消えている
        plan_allow = self._write(
            "plan_disappeared.json",
            json.dumps(
                make_plan(
                    "unity-editmode:A",
                    "EditMode",
                    ["A"],
                    [{"platform": "EditMode", "assembly": "A", "fullname": "NS.T.Pass1", "parameterCase": ""}],
                    [{"platform": "EditMode", "assembly": "A", "fullname": "NS.T.RemovedSkip", "parameterCase": "", "reason": "古い理由"}],
                )
            ),
        )
        ev = self.root / "ev_r45"
        rc = mod.main([
            "verify-unity-test", "--xml", str(xml_only_pass), "--log", str(log),
            "--platform", "EditMode", "--exit-code", "0", "--assembly", "A",
            "--plan", str(plan_allow), "--requirement", "unity-editmode:A",
            "--evidence-dir", str(ev),
        ])
        self.assertEqual(rc, 1)
        attempt = json.loads((ev / "attempt.json").read_text(encoding="utf-8"))
        self.assertEqual(attempt["summary"]["staleAllowedSkips"], 1)

        # local 経路でも同一 platform/assembly の許可 skip が消えていれば失敗
        skips_file = self._write(
            "skips.json",
            json.dumps({
                "schema": 1,
                "allowedSkips": [
                    {"platform": "EditMode", "assembly": "A", "fullname": "NS.T.RemovedSkip", "parameterCase": "", "reason": "古い理由"},
                ],
            }),
        )
        rc_local = mod.main([
            "verify-unity-test", "--xml", str(xml_only_pass), "--log", str(log),
            "--platform", "EditMode", "--exit-code", "0", "--assembly", "A",
            "--allowed-skips", str(skips_file),
        ])
        self.assertEqual(rc_local, 1)

    # --- R46: Player ビルドの対象が環境変数/引数で plan を上書きできない ---
    def test_r46_player_build_rejects_target_override_against_plan(self) -> None:
        log = self._write("p.log", "[PlayerBuildCheck] ok\n")
        plan = self._write("player_plan.json", json.dumps(make_player_plan(target="StandaloneLinux64")))
        rep_win = self._write("rep_win.json", json.dumps({"run": "r-1", "target": "StandaloneWindows64", "result": "Succeeded", "errors": 0, "warnings": 0}))
        rep_lin = self._write("rep_lin.json", json.dumps({"run": "r-1", "target": "StandaloneLinux64", "result": "Succeeded", "errors": 0, "warnings": 0}))

        # plan は Linux64 なのに Windows64 を渡して上書きしようとすると失敗
        self.assertEqual(
            mod.main([
                "verify-player-build", "--report", str(rep_win), "--log", str(log),
                "--expected-run", "r-1", "--expected-target", "StandaloneWindows64",
                "--exit-code", "0", "--plan", str(plan), "--requirement", "unity-player-build",
            ]),
            1,
        )
        # 一致時は合格
        self.assertEqual(
            mod.main([
                "verify-player-build", "--report", str(rep_lin), "--log", str(log),
                "--expected-run", "r-1", "--expected-target", "StandaloneLinux64",
                "--exit-code", "0", "--plan", str(plan), "--requirement", "unity-player-build",
            ]),
            0,
        )

    # --- N51: suite 状態・欠落属性・許可 skip 実理由の照合 ---
    def test_n51_suite_state_missing_attr_and_skip_reason_mismatch_fail(self) -> None:
        log = self._write("u.log", "ok\n")

        # 1) test-suite が Failed（OneTimeSetUp 失敗等、子 leaf なし・件数属性なし）
        xml_suite_fail = self._write(
            "suite_fail.xml",
            '<test-run result="Passed" total="1" passed="1" failed="0" inconclusive="0" skipped="0">\n'
            '  <test-suite type="Assembly" name="A.dll" fullname="A.dll" result="Failed">\n'
            '    <test-case name="TestA" fullname="NS.T.TestA" result="Passed" />\n'
            '  </test-suite>\n'
            '</test-run>\n',
        )
        self.assertEqual(
            mod.main(["verify-unity-test", "--xml", str(xml_suite_fail), "--log", str(log), "--platform", "EditMode", "--exit-code", "0", "--assembly", "A"]),
            1,
        )

        # 2) test-suite が Skipped（子に Skipped leaf なし）
        xml_suite_skip = self._write(
            "suite_skip.xml",
            '<test-run result="Passed" total="1" passed="1" failed="0" inconclusive="0" skipped="0">\n'
            '  <test-suite type="Assembly" name="A.dll" fullname="A.dll" result="Passed" total="1" passed="1" failed="0" inconclusive="0" skipped="0">\n'
            '    <test-suite type="TestFixture" name="IgnoredFixture" fullname="NS.IgnoredFixture" result="Skipped" />\n'
            '    <test-case name="TestA" fullname="NS.T.TestA" result="Passed" />\n'
            '  </test-suite>\n'
            '</test-run>\n',
        )
        self.assertEqual(
            mod.main(["verify-unity-test", "--xml", str(xml_suite_skip), "--log", str(log), "--platform", "EditMode", "--exit-code", "0", "--assembly", "A"]),
            1,
        )

        # 3) 必須属性欠落（skipped 欠落を 0 に黙殺しない）
        xml_missing_attr = self._write(
            "missing_attr.xml",
            '<test-run result="Passed" total="1" passed="1" failed="0" inconclusive="0">\n'
            '  <test-suite type="Assembly" name="A.dll" fullname="A.dll" result="Passed" total="1" passed="1" failed="0" inconclusive="0" skipped="0">\n'
            '    <test-case name="TestA" fullname="NS.T.TestA" result="Passed" />\n'
            '  </test-suite>\n'
            '</test-run>\n',
        )
        self.assertEqual(
            mod.main(["verify-unity-test", "--xml", str(xml_missing_attr), "--log", str(log), "--platform", "EditMode", "--exit-code", "0", "--assembly", "A"]),
            1,
        )

        # 4) 許可 skip の XML 理由が空 / 不一致なら失敗
        plan_allow = self._write(
            "plan_reason.json",
            json.dumps(
                make_plan(
                    "unity-editmode:A",
                    "EditMode",
                    ["A"],
                    [{"platform": "EditMode", "assembly": "A", "fullname": "NS.T.Pass1", "parameterCase": ""}],
                    [{"platform": "EditMode", "assembly": "A", "fullname": "NS.T.Skip1", "parameterCase": "", "reason": "InputSystem.settings が利用できません。"}],
                )
            ),
        )
        xml_no_reason = self._write(
            "no_reason.xml",
            make_xml([("A", "NS.T.Pass1", "Passed"), ("A", "NS.T.Skip1", "Skipped")]),
        )
        self.assertEqual(
            mod.main(["verify-unity-test", "--xml", str(xml_no_reason), "--log", str(log), "--platform", "EditMode", "--exit-code", "0", "--assembly", "A", "--plan", str(plan_allow), "--requirement", "unity-editmode:A"]),
            1,
        )
        xml_wrong_reason = self._write(
            "wrong_reason.xml",
            make_xml([("A", "NS.T.Pass1", "Passed"), ("A", "NS.T.Skip1", "Skipped", "別の理由でスキップ")]),
        )
        self.assertEqual(
            mod.main(["verify-unity-test", "--xml", str(xml_wrong_reason), "--log", str(log), "--platform", "EditMode", "--exit-code", "0", "--assembly", "A", "--plan", str(plan_allow), "--requirement", "unity-editmode:A"]),
            1,
        )
        xml_ok_reason = self._write(
            "ok_reason.xml",
            make_xml([("A", "NS.T.Pass1", "Passed"), ("A", "NS.T.Skip1", "Skipped", "InputSystem.settings が利用できません。")]),
        )
        self.assertEqual(
            mod.main(["verify-unity-test", "--xml", str(xml_ok_reason), "--log", str(log), "--platform", "EditMode", "--exit-code", "0", "--assembly", "A", "--plan", str(plan_allow), "--requirement", "unity-editmode:A"]),
            0,
        )

    # --- N52: filter の厳密一致（名前空間一語拒否）と plan 経路での filter 照合 ---
    def test_n52_filter_matching_and_plan_filter_mismatch(self) -> None:
        leaf = mod.LeafKey("EditMode", "A", "UnityKits.SaveData.Tests.MyFixture.TestA", "")
        self.assertFalse(mod.matches_simple_filter(leaf, "UnityKits"))
        self.assertFalse(mod.matches_simple_filter(leaf, "SaveData"))
        self.assertFalse(mod.matches_simple_filter(leaf, "Tests"))
        self.assertTrue(mod.matches_simple_filter(leaf, "MyFixture"))
        self.assertTrue(mod.matches_simple_filter(leaf, "TestA"))
        self.assertTrue(mod.matches_simple_filter(leaf, "MyFixture.TestA"))
        self.assertTrue(mod.matches_simple_filter(leaf, "UnityKits.SaveData.Tests.MyFixture"))
        self.assertTrue(mod.matches_simple_filter(leaf, "UnityKits.SaveData.Tests.MyFixture.TestA"))

        log = self._write("f.log", "ok\n")
        xml = self._write(
            "f.xml",
            make_xml([
                ("A", "UnityKits.SaveData.Tests.MyFixture.TestA", "Passed"),
                ("A", "UnityKits.SaveData.Tests.OtherFixture.TestB", "Passed"),
            ]),
        )
        # local で名前空間の一語は不合格
        self.assertEqual(
            mod.main(["verify-unity-test", "--xml", str(xml), "--log", str(log), "--platform", "EditMode", "--exit-code", "0", "--assembly", "A", "--filter", "UnityKits"]),
            1,
        )
        # local で filter 外の leaf (OtherFixture.TestB) が混入していれば不合格
        self.assertEqual(
            mod.main(["verify-unity-test", "--xml", str(xml), "--log", str(log), "--platform", "EditMode", "--exit-code", "0", "--assembly", "A", "--filter", "MyFixture"]),
            1,
        )
        # plan 経路で plan.filters=[] なのに --filter を付けて実行した場合は不一致で不合格
        plan = self._write(
            "plan_flt.json",
            json.dumps(
                make_plan(
                    "unity-editmode:A",
                    "EditMode",
                    ["A"],
                    [{"platform": "EditMode", "assembly": "A", "fullname": "UnityKits.SaveData.Tests.MyFixture.TestA", "parameterCase": ""}],
                    filters=[],
                )
            ),
        )
        xml_single = self._write("f_single.xml", make_xml([("A", "UnityKits.SaveData.Tests.MyFixture.TestA", "Passed")]))
        self.assertEqual(
            mod.main(["verify-unity-test", "--xml", str(xml_single), "--log", str(log), "--platform", "EditMode", "--exit-code", "0", "--assembly", "A", "--filter", "MyFixture", "--plan", str(plan), "--requirement", "unity-editmode:A"]),
            1,
        )

    # --- N53: Player 成功印の空 JSON と bool の整数扱いを拒否 ---
    def test_n53_player_build_empty_json_and_bool_counts_fail(self) -> None:
        log = self._write("p.log", "[PlayerBuildCheck] ok\n")
        empty_obj = self._write("empty_obj.json", "{}\n")
        bool_err = self._write("bool_err.json", json.dumps({"run": "r-1", "target": "StandaloneLinux64", "result": "Succeeded", "errors": False, "warnings": 0}))
        bool_warn = self._write("bool_warn.json", json.dumps({"run": "r-1", "target": "StandaloneLinux64", "result": "Succeeded", "errors": 0, "warnings": False}))

        for rep in (empty_obj, bool_err, bool_warn):
            rc = mod.main([
                "verify-player-build", "--report", str(rep), "--log", str(log),
                "--expected-run", "r-1", "--expected-target", "StandaloneLinux64", "--exit-code", "0",
            ])
            self.assertEqual(rc, 1, f"should fail for report={rep.name}")

    # --- N50 / N54 / N55: Godot の scope 表示・ビルド失敗・ERROR/WARNING/leak 検出 ---
    def test_n50_n54_n55_godot_verify_scope_build_failure_and_diagnostics(self) -> None:
        build_ok = self._write("build.log", "Build succeeded.\n    0 Warning(s)\n    0 Error(s)\n")
        run_ok = self._write("godot.log", "Godot Engine 4.x\n[PASS] Core.Smoke\n")
        results_ok = self._write(
            "results.json",
            json.dumps({"Total": 1, "Passed": 1, "Failed": 0, "ElapsedMs": 12.3, "Cases": [{"Name": "Core.Smoke", "Passed": True}]}),
        )

        # N50: local 実行の OK 行に scope=local と対象単位が含まれる
        rc, out, _ = self._run_capture([
            "verify-godot-test",
            "--build-log", str(build_ok), "--run-log", str(run_ok), "--results-json", str(results_ok),
            "--build-status", "0", "--godot-status", "0",
        ])
        self.assertEqual(rc, 0)
        self.assertIn("scope=local", out)
        self.assertIn("id=local", out)
        self.assertIn("project=sandbox-godot/SandboxGodot.csproj", out)

        # N50: plan 実行の OK 行に scope=plan と requirement id が含まれる
        plan = self._write("godot_plan.json", json.dumps(make_godot_plan(required_cases=["Core.Smoke"])))
        rc, out, _ = self._run_capture([
            "verify-godot-test",
            "--build-log", str(build_ok), "--run-log", str(run_ok), "--results-json", str(results_ok),
            "--build-status", "0", "--godot-status", "0",
            "--plan", str(plan), "--requirement", "godot-headless-test",
        ])
        self.assertEqual(rc, 0)
        self.assertIn("scope=plan", out)
        self.assertIn("id=godot-headless-test", out)

        # N54: build_status != 0 は失敗
        rc, _, _ = self._run_capture([
            "verify-godot-test",
            "--build-log", str(build_ok), "--run-log", str(run_ok), "--results-json", str(results_ok),
            "--build-status", "1", "--godot-status", "0",
        ])
        self.assertEqual(rc, 1)

        # N55: ERROR / USER ERROR / WARNING / USER WARNING / were leaked / resources still in use を検出
        bad_logs = [
            "ERROR: Failed loading resource\n",
            "USER ERROR: Invalid state\n",
            "WARNING: Deprecated API\n",
            "USER WARNING: Potential issue\n",
            "WARNING: ObjectDB instances were leaked at exit (run with --verbose for details).\n",
            "ERROR: 2 resources still in use at exit\n",
            "",
        ]
        for idx, content in enumerate(bad_logs):
            bad_run = self._write(f"bad_godot_{idx}.log", content)
            rc, _, _ = self._run_capture([
                "verify-godot-test",
                "--build-log", str(build_ok), "--run-log", str(bad_run), "--results-json", str(results_ok),
                "--build-status", "0", "--godot-status", "0",
            ])
            self.assertEqual(rc, 1, f"godot.log case {idx} should fail: {content!r}")

    # --- N56: 開始前票の作成と中断時の原本保全・attempt.json 確定 ---
    def test_n56_init_attempt_and_finalize_interrupted_preserves_evidence(self) -> None:
        ev_dir = self.root / "ev_interrupt"
        plan = self._write(
            "plan_int.json",
            json.dumps(make_plan("unity-editmode:A", "EditMode", ["A"], [{"platform": "EditMode", "assembly": "A", "fullname": "NS.T.A", "parameterCase": ""}])),
        )
        rc_init = mod.main([
            "init-attempt",
            "--kind", "unity-test",
            "--evidence-dir", str(ev_dir),
            "--plan", str(plan),
            "--requirement", "unity-editmode:A",
            "--platform", "EditMode",
            "--assembly", "A",
            "--argv-json", json.dumps(["--platform", "EditMode", "--serial", "SECRET-KEY-123"]),
        ])
        self.assertEqual(rc_init, 0)
        init_meta = json.loads((ev_dir / "attempt.json").read_text(encoding="utf-8"))
        self.assertEqual(init_meta["status"], "running")
        self.assertFalse(init_meta["passed"])
        self.assertEqual(init_meta["planSha256"], mod.sha256_file(plan))
        self.assertNotIn("SECRET-KEY-123", init_meta["argv"])

        tmp_log = self._write("tmp/unity.log", "partial unity output before SIGINT\n")
        rc_fin = mod.main([
            "finalize-interrupted",
            "--evidence-dir", str(ev_dir),
            "--kind", "unity-test",
            "--exit-code", "130",
            "--file", f"unity.log={tmp_log}",
            "--file", f"results.xml={self.root / 'tmp' / 'missing.xml'}",
        ])
        self.assertEqual(rc_fin, 0)
        fin_meta = json.loads((ev_dir / "attempt.json").read_text(encoding="utf-8"))
        self.assertEqual(fin_meta["status"], "interrupted")
        self.assertFalse(fin_meta["passed"])
        self.assertEqual(fin_meta["exit"], 130)
        self.assertTrue((ev_dir / "unity.log").is_file())
        self.assertEqual(len(fin_meta["evidence"]), 1)
        self.assertEqual(fin_meta["evidence"][0]["path"], "unity.log")
        self.assertEqual(fin_meta["evidence"][0]["sha256"], mod.sha256_file(ev_dir / "unity.log"))

    # --- R25: serial 引数を含む秘密値マスク整合 ---
    def test_r25_sanitize_argv_masks_serial_and_secrets(self) -> None:
        raw = [
            "--platform", "EditMode",
            "--serial", "SERIAL-111",
            "-serial", "SERIAL-222",
            "-s", "SERIAL-333",
            "serial=SERIAL-444",
            "--serial=SERIAL-555",
            "--token", "TOK-666",
            "--password=PW-777",
            "--started-at", "2026-12-16T00:00:00Z",
        ]
        sanitized = mod.sanitize_argv(raw)
        joined = " ".join(sanitized)
        for secret in ("SERIAL-111", "SERIAL-222", "SERIAL-333", "SERIAL-444", "SERIAL-555", "TOK-666", "PW-777"):
            self.assertNotIn(secret, joined)
        self.assertIn("--started-at", sanitized)
        self.assertIn("2026-12-16T00:00:00Z", sanitized)

    # --- B01 整合: plan の head / tree 不一致で失敗 ---
    def test_b01_git_head_tree_mismatch_fails(self) -> None:
        xml = self._write("ok.xml", make_xml([("A", "NS.T.Pass1", "Passed")]))
        log = self._write("ok.log", "ok\n")
        bad_plan = self._write(
            "bad_head_plan.json",
            json.dumps(
                make_plan(
                    "unity-editmode:A",
                    "EditMode",
                    ["A"],
                    [{"platform": "EditMode", "assembly": "A", "fullname": "NS.T.Pass1", "parameterCase": ""}],
                    head="f" * 40,
                    tree="e" * 40,
                )
            ),
        )
        rc = mod.main([
            "verify-unity-test", "--xml", str(xml), "--log", str(log),
            "--platform", "EditMode", "--exit-code", "0", "--assembly", "A",
            "--plan", str(bad_plan), "--requirement", "unity-editmode:A",
        ])
        self.assertEqual(rc, 1)


if __name__ == "__main__":
    unittest.main()
