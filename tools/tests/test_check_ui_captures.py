#!/usr/bin/env python3
"""tools/check-ui-captures.py および tools/run-ui-captures.sh --verify の検証テスト。"""

from __future__ import annotations

import hashlib
import importlib.util
import json
import os
import stat
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path
from typing import Any
from unittest import mock

from PIL import Image, ImageDraw

REPO_ROOT = Path(__file__).resolve().parent.parent.parent
CHECK_SCRIPT = REPO_ROOT / "tools" / "check-ui-captures.py"
RUN_SCRIPT = REPO_ROOT / "tools" / "run-ui-captures.sh"


def load_check_module() -> Any:
    """tools/check-ui-captures.py をモジュールとして読み込む。"""
    spec = importlib.util.spec_from_file_location("check_ui_captures_mod", CHECK_SCRIPT)
    assert spec is not None and spec.loader is not None
    module = importlib.util.module_from_spec(spec)
    sys.modules[spec.name] = module
    spec.loader.exec_module(module)
    return module


def create_ui_sample_image(
    path: Path,
    size: tuple[int, int] = (320, 180),
    include_controls: bool = True,
    accent_shift: int = 0,
) -> None:
    """UI 画面を模擬した複数要素の PNG 画像を生成する。"""
    path.parent.mkdir(parents=True, exist_ok=True)
    img = Image.new("RGBA", size, (33, 36, 41, 255))
    draw = ImageDraw.Draw(img)
    w, h = size
    draw.rectangle([0, 0, w - 1, max(20, h // 6)], fill=(45, 52, 64, 255))
    draw.rectangle([12, h // 6 + 10, w // 2 - 8, h - 12], fill=(60, 72, 92, 255))
    if include_controls:
        draw.rectangle(
            [w // 2 + 8, h // 6 + 10, w - 12, h // 2 - 4],
            fill=(88 + accent_shift, 166, 255, 255),
        )
        draw.rectangle(
            [w // 2 + 8, h // 2 + 6, w - 12, h - 12],
            fill=(110, 210, 140, 255),
        )
    img.save(path, format="PNG")


def run_check(*args: str) -> subprocess.CompletedProcess[str]:
    return subprocess.run(
        [sys.executable, str(CHECK_SCRIPT), *args],
        capture_output=True,
        text=True,
        check=False,
    )


class CheckUiCapturesTest(unittest.TestCase):
    def setUp(self) -> None:
        self._tmp = tempfile.TemporaryDirectory()
        self.tmp_dir = Path(self._tmp.name)

    def tearDown(self) -> None:
        self._tmp.cleanup()

    def test_valid_ui_image_passes_and_marks_vlm_pending_without_baseline(self) -> None:
        img_path = self.tmp_dir / "LogViewer" / "320x180.png"
        create_ui_sample_image(img_path, (320, 180))
        json_out = self.tmp_dir / "report.json"

        proc = run_check(
            "--capture-dir",
            str(self.tmp_dir),
            "--target",
            "LogViewer",
            "--resolution",
            "320x180",
            "--json-out",
            str(json_out),
        )

        self.assertEqual(proc.returncode, 0, msg=proc.stderr)
        report = json.loads(json_out.read_text(encoding="utf-8"))
        self.assertEqual(report["schema_version"], 1)
        self.assertEqual(report["stage"], "deterministic")
        self.assertEqual(report["overall_status"], "PASS")
        self.assertEqual(report["capture_dir"], str(self.tmp_dir.resolve()))
        self.assertIsNone(report["baseline_dir"])
        self.assertEqual(report["summary"], {"total": 1, "passed": 1, "failed": 0, "vlm_candidates": 1})

        entry = report["results"][0]
        self.assertEqual(entry["target"], "LogViewer")
        self.assertEqual(entry["resolution"], "320x180")
        self.assertEqual(entry["status"], "PASS")
        self.assertEqual(entry["deterministic"]["reasons"], [])
        self.assertEqual(entry["deterministic"]["metrics"]["baseline_status"], "not_configured")
        self.assertEqual(
            entry["vlm_handoff"],
            {
                "needs_vlm": True,
                "trigger": "no_baseline_configured",
            },
        )

    def test_intentional_broken_images_fail_deterministically(self) -> None:
        cases: list[tuple[str, str]] = []

        # 1. 真っ黒画像
        black_path = self.tmp_dir / "BlackCase" / "320x180.png"
        black_path.parent.mkdir(parents=True, exist_ok=True)
        Image.new("RGBA", (320, 180), (0, 0, 0, 255)).save(black_path)
        cases.append((str(black_path), "ALL_BLACK"))

        # 2. 真っ白画像
        white_path = self.tmp_dir / "WhiteCase" / "320x180.png"
        white_path.parent.mkdir(parents=True, exist_ok=True)
        Image.new("RGBA", (320, 180), (255, 255, 255, 255)).save(white_path)
        cases.append((str(white_path), "ALL_WHITE"))

        # 3. 単色グレー画像
        gray_path = self.tmp_dir / "GrayCase" / "320x180.png"
        gray_path.parent.mkdir(parents=True, exist_ok=True)
        Image.new("RGBA", (320, 180), (120, 120, 120, 255)).save(gray_path)
        cases.append((str(gray_path), "UNIFORM_IMAGE"))

        # 4. ほぼ単色画像（99.8% 背景＋端に数ピクセルのみ）
        almost_path = self.tmp_dir / "AlmostUniform" / "320x180.png"
        almost_path.parent.mkdir(parents=True, exist_ok=True)
        almost_img = Image.new("RGBA", (320, 180), (50, 60, 70, 255))
        draw = ImageDraw.Draw(almost_img)
        draw.rectangle([0, 0, 5, 5], fill=(255, 255, 255, 255))
        almost_img.save(almost_path)
        cases.append((str(almost_path), "DOMINANT_COLOR_EXCESS"))

        # 5. 完全透明画像（裏 RGB に色があっても alpha=0 を検出）
        transparent_path = self.tmp_dir / "TransparentCase" / "320x180.png"
        transparent_path.parent.mkdir(parents=True, exist_ok=True)
        trans_img = Image.new("RGBA", (320, 180), (10, 20, 30, 0))
        ImageDraw.Draw(trans_img).rectangle([0, 0, 160, 90], fill=(200, 220, 240, 0))
        trans_img.save(transparent_path)
        cases.append((str(transparent_path), "FULLY_TRANSPARENT"))

        # 6. 解像度不一致（ファイル名 640x360 だが実画像 320x180）
        mismatch_path = self.tmp_dir / "ResMismatch" / "640x360.png"
        create_ui_sample_image(mismatch_path, (320, 180))
        cases.append((str(mismatch_path), "RESOLUTION_MISMATCH"))

        # 7. 破損 PNG
        corrupt_path = self.tmp_dir / "CorruptCase" / "320x180.png"
        corrupt_path.parent.mkdir(parents=True, exist_ok=True)
        corrupt_path.write_bytes(b"not a valid png binary payload")
        cases.append((str(corrupt_path), "INVALID_IMAGE"))

        # 8. 空ファイル（0 バイト）
        empty_path = self.tmp_dir / "EmptyCase" / "320x180.png"
        empty_path.parent.mkdir(parents=True, exist_ok=True)
        empty_path.write_bytes(b"")
        cases.append((str(empty_path), "FILE_EMPTY"))

        for image_file, expected_code in cases:
            with self.subTest(expected_code=expected_code):
                proc = run_check("--format", "json", image_file)
                self.assertEqual(proc.returncode, 1, msg=f"expected FAIL for {expected_code}")
                report = json.loads(proc.stdout)
                self.assertEqual(report["overall_status"], "FAIL")
                entry = report["results"][0]
                codes = [r["code"] for r in entry["deterministic"]["reasons"]]
                self.assertIn(expected_code, codes)
                self.assertFalse(entry["vlm_handoff"]["needs_vlm"])
                self.assertEqual(entry["vlm_handoff"]["trigger"], "deterministic_failed")

    def test_missing_capture_file_fails_with_skipped_baseline_status(self) -> None:
        baseline_dir = self.tmp_dir / "baselines"
        create_ui_sample_image(baseline_dir / "DebugPanel" / "320x180.png", (320, 180))
        capture_dir = self.tmp_dir / "captures"
        capture_dir.mkdir()

        proc = run_check(
            "--capture-dir",
            str(capture_dir),
            "--baseline-dir",
            str(baseline_dir),
            "--target",
            "DebugPanel",
            "--resolution",
            "320x180",
            "--format",
            "json",
        )
        self.assertEqual(proc.returncode, 1)
        report = json.loads(proc.stdout)
        entry = report["results"][0]
        codes = [r["code"] for r in entry["deterministic"]["reasons"]]
        self.assertIn("FILE_MISSING", codes)
        self.assertEqual(entry["deterministic"]["metrics"]["baseline_status"], "skipped")
        self.assertIsNotNone(entry["baseline_path"])

    def test_baseline_diff_exceeded_missing_controls_fails(self) -> None:
        capture_dir = self.tmp_dir / "captures"
        baseline_dir = self.tmp_dir / "baselines"
        create_ui_sample_image(baseline_dir / "DebugPanel" / "320x180.png", (320, 180), include_controls=True)
        # Toggle/Slider 欠落を模擬した意図的な崩れ画像
        create_ui_sample_image(capture_dir / "DebugPanel" / "320x180.png", (320, 180), include_controls=False)

        proc = run_check(
            "--capture-dir",
            str(capture_dir),
            "--baseline-dir",
            str(baseline_dir),
            "--target",
            "DebugPanel",
            "--resolution",
            "320x180",
            "--format",
            "json",
        )
        self.assertEqual(proc.returncode, 1)
        report = json.loads(proc.stdout)
        entry = report["results"][0]
        codes = [r["code"] for r in entry["deterministic"]["reasons"]]
        self.assertIn("BASELINE_DIFF_EXCEEDED", codes)
        self.assertGreater(entry["deterministic"]["metrics"]["diff_ratio"], 0.05)
        self.assertEqual(entry["deterministic"]["metrics"]["baseline_status"], "diff_exceeded")

    def test_baseline_invalid_and_no_cross_target_fallback(self) -> None:
        capture_dir = self.tmp_dir / "captures"
        baseline_dir = self.tmp_dir / "baselines"
        # baseline ルート直下に同名ファイルがあっても別ターゲットへ誤比較しないこと
        create_ui_sample_image(baseline_dir / "320x180.png", (320, 180))
        create_ui_sample_image(capture_dir / "LogViewer" / "320x180.png", (320, 180))

        # 破損基準画像
        (baseline_dir / "DebugPanel").mkdir(parents=True, exist_ok=True)
        (baseline_dir / "DebugPanel" / "320x180.png").write_bytes(b"corrupt")
        create_ui_sample_image(capture_dir / "DebugPanel" / "320x180.png", (320, 180))

        proc = run_check(
            "--capture-dir",
            str(capture_dir),
            "--baseline-dir",
            str(baseline_dir),
            "--target",
            "LogViewer,DebugPanel",
            "--resolution",
            "320x180",
            "--format",
            "json",
        )
        self.assertEqual(proc.returncode, 1)
        report = json.loads(proc.stdout)
        by_target = {r["target"]: r for r in report["results"]}
        self.assertEqual(by_target["LogViewer"]["status"], "PASS")
        self.assertEqual(by_target["LogViewer"]["deterministic"]["metrics"]["baseline_status"], "missing")
        self.assertEqual(by_target["LogViewer"]["vlm_handoff"]["trigger"], "initial_capture")
        self.assertIsNone(by_target["LogViewer"]["baseline_path"])

        self.assertEqual(by_target["DebugPanel"]["status"], "FAIL")
        codes = [r["code"] for r in by_target["DebugPanel"]["deterministic"]["reasons"]]
        self.assertIn("BASELINE_INVALID", codes)

    def test_baseline_handoff_states_unchanged_small_diff_and_initial(self) -> None:
        capture_dir = self.tmp_dir / "captures"
        baseline_dir = self.tmp_dir / "baselines"

        # 1. 完全一致 -> VLM 不要（unchanged）
        create_ui_sample_image(baseline_dir / "LogViewer" / "320x180.png", (320, 180))
        create_ui_sample_image(capture_dir / "LogViewer" / "320x180.png", (320, 180))

        # 2. 微小差分（閾値 0.001 以上、上限 0.05 以下）-> PASS かつ VLM 候補（baseline_diff）
        create_ui_sample_image(baseline_dir / "UiShowcase" / "320x180.png", (320, 180))
        small_diff_img = Image.open(baseline_dir / "UiShowcase" / "320x180.png").copy()
        ImageDraw.Draw(small_diff_img).rectangle([10, 10, 29, 29], fill=(255, 80, 80, 255))
        (capture_dir / "UiShowcase").mkdir(parents=True, exist_ok=True)
        small_diff_img.save(capture_dir / "UiShowcase" / "320x180.png")

        # 3. 初回撮影（基準画像なし）-> PASS かつ VLM 候補（initial_capture）
        create_ui_sample_image(capture_dir / "DebugPanel" / "320x180.png", (320, 180))

        proc = run_check(
            "--capture-dir",
            str(capture_dir),
            "--baseline-dir",
            str(baseline_dir),
            "--target",
            "LogViewer,UiShowcase,DebugPanel",
            "--resolution",
            "320x180",
            "--format",
            "json",
        )
        self.assertEqual(proc.returncode, 0, msg=proc.stderr)
        report = json.loads(proc.stdout)
        self.assertEqual(report["baseline_dir"], str(baseline_dir.resolve()))
        self.assertEqual(report["summary"], {"total": 3, "passed": 3, "failed": 0, "vlm_candidates": 2})

        by_target = {r["target"]: r for r in report["results"]}
        self.assertFalse(by_target["LogViewer"]["vlm_handoff"]["needs_vlm"])
        self.assertEqual(by_target["LogViewer"]["vlm_handoff"]["trigger"], "unchanged")

        self.assertTrue(by_target["UiShowcase"]["vlm_handoff"]["needs_vlm"])
        self.assertEqual(by_target["UiShowcase"]["vlm_handoff"]["trigger"], "baseline_diff")

        self.assertTrue(by_target["DebugPanel"]["vlm_handoff"]["needs_vlm"])
        self.assertEqual(by_target["DebugPanel"]["vlm_handoff"]["trigger"], "initial_capture")

    def test_baseline_size_mismatch_fails(self) -> None:
        capture_dir = self.tmp_dir / "captures"
        baseline_dir = self.tmp_dir / "baselines"
        create_ui_sample_image(baseline_dir / "LogViewer" / "320x180.png", (640, 360))
        create_ui_sample_image(capture_dir / "LogViewer" / "320x180.png", (320, 180))

        proc = run_check(
            "--capture-dir",
            str(capture_dir),
            "--baseline-dir",
            str(baseline_dir),
            "--target",
            "LogViewer",
            "--resolution",
            "320x180",
            "--format",
            "json",
        )
        self.assertEqual(proc.returncode, 1)
        report = json.loads(proc.stdout)
        codes = [r["code"] for r in report["results"][0]["deterministic"]["reasons"]]
        self.assertIn("BASELINE_SIZE_MISMATCH", codes)

    def test_pixel_tolerance_ignores_small_noise(self) -> None:
        capture_dir = self.tmp_dir / "captures"
        baseline_dir = self.tmp_dir / "baselines"
        create_ui_sample_image(baseline_dir / "LogViewer" / "320x180.png", (320, 180), accent_shift=0)
        # チャンネル差 3 は既定 pixel_tolerance=4 以内のため差分 0 扱い
        create_ui_sample_image(capture_dir / "LogViewer" / "320x180.png", (320, 180), accent_shift=3)

        proc = run_check(
            "--capture-dir",
            str(capture_dir),
            "--baseline-dir",
            str(baseline_dir),
            "--target",
            "LogViewer",
            "--resolution",
            "320x180",
            "--format",
            "json",
        )
        self.assertEqual(proc.returncode, 0, msg=proc.stderr)
        report = json.loads(proc.stdout)
        self.assertEqual(report["results"][0]["deterministic"]["metrics"]["diff_ratio"], 0.0)
        self.assertFalse(report["results"][0]["vlm_handoff"]["needs_vlm"])

    def test_discovery_mode_and_text_output_separation(self) -> None:
        create_ui_sample_image(self.tmp_dir / "LogViewer" / "320x180.PNG", (320, 180))
        black_path = self.tmp_dir / "DebugPanel" / "320x180.png"
        black_path.parent.mkdir(parents=True, exist_ok=True)
        Image.new("RGBA", (320, 180), (0, 0, 0, 255)).save(black_path)

        proc = run_check("--capture-dir", str(self.tmp_dir), "--resolution", "320x180")
        self.assertEqual(proc.returncode, 1)
        self.assertIn("PASS: LogViewer (320x180)", proc.stdout)
        self.assertIn("FAIL: DebugPanel (320x180) [ALL_BLACK]", proc.stderr)
        self.assertIn("check-ui-captures: FAIL (1/2 件失敗, VLM 候補 1 件)", proc.stderr)

    def test_invalid_arguments_and_boundaries_return_exit_code_2(self) -> None:
        invalid_cases = [
            ("--black-max-luma", "250", "--white-min-luma", "10", str(self.tmp_dir)),
            ("--uniform-min-stddev", "nan", str(self.tmp_dir)),
            ("--max-diff-ratio", "inf", str(self.tmp_dir)),
            ("--vlm-diff-threshold", "0.2", "--max-diff-ratio", "0.05", str(self.tmp_dir)),
            ("--capture-dir", str(self.tmp_dir)),
            ("--capture-dir", str(self.tmp_dir), "--resolution", "invalid"),
            ("--capture-dir", str(self.tmp_dir), "--target", "../escape"),
        ]
        for args in invalid_cases:
            with self.subTest(args=args):
                proc = run_check(*args)
                self.assertEqual(proc.returncode, 2, msg=proc.stderr)


class RunUiCapturesVerifyIntegrationTest(unittest.TestCase):
    def setUp(self) -> None:
        self._tmp = tempfile.TemporaryDirectory()
        self.tmp_dir = Path(self._tmp.name)

    def tearDown(self) -> None:
        self._tmp.cleanup()

    def _create_mock_unity(self, mode: str) -> Path:
        mock_bin = self.tmp_dir / f"mock-unity-{mode}.py"
        version_file = REPO_ROOT / "sandbox" / "ProjectSettings" / "ProjectVersion.txt"
        project_version = next(
            line.split(":", 1)[1].strip()
            for line in version_file.read_text(encoding="utf-8").splitlines()
            if line.startswith("m_EditorVersion:")
        )
        script = f"""#!/usr/bin/env python3
import sys
from pathlib import Path
from PIL import Image, ImageDraw

args = sys.argv[1:]
if "-version" in args:
    print("{project_version}")
    raise SystemExit(0)
def get_arg(flag):
    idx = args.index(flag)
    return args[idx + 1]

out_dir = Path(get_arg("-uiCaptureDir"))
targets = get_arg("-uiCaptureTargets").split(",")
resolutions = get_arg("-uiCaptureResolutions").split(",")
report_path = Path(get_arg("-uiCaptureReport"))

lines = []
for target in targets:
    for res in resolutions:
        w, h = [int(x) for x in res.split("x")]
        png = out_dir / target / f"{{res}}.png"
        png.parent.mkdir(parents=True, exist_ok=True)
        if "{mode}" == "black":
            Image.new("RGBA", (w, h), (0, 0, 0, 255)).save(png)
        else:
            img = Image.new("RGBA", (w, h), (33, 36, 41, 255))
            draw = ImageDraw.Draw(img)
            draw.rectangle([0, 0, w - 1, max(20, h // 6)], fill=(45, 52, 64, 255))
            draw.rectangle([12, h // 6 + 10, w // 2, h - 12], fill=(88, 166, 255, 255))
            if "{mode}" != "missing_controls":
                draw.rectangle([w // 2 + 8, h // 6 + 10, w - 12, h - 12], fill=(110, 210, 140, 255))
            img.save(png)
        lines.append(f"OK\\t{{target}}\\t{{res}}\\tcapture\\tok")

report_path.write_text("\\n".join(lines) + "\\n", encoding="utf-8")
"""
        mock_bin.write_text(script, encoding="utf-8")
        mock_bin.chmod(mock_bin.stat().st_mode | stat.S_IXUSR)
        return mock_bin

    def _run_shell(
        self,
        mock_unity: Path,
        *extra_args: str,
        cwd: Path | None = None,
        extra_env: dict[str, str] | None = None,
    ) -> subprocess.CompletedProcess[str]:
        env = os.environ.copy()
        env["UNITY_BIN"] = str(mock_unity)
        env["DISPLAY"] = ":0"
        if extra_env:
            env.update(extra_env)
        return subprocess.run(
            ["bash", str(RUN_SCRIPT), *extra_args],
            capture_output=True,
            text=True,
            env=env,
            cwd=str(cwd) if cwd is not None else None,
            check=False,
        )

    def test_verify_report_alone_auto_enables_verify_with_relative_paths_from_other_cwd(self) -> None:
        mock_unity = self._create_mock_unity("valid")
        work_cwd = self.tmp_dir / "caller-cwd"
        work_cwd.mkdir()

        proc = self._run_shell(
            mock_unity,
            "-t",
            "LogViewer",
            "-r",
            "320x180",
            "-o",
            "rel-out",
            "--verify-report",
            "rel-report.json",
            cwd=work_cwd,
        )
        self.assertEqual(proc.returncode, 0, msg=proc.stdout + proc.stderr)
        report_json = work_cwd / "rel-report.json"
        self.assertTrue(report_json.exists())
        self.assertTrue((work_cwd / "rel-out" / "LogViewer" / "320x180.png").exists())
        data = json.loads(report_json.read_text(encoding="utf-8"))
        self.assertEqual(data["overall_status"], "PASS")
        self.assertTrue(data["results"][0]["vlm_handoff"]["needs_vlm"])

    def test_verify_fails_on_intentional_black_capture(self) -> None:
        mock_unity = self._create_mock_unity("black")
        out_dir = self.tmp_dir / "out-black"

        proc = self._run_shell(
            mock_unity,
            "-t",
            "DebugPanel",
            "-r",
            "320x180",
            "-o",
            str(out_dir),
            "--verify",
        )
        self.assertEqual(proc.returncode, 1, msg=proc.stdout + proc.stderr)
        self.assertIn("ALL_BLACK", proc.stderr)

    def test_verify_baseline_env_detects_missing_controls_diff_exceeded(self) -> None:
        # まず正常画像を基準として生成
        valid_unity = self._create_mock_unity("valid")
        baseline_dir = self.tmp_dir / "baselines"
        prep = self._run_shell(
            valid_unity,
            "-t",
            "DebugPanel",
            "-r",
            "320x180",
            "-o",
            str(baseline_dir),
        )
        self.assertEqual(prep.returncode, 0, msg=prep.stdout + prep.stderr)

        # コントロール欠落画像で --verify + UI_CAPTURE_BASELINE_DIR が FAIL すること
        broken_unity = self._create_mock_unity("missing_controls")
        out_dir = self.tmp_dir / "out-broken"
        proc = self._run_shell(
            broken_unity,
            "-t",
            "DebugPanel",
            "-r",
            "320x180",
            "-o",
            str(out_dir),
            "--verify",
            extra_env={"UI_CAPTURE_BASELINE_DIR": str(baseline_dir)},
        )
        self.assertEqual(proc.returncode, 1, msg=proc.stdout + proc.stderr)
        self.assertIn("BASELINE_DIFF_EXCEEDED", proc.stderr)

    def test_without_verify_keeps_legacy_behavior(self) -> None:
        mock_unity = self._create_mock_unity("black")
        out_dir = self.tmp_dir / "out-legacy"

        proc = self._run_shell(
            mock_unity,
            "-t",
            "LogViewer",
            "-r",
            "320x180",
            "-o",
            str(out_dir),
        )
        self.assertEqual(proc.returncode, 0, msg=proc.stdout + proc.stderr)

    def test_verify_invalid_baseline_and_glob_target_return_2(self) -> None:
        mock_unity = self._create_mock_unity("valid")
        proc = self._run_shell(
            mock_unity,
            "-t",
            "LogViewer",
            "-r",
            "320x180",
            "-o",
            str(self.tmp_dir / "out"),
            "--verify-baseline",
            str(self.tmp_dir / "nonexistent-baseline"),
        )
        self.assertEqual(proc.returncode, 2)

        proc_glob = self._run_shell(mock_unity, "-t", "*")
        self.assertEqual(proc_glob.returncode, 2)

    def test_preflight_conflict_rejects_before_launching_unity(self) -> None:
        baseline_dir = self.tmp_dir / "baseline"
        create_ui_sample_image(baseline_dir / "DebugPanel" / "320x180.png", (320, 180))
        marker_file = self.tmp_dir / "unity-was-launched.marker"

        # Unity が 1 度でも呼ばれたらマーカーを作るモック
        mock_bin = self.tmp_dir / "mock-unity-marker.py"
        mock_bin.write_text(
            f"""#!/usr/bin/env python3
from pathlib import Path
Path({str(marker_file)!r}).write_text("launched", encoding="utf-8")
raise SystemExit(0)
""",
            encoding="utf-8",
        )
        mock_bin.chmod(mock_bin.stat().st_mode | stat.S_IXUSR)

        proc = self._run_shell(
            mock_bin,
            "--target",
            "DebugPanel",
            "--resolution",
            "320x180",
            "--output-dir",
            str(baseline_dir),
            "--verify-baseline",
            str(baseline_dir),
        )
        self.assertNotEqual(proc.returncode, 0)
        self.assertFalse(
            marker_file.exists(),
            msg="衝突検知時は Unity 解決・起動より前に終了しなければならない",
        )

    def test_isolated_capture_atomic_publish_preserves_baseline_integrity(self) -> None:
        baseline_dir = self.tmp_dir / "baseline"
        baseline_png = baseline_dir / "DebugPanel" / "320x180.png"
        mock_unity = self._create_mock_unity("valid")
        seed = self._run_shell(
            mock_unity,
            "--target",
            "DebugPanel",
            "--resolution",
            "320x180",
            "--output-dir",
            str(baseline_dir),
        )
        self.assertEqual(seed.returncode, 0, msg=seed.stdout + seed.stderr)
        before_stat = os.stat(baseline_png)
        before_sha = hashlib.sha256(baseline_png.read_bytes()).hexdigest()

        out_dir = self.tmp_dir / "new"
        report_path = self.tmp_dir / "report.json"

        proc = self._run_shell(
            mock_unity,
            "--target",
            "DebugPanel",
            "--resolution",
            "320x180",
            "--output-dir",
            str(out_dir),
            "--verify-baseline",
            str(baseline_dir),
            "--verify-report",
            str(report_path),
        )
        self.assertEqual(proc.returncode, 0, msg=proc.stdout + proc.stderr)
        self.assertTrue((out_dir / "DebugPanel" / "320x180.png").is_file())
        self.assertTrue(report_path.is_file())

        after_stat = os.stat(baseline_png)
        after_sha = hashlib.sha256(baseline_png.read_bytes()).hexdigest()
        self.assertEqual((before_stat.st_dev, before_stat.st_ino), (after_stat.st_dev, after_stat.st_ino))
        self.assertEqual(before_sha, after_sha)

        data = json.loads(report_path.read_text(encoding="utf-8"))
        self.assertEqual(data["overall_status"], "PASS")
        self.assertEqual(data["results"][0]["target"], "DebugPanel")


class EntitySeparationAndPreflightTest(unittest.TestCase):
    def setUp(self) -> None:
        self._tmp = tempfile.TemporaryDirectory()
        self.tmp_dir = Path(self._tmp.name)

    def tearDown(self) -> None:
        self._tmp.cleanup()

    def test_preflight_rejects_same_directory(self) -> None:
        base = self.tmp_dir / "base"
        create_ui_sample_image(base / "DebugPanel" / "1280x720.png", (320, 180))

        proc = run_check(
            "--preflight-only",
            "--capture-dir",
            str(base),
            "--baseline-dir",
            str(base),
            "--target",
            "DebugPanel",
            "--resolution",
            "1280x720",
        )
        self.assertNotEqual(proc.returncode, 0)
        self.assertEqual(proc.returncode, 2)

    def test_standalone_compare_also_rejects_same_directory_before_reading(self) -> None:
        base = self.tmp_dir / "base"
        create_ui_sample_image(base / "DebugPanel" / "320x180.png", (320, 180))
        report_path = self.tmp_dir / "out-report.json"

        proc = run_check(
            "--capture-dir",
            str(base),
            "--baseline-dir",
            str(base),
            "--target",
            "DebugPanel",
            "--resolution",
            "320x180",
            "--json-out",
            str(report_path),
        )
        self.assertNotEqual(proc.returncode, 0)
        self.assertEqual(proc.returncode, 2)
        self.assertFalse(report_path.exists())

    def test_preflight_rejects_parent_child_containment(self) -> None:
        base = self.tmp_dir / "base"
        create_ui_sample_image(base / "DebugPanel" / "320x180.png", (320, 180))

        # capture が baseline 配下（未作成末尾でも拒否）
        proc_child = run_check(
            "--preflight-only",
            "--capture-dir",
            str(base / "nested" / "new"),
            "--baseline-dir",
            str(base),
            "--target",
            "DebugPanel",
            "--resolution",
            "320x180",
        )
        self.assertEqual(proc_child.returncode, 2, msg=proc_child.stderr)

        # baseline が capture 配下
        proc_parent = run_check(
            "--preflight-only",
            "--capture-dir",
            str(self.tmp_dir),
            "--baseline-dir",
            str(base),
            "--target",
            "DebugPanel",
            "--resolution",
            "320x180",
        )
        self.assertEqual(proc_parent.returncode, 2, msg=proc_parent.stderr)

    def test_preflight_rejects_symlink_alias_and_broken_symlink(self) -> None:
        base = self.tmp_dir / "base"
        create_ui_sample_image(base / "DebugPanel" / "320x180.png", (320, 180))

        # symlink による別名衝突（ディレクトリ）
        cap_link = self.tmp_dir / "cap-link"
        os.symlink(base, cap_link)
        proc_alias = run_check(
            "--preflight-only",
            "--capture-dir",
            str(cap_link),
            "--baseline-dir",
            str(base),
            "--target",
            "DebugPanel",
            "--resolution",
            "320x180",
        )
        self.assertEqual(proc_alias.returncode, 2, msg=proc_alias.stderr)

        # ターゲットディレクトリが symlink で基準内を指す衝突
        cap_target_link = self.tmp_dir / "cap-target-link"
        cap_target_link.mkdir()
        os.symlink(base / "DebugPanel", cap_target_link / "DebugPanel")
        proc_target_alias = run_check(
            "--preflight-only",
            "--capture-dir",
            str(cap_target_link),
            "--baseline-dir",
            str(base),
            "--target",
            "DebugPanel",
            "--resolution",
            "320x180",
        )
        self.assertEqual(proc_target_alias.returncode, 2, msg=proc_target_alias.stderr)

        # 切れた symlink（capture 側）
        broken_cap = self.tmp_dir / "broken-cap"
        os.symlink(self.tmp_dir / "does-not-exist", broken_cap)
        proc_broken = run_check(
            "--preflight-only",
            "--capture-dir",
            str(broken_cap),
            "--baseline-dir",
            str(base),
            "--target",
            "DebugPanel",
            "--resolution",
            "320x180",
        )
        self.assertEqual(proc_broken.returncode, 2, msg=proc_broken.stderr)

        # 切れた symlink（出力予定 PNG）
        cap_broken_png = self.tmp_dir / "cap-broken-png"
        (cap_broken_png / "DebugPanel").mkdir(parents=True)
        os.symlink(self.tmp_dir / "missing.png", cap_broken_png / "DebugPanel" / "320x180.png")
        proc_broken_png = run_check(
            "--preflight-only",
            "--capture-dir",
            str(cap_broken_png),
            "--baseline-dir",
            str(base),
            "--target",
            "DebugPanel",
            "--resolution",
            "320x180",
        )
        self.assertEqual(proc_broken_png.returncode, 2, msg=proc_broken_png.stderr)

    def test_preflight_rejects_cross_target_hardlink_collision(self) -> None:
        base = self.tmp_dir / "base"
        base_other = base / "LogViewer" / "320x180.png"
        create_ui_sample_image(base_other, (320, 180))

        cap = self.tmp_dir / "cap"
        (cap / "DebugPanel").mkdir(parents=True)
        os.link(base_other, cap / "DebugPanel" / "320x180.png")

        proc = run_check(
            "--preflight-only",
            "--capture-dir",
            str(cap),
            "--baseline-dir",
            str(base),
            "--target",
            "DebugPanel",
            "--resolution",
            "320x180",
        )
        self.assertEqual(proc.returncode, 2, msg=proc.stderr)

    def test_preflight_rejects_report_collision_with_baseline(self) -> None:
        base = self.tmp_dir / "base"
        base_png = base / "DebugPanel" / "320x180.png"
        create_ui_sample_image(base_png, (320, 180))
        cap = self.tmp_dir / "cap"

        # --report が基準ディレクトリ配下
        proc_inside = run_check(
            "--preflight-only",
            "--capture-dir",
            str(cap),
            "--baseline-dir",
            str(base),
            "--target",
            "DebugPanel",
            "--resolution",
            "320x180",
            "--report",
            str(base / "report.json"),
        )
        self.assertEqual(proc_inside.returncode, 2, msg=proc_inside.stderr)

        # --report が基準ファイルへの hardlink
        report_link = self.tmp_dir / "report-hardlink.json"
        os.link(base_png, report_link)
        proc_hardlink = run_check(
            "--preflight-only",
            "--capture-dir",
            str(cap),
            "--baseline-dir",
            str(base),
            "--target",
            "DebugPanel",
            "--resolution",
            "320x180",
            "--report",
            str(report_link),
        )
        self.assertEqual(proc_hardlink.returncode, 2, msg=proc_hardlink.stderr)

    def test_preflight_rejects_case_insensitive_collision(self) -> None:
        base = self.tmp_dir / "BaselineDir"
        create_ui_sample_image(base / "DebugPanel" / "320x180.png", (320, 180))
        cap_case = self.tmp_dir / "baselinedir"

        proc = run_check(
            "--preflight-only",
            "--capture-dir",
            str(cap_case),
            "--baseline-dir",
            str(base),
            "--target",
            "DebugPanel",
            "--resolution",
            "320x180",
        )
        self.assertEqual(proc.returncode, 2, msg=proc.stderr)

        proc_report_case = run_check(
            "--preflight-only",
            "--capture-dir",
            str(self.tmp_dir / "clean-cap"),
            "--baseline-dir",
            str(base),
            "--target",
            "DebugPanel",
            "--resolution",
            "320x180",
            "--report",
            str(self.tmp_dir / "baselinedir" / "report.json"),
        )
        self.assertEqual(proc_report_case.returncode, 2, msg=proc_report_case.stderr)

    def test_baseline_manifest_detects_tampering(self) -> None:
        base = self.tmp_dir / "base"
        base_png = base / "DebugPanel" / "320x180.png"
        create_ui_sample_image(base_png, (320, 180), accent_shift=0)

        cap = self.tmp_dir / "cap"
        create_ui_sample_image(cap / "DebugPanel" / "320x180.png", (320, 180), accent_shift=0)
        manifest = self.tmp_dir / "baseline-manifest.json"

        # 事前スナップショット保存
        pre = run_check(
            "--preflight-only",
            "--capture-dir",
            str(cap),
            "--baseline-dir",
            str(base),
            "--target",
            "DebugPanel",
            "--resolution",
            "320x180",
            "--write-baseline-manifest",
            str(manifest),
        )
        self.assertEqual(pre.returncode, 0, msg=pre.stderr)
        self.assertTrue(manifest.is_file())

        # 基準画像を改ざん
        create_ui_sample_image(base_png, (320, 180), accent_shift=20)

        # 改ざん後は比較器が非 0 で失敗すること
        post = run_check(
            "--capture-dir",
            str(cap),
            "--baseline-dir",
            str(base),
            "--baseline-manifest",
            str(manifest),
            "--target",
            "DebugPanel",
            "--resolution",
            "320x180",
        )
        self.assertEqual(post.returncode, 1, msg=post.stdout + post.stderr)

    def test_preflight_passes_for_clean_separated_paths_and_normalizes_duplicates(self) -> None:
        base = self.tmp_dir / "baseline"
        create_ui_sample_image(base / "DebugPanel" / "1280x720.png", (320, 180))
        cap = self.tmp_dir / "new"
        report = self.tmp_dir / "report.json"

        proc = run_check(
            "--preflight-only",
            "--capture-dir",
            str(cap),
            "--baseline-dir",
            str(base),
            "--target",
            "DebugPanel,DebugPanel,debugpanel",
            "--resolution",
            "1280x720,1280X720",
            "--report",
            str(report),
            "--format",
            "json",
        )
        self.assertEqual(proc.returncode, 0, msg=proc.stderr)
        payload = json.loads(proc.stdout)
        self.assertEqual(payload["stage"], "preflight")
        self.assertEqual(payload["overall_status"], "PASS")
        self.assertEqual(payload["targets"], ["DebugPanel"])
        self.assertEqual(payload["resolutions"], ["1280x720"])

    def test_preflight_rejects_empty_target_and_invalid_resolution(self) -> None:
        base = self.tmp_dir / "baseline"
        base.mkdir()
        cap = self.tmp_dir / "new"

        for bad_args in (
            ("--target", "", "--resolution", "1280x720"),
            ("--target", " , ", "--resolution", "1280x720"),
            ("--target", "DebugPanel", "--resolution", ""),
            ("--target", "DebugPanel", "--resolution", "0x720"),
            ("--target", "DebugPanel", "--resolution", "1280x-1"),
        ):
            with self.subTest(bad_args=bad_args):
                proc = run_check(
                    "--preflight-only",
                    "--capture-dir",
                    str(cap),
                    "--baseline-dir",
                    str(base),
                    *bad_args,
                )
                self.assertEqual(proc.returncode, 2, msg=proc.stderr)


class ReviewFixesB03Test(unittest.TestCase):
    """修正束 B03（R18, R24, N40, N41, N42, N43, needs_vlm 契約）の正常系・陰性テスト。"""

    def setUp(self) -> None:
        self._tmp = tempfile.TemporaryDirectory()
        self.tmp_dir = Path(self._tmp.name)

    def tearDown(self) -> None:
        self._tmp.cleanup()

    def test_r18_help_documents_per_file_atomic_replace_contract(self) -> None:
        py_help = run_check("--help")
        self.assertEqual(py_help.returncode, 0, msg=py_help.stderr)
        self.assertIn("ファイル単位の原子的置換", py_help.stdout)
        self.assertIn("一括世代交代ではない", py_help.stdout)

        sh_help = subprocess.run(
            ["bash", str(RUN_SCRIPT), "--help"],
            capture_output=True,
            text=True,
            check=False,
        )
        self.assertEqual(sh_help.returncode, 0, msg=sh_help.stderr)
        self.assertIn("ファイル単位の原子的置換", sh_help.stdout)
        self.assertIn("一括世代交代ではない", sh_help.stdout)

    def test_r24_rejects_uncreated_output_under_bind_mount_ancestor_dev_ino(self) -> None:
        mod = load_check_module()
        base = self.tmp_dir / "base"
        create_ui_sample_image(base / "DebugPanel" / "320x180.png", (320, 180))
        fake_bind = self.tmp_dir / "fake-bind"
        fake_bind.mkdir()
        fake_parent_bind = self.tmp_dir / "fake-parent-bind"
        fake_parent_bind.mkdir()

        real_stat = os.stat
        base_stat = real_stat(base)
        parent_stat = real_stat(self.tmp_dir)
        fake_bind_str = str(fake_bind.resolve())
        fake_parent_bind_str = str(fake_parent_bind.resolve())

        def simulated_bind_stat(path: Any, *args: Any, **kwargs: Any) -> os.stat_result:
            if not args and not kwargs and isinstance(path, (str, os.PathLike)):
                p_str = os.fspath(path)
                if p_str == fake_bind_str:
                    return base_stat
                if p_str == fake_parent_bind_str:
                    return parent_stat
            return real_stat(path, *args, **kwargs)

        with mock.patch("os.stat", side_effect=simulated_bind_stat):
            # 未作成出力先の既存祖先が bind mount で基準実体と一致するケースを拒否
            err, code = mod.validate_entity_separation(
                capture_dir=str(fake_bind / "uncreated" / "nested"),
                positional_paths=[],
                targets_filter=["DebugPanel"],
                parsed_resolutions=[("320x180", (320, 180))],
                baseline_dir=str(base),
                json_out=None,
            )
            self.assertEqual(code, mod.EXIT_ARG_ERROR)
            self.assertIsNotNone(err)

            # 未作成レポート親の既存祖先が bind mount で基準実体と一致するケースも拒否
            err_rep, code_rep = mod.validate_entity_separation(
                capture_dir=str(self.tmp_dir / "clean-cap"),
                positional_paths=[],
                targets_filter=["DebugPanel"],
                parsed_resolutions=[("320x180", (320, 180))],
                baseline_dir=str(base),
                json_out=str(fake_bind / "uncreated" / "report.json"),
            )
            self.assertEqual(code_rep, mod.EXIT_ARG_ERROR)
            self.assertIsNotNone(err_rep)

            # 出力先ディレクトリが bind mount で基準の祖先実体と一致するケースも拒否
            err_anc, code_anc = mod.validate_entity_separation(
                capture_dir=str(fake_parent_bind),
                positional_paths=[],
                targets_filter=["DebugPanel"],
                parsed_resolutions=[("320x180", (320, 180))],
                baseline_dir=str(base),
                json_out=None,
            )
            self.assertEqual(code_anc, mod.EXIT_ARG_ERROR)
            self.assertIsNotNone(err_anc)

            # 正常系: 基準と無関係な未作成出力先は通過
            err_ok, code_ok = mod.validate_entity_separation(
                capture_dir=str(self.tmp_dir / "clean-uncreated" / "nested"),
                positional_paths=[],
                targets_filter=["DebugPanel"],
                parsed_resolutions=[("320x180", (320, 180))],
                baseline_dir=str(base),
                json_out=str(self.tmp_dir / "clean-report" / "report.json"),
            )
            self.assertIsNone(err_ok)
            self.assertEqual(code_ok, mod.EXIT_OK)

    def test_n40_walk_onerror_fails_instead_of_silently_skipping(self) -> None:
        mod = load_check_module()
        base = self.tmp_dir / "base"
        create_ui_sample_image(base / "DebugPanel" / "320x180.png", (320, 180))

        def failing_walk(top: Any, *args: Any, **kwargs: Any) -> Any:
            onerror = kwargs.get("onerror")
            self.assertIsNotNone(onerror, msg="os.walk には onerror を必ず指定すること")
            if onerror is not None:
                onerror(PermissionError(13, "Permission denied", str(top)))
            return iter(())

        with mock.patch("os.walk", side_effect=failing_walk):
            with self.assertRaises(PermissionError):
                mod.collect_baseline_inventory(base)
            with self.assertRaises(PermissionError):
                mod.capture_baseline_snapshot(base)
            with self.assertRaises(PermissionError):
                mod._collect_existing_png_infos(base, "--capture-dir")
            with self.assertRaises(PermissionError):
                mod._iter_png_files(base)

        # 非 root 環境では実ディレクトリ chmod 000 でも CLI が失敗することを確認
        if hasattr(os, "geteuid") and os.geteuid() != 0:
            locked = base / "LockedSubdir"
            locked.mkdir()
            locked.chmod(0o000)
            try:
                proc = run_check(
                    "--preflight-only",
                    "--capture-dir",
                    str(self.tmp_dir / "cap"),
                    "--baseline-dir",
                    str(base),
                    "--target",
                    "DebugPanel",
                    "--resolution",
                    "320x180",
                )
                self.assertNotEqual(proc.returncode, 0, msg="読取不能ディレクトリを黙殺してはならない")
            finally:
                locked.chmod(0o700)

    def test_n40_baseline_symlink_directory_is_recorded_in_ledger_and_detects_tampering(self) -> None:
        external = self.tmp_dir / "external-target"
        ext_png = external / "320x180.png"
        create_ui_sample_image(ext_png, (320, 180), accent_shift=0)

        base = self.tmp_dir / "base"
        base.mkdir()
        os.symlink(external, base / "DebugPanel")

        cap = self.tmp_dir / "cap"
        create_ui_sample_image(cap / "DebugPanel" / "320x180.png", (320, 180), accent_shift=0)
        manifest = self.tmp_dir / "baseline-manifest.json"

        pre = run_check(
            "--preflight-only",
            "--capture-dir",
            str(cap),
            "--baseline-dir",
            str(base),
            "--target",
            "DebugPanel",
            "--resolution",
            "320x180",
            "--write-baseline-manifest",
            str(manifest),
        )
        self.assertEqual(pre.returncode, 0, msg=pre.stderr)
        data = json.loads(manifest.read_text(encoding="utf-8"))
        rels = {entry["rel_path"]: entry for entry in data["entries"]}
        self.assertIn("DebugPanel", rels)
        self.assertTrue(rels["DebugPanel"]["is_symlink"])
        self.assertIn("DebugPanel/320x180.png", rels)
        self.assertEqual(rels["DebugPanel/320x180.png"]["kind"], "file")

        # symlink 先の基準 PNG を改ざんすると比較前検証で検出されること
        create_ui_sample_image(ext_png, (320, 180), accent_shift=25)
        post = run_check(
            "--capture-dir",
            str(cap),
            "--baseline-dir",
            str(base),
            "--baseline-manifest",
            str(manifest),
            "--target",
            "DebugPanel",
            "--resolution",
            "320x180",
        )
        self.assertEqual(post.returncode, 1, msg=post.stdout + post.stderr)

    def test_n40_baseline_symlink_cycle_is_rejected(self) -> None:
        base = self.tmp_dir / "base"
        base.mkdir()
        os.symlink(base, base / "loop")

        proc = run_check(
            "--preflight-only",
            "--capture-dir",
            str(self.tmp_dir / "cap"),
            "--baseline-dir",
            str(base),
            "--target",
            "DebugPanel",
            "--resolution",
            "320x180",
        )
        self.assertEqual(proc.returncode, 2, msg=proc.stderr)

    def test_n41_rejects_output_collisions_without_baseline(self) -> None:
        cap = self.tmp_dir / "cap"
        png_path = cap / "DebugPanel" / "320x180.png"
        create_ui_sample_image(png_path, (320, 180))

        # 基準なしでも --json-out と出力 PNG の同一パス衝突を拒否
        proc_same = run_check(
            "--preflight-only",
            "--capture-dir",
            str(cap),
            "--target",
            "DebugPanel",
            "--resolution",
            "320x180",
            "--json-out",
            str(png_path),
        )
        self.assertEqual(proc_same.returncode, 2, msg=proc_same.stderr)

        # 基準なしでも --json-out と出力 PNG の hardlink 衝突を拒否
        hardlink_report = self.tmp_dir / "report-hardlink.json"
        os.link(png_path, hardlink_report)
        proc_hl = run_check(
            "--preflight-only",
            "--capture-dir",
            str(cap),
            "--target",
            "DebugPanel",
            "--resolution",
            "320x180",
            "--json-out",
            str(hardlink_report),
        )
        self.assertEqual(proc_hl.returncode, 2, msg=proc_hl.stderr)

        # 基準なしでもターゲット同士が symlink で同一ディレクトリを指す衝突を拒否
        os.symlink(cap / "DebugPanel", cap / "LogViewer")
        proc_targets = run_check(
            "--preflight-only",
            "--capture-dir",
            str(cap),
            "--target",
            "DebugPanel,LogViewer",
            "--resolution",
            "320x180",
        )
        self.assertEqual(proc_targets.returncode, 2, msg=proc_targets.stderr)

    def test_n41_rejects_report_and_manifest_collision_with_baseline(self) -> None:
        base = self.tmp_dir / "base"
        create_ui_sample_image(base / "DebugPanel" / "320x180.png", (320, 180))
        cap = self.tmp_dir / "cap"
        shared = self.tmp_dir / "shared.json"

        proc_same = run_check(
            "--preflight-only",
            "--capture-dir",
            str(cap),
            "--baseline-dir",
            str(base),
            "--target",
            "DebugPanel",
            "--resolution",
            "320x180",
            "--json-out",
            str(shared),
            "--write-baseline-manifest",
            str(self.tmp_dir / "SHARED.JSON"),
        )
        self.assertEqual(proc_same.returncode, 2, msg=proc_same.stderr)

        # 正常系: すべて分離されていれば通過
        proc_ok = run_check(
            "--preflight-only",
            "--capture-dir",
            str(cap),
            "--baseline-dir",
            str(base),
            "--target",
            "DebugPanel",
            "--resolution",
            "320x180",
            "--json-out",
            str(self.tmp_dir / "report.json"),
            "--write-baseline-manifest",
            str(self.tmp_dir / "manifest.json"),
        )
        self.assertEqual(proc_ok.returncode, 0, msg=proc_ok.stderr)

    def test_n42_publish_aborts_when_target_parent_inode_is_swapped(self) -> None:
        base = self.tmp_dir / "base"
        create_ui_sample_image(base / "DebugPanel" / "320x180.png", (320, 180))
        cap = self.tmp_dir / "cap"
        (cap / "DebugPanel").mkdir(parents=True)
        stage = self.tmp_dir / "stage"
        create_ui_sample_image(stage / "DebugPanel" / "320x180.png", (320, 180))
        manifest = self.tmp_dir / "manifest.json"

        pre = run_check(
            "--preflight-only",
            "--capture-dir",
            str(cap),
            "--baseline-dir",
            str(base),
            "--target",
            "DebugPanel",
            "--resolution",
            "320x180",
            "--write-baseline-manifest",
            str(manifest),
        )
        self.assertEqual(pre.returncode, 0, msg=pre.stderr)

        # 事前検査後に出力先ターゲットディレクトリを別ディレクトリへの symlink へ差し替える
        decoy = self.tmp_dir / "decoy-target"
        decoy.mkdir()
        (cap / "DebugPanel").rmdir()
        os.symlink(decoy, cap / "DebugPanel")

        pub = run_check(
            "--publish-from",
            str(stage),
            "--capture-dir",
            str(cap),
            "--baseline-dir",
            str(base),
            "--baseline-manifest",
            str(manifest),
            "--target",
            "DebugPanel",
            "--resolution",
            "320x180",
        )
        self.assertEqual(pub.returncode, 1, msg=pub.stdout + pub.stderr)
        self.assertFalse((decoy / "320x180.png").exists())

    def test_n42_write_json_atomic_and_report_parent_anchor_abort_on_swap(self) -> None:
        mod = load_check_module()
        report_dir = self.tmp_dir / "reports"
        report_dir.mkdir()
        anchor = mod.capture_dir_anchor(report_dir, label="JSON レポート親ディレクトリ")

        # 親ディレクトリを別実体（symlink）へ差し替える
        decoy = self.tmp_dir / "decoy-reports"
        decoy.mkdir()
        report_dir.rmdir()
        os.symlink(decoy, report_dir)

        with self.assertRaises(ValueError):
            mod.write_json_atomic(
                report_dir / "report.json",
                {"overall_status": "PASS"},
                parent_anchor=anchor,
                label="JSON レポート親ディレクトリ",
            )
        self.assertFalse((decoy / "report.json").exists())

        # --preflight-only で記録された report_parent アンカーも差し替えを拒否すること
        base = self.tmp_dir / "base"
        create_ui_sample_image(base / "DebugPanel" / "320x180.png", (320, 180))
        cap = self.tmp_dir / "cap"
        create_ui_sample_image(cap / "DebugPanel" / "320x180.png", (320, 180))
        report_dir2 = self.tmp_dir / "reports2"
        report_dir2.mkdir()
        manifest = self.tmp_dir / "manifest2.json"

        pre = run_check(
            "--preflight-only",
            "--capture-dir",
            str(cap),
            "--baseline-dir",
            str(base),
            "--target",
            "DebugPanel",
            "--resolution",
            "320x180",
            "--json-out",
            str(report_dir2 / "report.json"),
            "--write-baseline-manifest",
            str(manifest),
        )
        self.assertEqual(pre.returncode, 0, msg=pre.stderr)
        manifest_data = json.loads(manifest.read_text(encoding="utf-8"))
        self.assertIn("report_parent", manifest_data["capture_anchor"])

        decoy2 = self.tmp_dir / "decoy-reports2"
        decoy2.mkdir()
        report_dir2.rmdir()
        os.symlink(decoy2, report_dir2)

        post = run_check(
            "--capture-dir",
            str(cap),
            "--baseline-dir",
            str(base),
            "--baseline-manifest",
            str(manifest),
            "--target",
            "DebugPanel",
            "--resolution",
            "320x180",
            "--json-out",
            str(report_dir2 / "report.json"),
        )
        self.assertEqual(post.returncode, 1, msg=post.stdout + post.stderr)
        self.assertFalse((decoy2 / "report.json").exists())

    def test_n43_final_baseline_tamper_prevents_writing_pass_report_and_manifest(self) -> None:
        mod = load_check_module()
        base = self.tmp_dir / "base"
        base_png = base / "DebugPanel" / "320x180.png"
        create_ui_sample_image(base_png, (320, 180), accent_shift=0)

        cap = self.tmp_dir / "cap"
        create_ui_sample_image(cap / "DebugPanel" / "320x180.png", (320, 180), accent_shift=0)
        report_path = self.tmp_dir / "pass-report.json"
        manifest_path = self.tmp_dir / "post-manifest.json"

        orig_eval = mod.evaluate_capture

        def tamper_during_eval(*args: Any, **kwargs: Any) -> dict[str, Any]:
            result = orig_eval(*args, **kwargs)
            # 比較評価直後（最終照合前）に基準画像を改ざんする
            create_ui_sample_image(base_png, (320, 180), accent_shift=30)
            return result

        with mock.patch.object(mod, "evaluate_capture", side_effect=tamper_during_eval):
            rc = mod.main(
                [
                    "--capture-dir",
                    str(cap),
                    "--baseline-dir",
                    str(base),
                    "--target",
                    "DebugPanel",
                    "--resolution",
                    "320x180",
                    "--json-out",
                    str(report_path),
                    "--write-baseline-manifest",
                    str(manifest_path),
                ]
            )

        self.assertEqual(rc, mod.EXIT_FAIL)
        self.assertFalse(
            report_path.exists(),
            msg="最終基準不変性照合に失敗した場合、保存済み PASS レポートを残してはならない",
        )
        self.assertFalse(
            manifest_path.exists(),
            msg="最終基準不変性照合に失敗した場合、マニフェストを書き出してはならない",
        )

    def test_needs_vlm_initial_capture_contract_in_output_and_help(self) -> None:
        base = self.tmp_dir / "empty-baseline"
        base.mkdir()
        cap = self.tmp_dir / "cap"
        create_ui_sample_image(cap / "DebugPanel" / "320x180.png", (320, 180))

        proc = run_check(
            "--capture-dir",
            str(cap),
            "--baseline-dir",
            str(base),
            "--target",
            "DebugPanel",
            "--resolution",
            "320x180",
        )
        self.assertEqual(proc.returncode, 0, msg=proc.stderr)
        self.assertIn("vlm=PENDING(initial_capture)", proc.stdout)
        self.assertIn("vlm_handoff.needs_vlm", proc.stdout)

        py_help = run_check("--help")
        self.assertEqual(py_help.returncode, 0)
        self.assertIn("needs_vlm", py_help.stdout)


if __name__ == "__main__":
    unittest.main()
