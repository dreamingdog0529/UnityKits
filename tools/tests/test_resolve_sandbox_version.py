#!/usr/bin/env python3
"""tools/resolve-sandbox-version.py の単体・統合テスト。"""

from __future__ import annotations

import importlib.util
import json
import os
import shlex
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parent.parent.parent
SCRIPT_PATH = REPO_ROOT / "tools" / "resolve-sandbox-version.py"


def _load_module():
    spec = importlib.util.spec_from_file_location("resolve_sandbox_version", SCRIPT_PATH)
    assert spec is not None and spec.loader is not None
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


MOD = _load_module()


def _isolated_git_env() -> dict[str, str]:
    env = os.environ.copy()
    env["GIT_CONFIG_GLOBAL"] = "/dev/null"
    env["GIT_CONFIG_NOSYSTEM"] = "1"
    return env


def _run_git(repo_dir: Path, *args: str) -> str:
    proc = subprocess.run(
        ["git", "-C", str(repo_dir), *args],
        capture_output=True,
        text=True,
        env=_isolated_git_env(),
        check=False,
    )
    if proc.returncode != 0:
        raise AssertionError(
            f"git {' '.join(args)} failed ({proc.returncode}): {proc.stderr or proc.stdout}"
        )
    return proc.stdout.strip()


def _run_cli(*args: str) -> subprocess.CompletedProcess[str]:
    return subprocess.run(
        [sys.executable, str(SCRIPT_PATH), *args],
        capture_output=True,
        text=True,
        env=_isolated_git_env(),
        check=False,
    )


class ParseAndValidationUnitTest(unittest.TestCase):
    def test_parse_base_version_extracts_exact_bundle_version(self) -> None:
        sample = (
            "PlayerSettings:\n"
            "  visionOSBundleVersion: 1.0\n"
            "  tvOSBundleVersion: 1.0\n"
            "  bundleVersion: 0.1.0 # base\n"
            "  AndroidBundleVersionCode: 1\n"
        )
        self.assertEqual(MOD.parse_base_version(sample), "0.1.0")

    def test_parse_base_version_rejects_invalid_or_missing_values(self) -> None:
        invalid_samples = [
            "PlayerSettings:\n  visionOSBundleVersion: 1.0\n",
            "  bundleVersion: 0.1\n",
            "  bundleVersion: 0.1.0.1\n",
            "  bundleVersion: 0.1.0-beta\n",
            "  bundleVersion: v0.1.0\n",
            "  bundleVersion: '0.1.0'\n",
            "  bundleVersion:   \n",
        ]
        for sample in invalid_samples:
            with self.subTest(sample=sample):
                with self.assertRaises(ValueError):
                    MOD.parse_base_version(sample)

    def test_build_version_info_clean_dirty_and_deterministic(self) -> None:
        clean_a = MOD.build_version_info("0.1.0", 42, "abcdef0", False)
        clean_b = MOD.build_version_info("0.1.0", 42, "abcdef0", False)
        self.assertEqual(clean_a, clean_b)
        self.assertEqual(
            clean_a,
            {
                "baseVersion": "0.1.0",
                "commitCount": 42,
                "shortSha": "abcdef0",
                "isDirty": False,
                "versionCode": 42,
                "versionName": "0.1.0+42.abcdef0",
            },
        )

        dirty = MOD.build_version_info("0.1.0", 42, "abcdef0", True)
        self.assertEqual(dirty["versionCode"], 42)
        self.assertEqual(dirty["versionName"], "0.1.0+42.abcdef0.dirty")
        self.assertTrue(dirty["isDirty"])

    def test_boundary_validation(self) -> None:
        low = MOD.build_version_info("0.0.0", 1, "0123456", False)
        self.assertEqual(low["versionCode"], 1)

        high = MOD.build_version_info("99.99.99", 2_100_000_000, "0123456789abcdef", False)
        self.assertEqual(high["versionCode"], 2_100_000_000)

        for invalid_count in (0, -1, 2_100_000_001, True):
            with self.subTest(invalid_count=invalid_count):
                with self.assertRaises(ValueError):
                    MOD.validate_commit_count(invalid_count)

        for invalid_sha in ("", "abcdef", "ABCDEF0", "abcdefg", "1234567 "):
            with self.subTest(invalid_sha=invalid_sha):
                with self.assertRaises(ValueError):
                    MOD.validate_short_sha(invalid_sha)

    def test_format_shell_output_quotes_values(self) -> None:
        info = MOD.build_version_info("1.2.3", 7, "1a2b3c4", True)
        shell_text = MOD.format_shell_output(info)
        lines = shell_text.splitlines()
        self.assertEqual(len(lines), 2)
        self.assertEqual(
            lines[0],
            f"UNITYKITS_ANDROID_VERSION_NAME={shlex.quote('1.2.3+7.1a2b3c4.dirty')}",
        )
        self.assertEqual(
            lines[1],
            f"UNITYKITS_ANDROID_VERSION_CODE={shlex.quote('7')}",
        )


class IsolatedGitAndWorktreeTest(unittest.TestCase):
    def setUp(self) -> None:
        self._tmp = tempfile.TemporaryDirectory()
        self.tmp_dir = Path(self._tmp.name)
        self.repo_dir = self.tmp_dir / "repo"
        self.repo_dir.mkdir()
        self._init_repo(self.repo_dir)

    def tearDown(self) -> None:
        self._tmp.cleanup()

    def _init_repo(self, repo_dir: Path) -> None:
        _run_git(repo_dir, "init")
        _run_git(repo_dir, "config", "core.hooksPath", "/dev/null")
        _run_git(repo_dir, "config", "user.name", "Test User")
        _run_git(repo_dir, "config", "user.email", "test@example.com")
        _run_git(repo_dir, "config", "commit.gpgsign", "false")

        settings = repo_dir / "sandbox" / "ProjectSettings" / "ProjectSettings.asset"
        settings.parent.mkdir(parents=True, exist_ok=True)
        settings.write_text(
            "PlayerSettings:\n"
            "  visionOSBundleVersion: 1.0\n"
            "  bundleVersion: 0.1.0\n"
            "  AndroidBundleVersionCode: 1\n",
            encoding="utf-8",
        )
        _run_git(repo_dir, "add", ".")
        _run_git(repo_dir, "commit", "-m", "initial")

    def test_clean_dirty_and_same_commit_rebuild_in_isolated_repo(self) -> None:
        expected_sha = _run_git(self.repo_dir, "rev-parse", "--short=7", "HEAD")
        settings_path = self.repo_dir / "sandbox" / "ProjectSettings" / "ProjectSettings.asset"
        before_bytes = settings_path.read_bytes()

        first = _run_cli("--repo", str(self.repo_dir), "--format", "json")
        self.assertEqual(first.returncode, 0, msg=first.stderr)
        first_data = json.loads(first.stdout)
        self.assertEqual(
            first_data,
            {
                "baseVersion": "0.1.0",
                "commitCount": 1,
                "shortSha": expected_sha,
                "isDirty": False,
                "versionCode": 1,
                "versionName": f"0.1.0+1.{expected_sha}",
            },
        )

        second = _run_cli("--repo", str(self.repo_dir), "--format", "json")
        self.assertEqual(second.returncode, 0, msg=second.stderr)
        self.assertEqual(json.loads(second.stdout), first_data)

        shell_proc = _run_cli("--repo", str(self.repo_dir), "--format", "shell")
        self.assertEqual(shell_proc.returncode, 0, msg=shell_proc.stderr)
        self.assertIn(
            f"UNITYKITS_ANDROID_VERSION_NAME={shlex.quote(first_data['versionName'])}",
            shell_proc.stdout,
        )
        self.assertIn("UNITYKITS_ANDROID_VERSION_CODE=1", shell_proc.stdout)

        untracked = self.repo_dir / "temp-change.txt"
        untracked.write_text("dirty", encoding="utf-8")
        dirty_proc = _run_cli("--repo", str(self.repo_dir), "--format", "json")
        self.assertEqual(dirty_proc.returncode, 0, msg=dirty_proc.stderr)
        dirty_data = json.loads(dirty_proc.stdout)
        self.assertTrue(dirty_data["isDirty"])
        self.assertEqual(dirty_data["versionCode"], 1)
        self.assertEqual(dirty_data["versionName"], f"0.1.0+1.{expected_sha}.dirty")

        untracked.unlink()
        restored = _run_cli("--repo", str(self.repo_dir), "--format", "json")
        self.assertEqual(restored.returncode, 0, msg=restored.stderr)
        self.assertEqual(json.loads(restored.stdout), first_data)
        self.assertEqual(settings_path.read_bytes(), before_bytes)
        self.assertEqual(_run_git(self.repo_dir, "status", "--porcelain"), "")

    def test_worktree_clean_dirty_and_same_commit_rebuild(self) -> None:
        wt_dir = self.tmp_dir / "worktree-feature"
        _run_git(self.repo_dir, "worktree", "add", "-b", "feat-test", str(wt_dir))

        note = wt_dir / "feature.txt"
        note.write_text("v2", encoding="utf-8")
        _run_git(wt_dir, "add", "feature.txt")
        _run_git(wt_dir, "commit", "-m", "second commit in worktree")

        wt_sha = _run_git(wt_dir, "rev-parse", "--short=7", "HEAD")
        wt_clean_1 = _run_cli("--repo", str(wt_dir), "--format", "json")
        self.assertEqual(wt_clean_1.returncode, 0, msg=wt_clean_1.stderr)
        wt_data_1 = json.loads(wt_clean_1.stdout)
        self.assertEqual(wt_data_1["commitCount"], 2)
        self.assertEqual(wt_data_1["versionCode"], 2)
        self.assertEqual(wt_data_1["shortSha"], wt_sha)
        self.assertFalse(wt_data_1["isDirty"])
        self.assertEqual(wt_data_1["versionName"], f"0.1.0+2.{wt_sha}")

        wt_clean_2 = _run_cli("--repo", str(wt_dir), "--format", "json")
        self.assertEqual(wt_clean_2.returncode, 0, msg=wt_clean_2.stderr)
        self.assertEqual(json.loads(wt_clean_2.stdout), wt_data_1)

        note.write_text("v2-modified", encoding="utf-8")
        wt_dirty = _run_cli("--repo", str(wt_dir), "--format", "json")
        self.assertEqual(wt_dirty.returncode, 0, msg=wt_dirty.stderr)
        wt_dirty_data = json.loads(wt_dirty.stdout)
        self.assertTrue(wt_dirty_data["isDirty"])
        self.assertEqual(wt_dirty_data["versionCode"], 2)
        self.assertEqual(wt_dirty_data["versionName"], f"0.1.0+2.{wt_sha}.dirty")

        main_clean = _run_cli("--repo", str(self.repo_dir), "--format", "json")
        self.assertEqual(main_clean.returncode, 0, msg=main_clean.stderr)
        self.assertFalse(json.loads(main_clean.stdout)["isDirty"])

    def test_invalid_project_settings_returns_nonzero(self) -> None:
        bad_settings = self.tmp_dir / "BadProjectSettings.asset"
        bad_settings.write_text("  bundleVersion: invalid\n", encoding="utf-8")
        proc = _run_cli(
            "--repo",
            str(self.repo_dir),
            "--project-settings",
            str(bad_settings),
        )
        self.assertNotEqual(proc.returncode, 0)
        self.assertIn("bundleVersion", proc.stderr)


if __name__ == "__main__":
    unittest.main()
