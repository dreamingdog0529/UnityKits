#!/usr/bin/env python3
"""sandbox の Android アプリ向け versionName / versionCode を算出する。"""

from __future__ import annotations

import argparse
import json
import re
import shlex
import subprocess
import sys
from pathlib import Path

MIN_VERSION_CODE = 1
MAX_VERSION_CODE = 2_100_000_000

BUNDLE_VERSION_LINE_RE = re.compile(r"^\s*bundleVersion:\s*([^\s#]+)")
BASE_VERSION_RE = re.compile(r"^\d+\.\d+\.\d+$")
SHORT_SHA_RE = re.compile(r"^[0-9a-f]{7,}$")


def parse_base_version(project_settings_text: str) -> str:
    for line in project_settings_text.splitlines():
        match = BUNDLE_VERSION_LINE_RE.match(line)
        if match is not None:
            candidate = match.group(1).strip()
            if not BASE_VERSION_RE.match(candidate):
                raise ValueError(
                    f"bundleVersion の形式が不正です: {candidate!r}"
                )
            return candidate
    raise ValueError("ProjectSettings.asset に bundleVersion が見つかりません")


def extract_base_version(project_settings_path: Path) -> str:
    if not project_settings_path.is_file():
        raise FileNotFoundError(
            f"ProjectSettings.asset が見つかりません: {project_settings_path}"
        )
    text = project_settings_path.read_text(encoding="utf-8")
    return parse_base_version(text)


def validate_commit_count(commit_count: int) -> int:
    if isinstance(commit_count, bool) or not isinstance(commit_count, int):
        raise ValueError(f"commitCount は整数である必要があります: {commit_count!r}")
    if commit_count < MIN_VERSION_CODE or commit_count > MAX_VERSION_CODE:
        raise ValueError(
            f"commitCount が許容範囲外です: {commit_count} "
            f"(範囲: {MIN_VERSION_CODE}..{MAX_VERSION_CODE})"
        )
    return commit_count


def validate_short_sha(short_sha: str) -> str:
    if not SHORT_SHA_RE.match(short_sha):
        raise ValueError(f"shortSha の形式が不正です: {short_sha!r}")
    return short_sha


def _run_git(repo_path: Path, *args: str) -> str:
    proc = subprocess.run(
        ["git", "-C", str(repo_path), *args],
        capture_output=True,
        text=True,
        check=False,
    )
    if proc.returncode != 0:
        detail = proc.stderr.strip() or proc.stdout.strip() or f"exit code {proc.returncode}"
        raise RuntimeError(f"git {' '.join(args)} が失敗しました: {detail}")
    return proc.stdout


def resolve_git_metadata(repo_path: Path) -> tuple[int, str, bool]:
    raw_count = _run_git(repo_path, "rev-list", "--count", "HEAD").strip()
    try:
        commit_count = int(raw_count)
    except ValueError as exc:
        raise ValueError(f"commitCount を整数として解釈できません: {raw_count!r}") from exc
    validate_commit_count(commit_count)

    short_sha = _run_git(repo_path, "rev-parse", "--short=7", "HEAD").strip()
    validate_short_sha(short_sha)

    porcelain = _run_git(repo_path, "status", "--porcelain")
    is_dirty = bool(porcelain.strip())
    return commit_count, short_sha, is_dirty


def build_version_info(
    base_version: str,
    commit_count: int,
    short_sha: str,
    is_dirty: bool,
) -> dict[str, object]:
    if not BASE_VERSION_RE.match(base_version):
        raise ValueError(f"baseVersion の形式が不正です: {base_version!r}")
    validated_count = validate_commit_count(commit_count)
    validated_sha = validate_short_sha(short_sha)
    dirty_flag = bool(is_dirty)

    suffix = ".dirty" if dirty_flag else ""
    version_name = f"{base_version}+{validated_count}.{validated_sha}{suffix}"

    return {
        "baseVersion": base_version,
        "commitCount": validated_count,
        "shortSha": validated_sha,
        "isDirty": dirty_flag,
        "versionCode": validated_count,
        "versionName": version_name,
    }


def resolve_version(repo_path: Path, project_settings_path: Path) -> dict[str, object]:
    base_version = extract_base_version(project_settings_path)
    commit_count, short_sha, is_dirty = resolve_git_metadata(repo_path)
    return build_version_info(base_version, commit_count, short_sha, is_dirty)


def format_shell_output(info: dict[str, object]) -> str:
    version_name = shlex.quote(str(info["versionName"]))
    version_code = shlex.quote(str(info["versionCode"]))
    return (
        f"UNITYKITS_ANDROID_VERSION_NAME={version_name}\n"
        f"UNITYKITS_ANDROID_VERSION_CODE={version_code}"
    )


def parse_args(argv: list[str] | None = None) -> argparse.Namespace:
    default_repo = Path(__file__).resolve().parent.parent
    parser = argparse.ArgumentParser(
        description="sandbox の Android アプリ向け versionName / versionCode を解決する。"
    )
    parser.add_argument(
        "--repo",
        type=Path,
        default=default_repo,
        help="Git リポジトリまたは worktree のルートパス",
    )
    parser.add_argument(
        "--project-settings",
        type=Path,
        default=None,
        help="ProjectSettings.asset のパス",
    )
    parser.add_argument(
        "--format",
        choices=("json", "shell"),
        default="json",
        help="出力形式",
    )
    return parser.parse_args(argv)


def main(argv: list[str] | None = None) -> int:
    args = parse_args(argv)
    repo_path = args.repo.resolve()
    project_settings_path = (
        args.project_settings.resolve()
        if args.project_settings is not None
        else repo_path / "sandbox" / "ProjectSettings" / "ProjectSettings.asset"
    )

    try:
        info = resolve_version(repo_path, project_settings_path)
    except (FileNotFoundError, ValueError, RuntimeError) as exc:
        print(f"resolve-sandbox-version: {exc}", file=sys.stderr)
        return 1

    if args.format == "json":
        print(json.dumps(info, ensure_ascii=False))
    else:
        print(format_shell_output(info))
    return 0


if __name__ == "__main__":
    sys.exit(main())
