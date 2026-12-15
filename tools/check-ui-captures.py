#!/usr/bin/env python3
"""UI キャプチャ画像の第 1 段（決定論的）検査ツール。

UnityKits の UI キャプチャ出力（<output_dir>/<Target>/<WxH>.png）を対象に、
破損・空ファイル・解像度不一致・完全透明・真っ黒・真っ白・単色・基準画像との
ピクセル差分率を決定論的に検査し、後段の VLM 検査へ引き渡すための構造化 JSON 境界を出力する。
"""

from __future__ import annotations

import argparse
import hashlib
import json
import math
import os
import re
import shutil
import sys
import tempfile
from dataclasses import dataclass
from pathlib import Path
from typing import Any

SCHEMA_VERSION = 1
STAGE_NAME = "deterministic"

EXIT_OK = 0
EXIT_FAIL = 1
EXIT_ARG_ERROR = 2
EXIT_ENV_ERROR = 3

DEFAULT_BLACK_MAX_LUMA = 8
DEFAULT_WHITE_MIN_LUMA = 247
DEFAULT_UNIFORM_MIN_STDDEV = 2.0
DEFAULT_DOMINANT_COLOR_MAX_RATIO = 0.995
DEFAULT_PIXEL_CHANNEL_TOLERANCE = 4
DEFAULT_MAX_DIFF_RATIO = 0.05
DEFAULT_VLM_DIFF_THRESHOLD = 0.001

MIN_DOMINANT_COLOR_SCAN_LIMIT = 256
RESOLUTION_RE = re.compile(r"^([1-9][0-9]*)x([1-9][0-9]*)$")

REASON_FILE_MISSING = "FILE_MISSING"
REASON_FILE_EMPTY = "FILE_EMPTY"
REASON_INVALID_IMAGE = "INVALID_IMAGE"
REASON_RESOLUTION_MISMATCH = "RESOLUTION_MISMATCH"
REASON_FULLY_TRANSPARENT = "FULLY_TRANSPARENT"
REASON_ALL_BLACK = "ALL_BLACK"
REASON_ALL_WHITE = "ALL_WHITE"
REASON_UNIFORM_IMAGE = "UNIFORM_IMAGE"
REASON_DOMINANT_COLOR_EXCESS = "DOMINANT_COLOR_EXCESS"
REASON_BASELINE_INVALID = "BASELINE_INVALID"
REASON_BASELINE_SIZE_MISMATCH = "BASELINE_SIZE_MISMATCH"
REASON_BASELINE_DIFF_EXCEEDED = "BASELINE_DIFF_EXCEEDED"

BASELINE_STATUS_NOT_CONFIGURED = "not_configured"
BASELINE_STATUS_MISSING = "missing"
BASELINE_STATUS_SKIPPED = "skipped"
BASELINE_STATUS_INVALID = "invalid"
BASELINE_STATUS_SIZE_MISMATCH = "size_mismatch"
BASELINE_STATUS_DIFF_EXCEEDED = "diff_exceeded"
BASELINE_STATUS_MATCHED = "matched"

VLM_TRIGGER_DETERMINISTIC_FAILED = "deterministic_failed"
VLM_TRIGGER_NO_BASELINE_CONFIGURED = "no_baseline_configured"
VLM_TRIGGER_INITIAL_CAPTURE = "initial_capture"
VLM_TRIGGER_BASELINE_DIFF = "baseline_diff"
VLM_TRIGGER_UNCHANGED = "unchanged"


@dataclass(frozen=True)
class Thresholds:
    black_max_luma: int = DEFAULT_BLACK_MAX_LUMA
    white_min_luma: int = DEFAULT_WHITE_MIN_LUMA
    uniform_min_stddev: float = DEFAULT_UNIFORM_MIN_STDDEV
    dominant_color_max_ratio: float = DEFAULT_DOMINANT_COLOR_MAX_RATIO
    pixel_channel_tolerance: int = DEFAULT_PIXEL_CHANNEL_TOLERANCE
    max_diff_ratio: float = DEFAULT_MAX_DIFF_RATIO
    vlm_diff_threshold: float = DEFAULT_VLM_DIFF_THRESHOLD

    def to_dict(self) -> dict[str, int | float]:
        return {
            "black_max_luma": self.black_max_luma,
            "white_min_luma": self.white_min_luma,
            "uniform_min_stddev": self.uniform_min_stddev,
            "dominant_color_max_ratio": self.dominant_color_max_ratio,
            "pixel_channel_tolerance": self.pixel_channel_tolerance,
            "max_diff_ratio": self.max_diff_ratio,
            "vlm_diff_threshold": self.vlm_diff_threshold,
        }


@dataclass(frozen=True)
class CaptureTarget:
    image_path: Path
    target: str
    resolution: str | None
    expected_size: tuple[int, int] | None


def parse_resolution(raw: str) -> tuple[int, int] | None:
    match = RESOLUTION_RE.match(raw.strip().lower())
    if not match:
        return None
    return int(match.group(1)), int(match.group(2))


def parse_csv_tokens(values: list[str] | None) -> list[str]:
    if not values:
        return []
    result: list[str] = []
    seen: set[str] = set()
    for raw in values:
        for token in raw.split(","):
            cleaned = token.strip()
            if not cleaned:
                continue
            if cleaned not in seen:
                seen.add(cleaned)
                result.append(cleaned)
    return result


def validate_target_name(name: str) -> bool:
    if not name or name in (".", ".."):
        return False
    if "/" in name or "\\" in name or os.sep in name or "\x00" in name:
        return False
    return True


def validate_target_and_resolution_args(
    raw_targets: list[str] | None,
    raw_resolutions: list[str] | None,
) -> tuple[list[str], list[tuple[str, tuple[int, int]]], str | None]:
    targets: list[str] = []
    if raw_targets is not None:
        seen_targets_folded: set[str] = set()
        for raw in raw_targets:
            tokens = [tok.strip() for tok in raw.split(",") if tok.strip()]
            if not tokens:
                return [], [], "--target に空の値が指定された"
            for tok in tokens:
                if not validate_target_name(tok):
                    return [], [], f"--target に不正なパス要素が含まれている: {tok}"
                folded = tok.casefold()
                if folded not in seen_targets_folded:
                    seen_targets_folded.add(folded)
                    targets.append(tok)

    parsed_resolutions: list[tuple[str, tuple[int, int]]] = []
    if raw_resolutions is not None:
        seen_resolutions: set[str] = set()
        for raw in raw_resolutions:
            tokens = [tok.strip() for tok in raw.split(",") if tok.strip()]
            if not tokens:
                return [], [], "--resolution に空の値が指定された"
            for tok in tokens:
                parsed = parse_resolution(tok)
                if parsed is None:
                    return [], [], f"--resolution の形式が不正: {tok}"
                normalized = f"{parsed[0]}x{parsed[1]}"
                if normalized not in seen_resolutions:
                    seen_resolutions.add(normalized)
                    parsed_resolutions.append((normalized, parsed))

    return targets, parsed_resolutions, None


@dataclass(frozen=True)
class ResolvedPathInfo:
    label: str
    raw_path: Path
    canonical_path: Path
    existing_ancestor: Path
    tail_parts: tuple[str, ...]
    exists: bool
    is_dir: bool
    is_symlink: bool
    dev_ino: tuple[int, int] | None
    parts_folded: tuple[str, ...]


def resolve_path_strict(raw_path: Path, label: str = "パス") -> ResolvedPathInfo:
    raw_str = str(raw_path)
    if not raw_str or "\x00" in raw_str:
        raise ValueError(f"{label} が空または不正な文字を含んでいる: {raw_path!r}")

    abs_input = raw_path if raw_path.is_absolute() else (Path.cwd() / raw_path)
    parts = list(abs_input.parts)
    if not parts:
        raise ValueError(f"{label} を解決できない: {raw_path}")

    try:
        current = Path(parts[0]).resolve(strict=True)
    except (OSError, RuntimeError) as exc:
        raise ValueError(f"{label} のルートを解決できない: {raw_path} ({exc})") from exc

    tail: list[str] = []
    has_symlink = False

    for part in parts[1:]:
        if part in ("", "."):
            continue
        if part == "..":
            if tail:
                tail.pop()
            else:
                try:
                    current = (current / "..").resolve(strict=True)
                except (OSError, RuntimeError) as exc:
                    raise ValueError(f"{label} の親パスを解決できない: {raw_path} ({exc})") from exc
            continue

        if tail:
            tail.append(part)
            continue

        if not current.is_dir():
            raise ValueError(
                f"{label} の途中要素がディレクトリではないため解決できない: {current} ({raw_path})"
            )

        candidate = current / part
        try:
            lexists = os.path.lexists(candidate)
        except OSError as exc:
            raise ValueError(f"{label} の参照に失敗: {candidate} ({exc})") from exc

        if not lexists:
            tail.append(part)
            continue

        is_link = os.path.islink(candidate)
        if is_link:
            has_symlink = True
        try:
            current = candidate.resolve(strict=True)
        except FileNotFoundError as exc:
            if is_link:
                raise ValueError(
                    f"{label} に切れた symlink が含まれている: {candidate}"
                ) from exc
            raise ValueError(f"{label} を解決できない: {candidate} ({exc})") from exc
        except (OSError, RuntimeError) as exc:
            kind = "解決不能な symlink" if is_link else "解決不能パス"
            raise ValueError(f"{label} に {kind} が含まれている: {candidate} ({exc})") from exc

    if tail:
        canonical = current.joinpath(*tail)
        return ResolvedPathInfo(
            label=label,
            raw_path=raw_path,
            canonical_path=canonical,
            existing_ancestor=current,
            tail_parts=tuple(tail),
            exists=False,
            is_dir=False,
            is_symlink=has_symlink,
            dev_ino=None,
            parts_folded=tuple(p.casefold() for p in canonical.parts),
        )

    try:
        st = os.stat(current)
    except OSError as exc:
        raise ValueError(f"{label} の実体情報を取得できない: {current} ({exc})") from exc

    return ResolvedPathInfo(
        label=label,
        raw_path=raw_path,
        canonical_path=current,
        existing_ancestor=current,
        tail_parts=(),
        exists=True,
        is_dir=os.path.isdir(current),
        is_symlink=has_symlink or os.path.islink(abs_input),
        dev_ino=(st.st_dev, st.st_ino),
        parts_folded=tuple(p.casefold() for p in current.parts),
    )


def is_same_or_descendant_folded(
    child_folded: tuple[str, ...], parent_folded: tuple[str, ...]
) -> bool:
    if len(child_folded) < len(parent_folded):
        return False
    return child_folded[: len(parent_folded)] == parent_folded


def paths_overlap_folded(a: ResolvedPathInfo, b: ResolvedPathInfo) -> bool:
    return is_same_or_descendant_folded(
        a.parts_folded, b.parts_folded
    ) or is_same_or_descendant_folded(b.parts_folded, a.parts_folded)


def sha256_file(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as handle:
        for chunk in iter(lambda: handle.read(65536), b""):
            digest.update(chunk)
    return digest.hexdigest()


def collect_baseline_inventory(
    baseline_dir: Path,
) -> tuple[ResolvedPathInfo, list[ResolvedPathInfo]]:
    root_info = resolve_path_strict(baseline_dir, label="--baseline-dir")
    if not root_info.exists or not root_info.is_dir:
        raise ValueError(f"--baseline-dir が存在しないかディレクトリではない: {baseline_dir}")

    entries: list[ResolvedPathInfo] = [root_info]
    for dirpath, dirnames, filenames in os.walk(root_info.canonical_path, followlinks=False):
        dirnames.sort()
        filenames.sort()
        current_dir = Path(dirpath)
        for name in dirnames:
            entries.append(
                resolve_path_strict(current_dir / name, label="基準ディレクトリ配下")
            )
        for name in filenames:
            entries.append(
                resolve_path_strict(current_dir / name, label="基準ファイル")
            )
    return root_info, entries


def capture_output_anchor(
    capture_dir: Path, targets: list[str]
) -> dict[str, Any]:
    root_info = resolve_path_strict(capture_dir, label="--capture-dir")
    ancestor_stat = os.stat(root_info.existing_ancestor)
    target_anchors: dict[str, dict[str, Any]] = {}
    for target in targets:
        target_path = capture_dir / target
        t_info = resolve_path_strict(target_path, label=f"出力先ターゲット({target})")
        t_anc_stat = os.stat(t_info.existing_ancestor)
        target_anchors[target] = {
            "canonical_path": str(t_info.canonical_path),
            "existing_ancestor": str(t_info.existing_ancestor),
            "ancestor_dev": t_anc_stat.st_dev,
            "ancestor_ino": t_anc_stat.st_ino,
            "exists": t_info.exists,
            "is_symlink": t_info.is_symlink,
            "dev": t_info.dev_ino[0] if t_info.dev_ino else None,
            "ino": t_info.dev_ino[1] if t_info.dev_ino else None,
        }
    return {
        "canonical_path": str(root_info.canonical_path),
        "existing_ancestor": str(root_info.existing_ancestor),
        "ancestor_dev": ancestor_stat.st_dev,
        "ancestor_ino": ancestor_stat.st_ino,
        "exists": root_info.exists,
        "is_symlink": root_info.is_symlink,
        "dev": root_info.dev_ino[0] if root_info.dev_ino else None,
        "ino": root_info.dev_ino[1] if root_info.dev_ino else None,
        "targets": target_anchors,
    }


def verify_output_anchor(
    expected_anchor: dict[str, Any], capture_dir: Path, targets: list[str]
) -> list[str]:
    errors: list[str] = []
    try:
        current = capture_output_anchor(capture_dir, targets)
    except ValueError as exc:
        return [f"出力先の再解決に失敗: {exc}"]

    if current["canonical_path"] != expected_anchor.get("canonical_path"):
        errors.append(
            f"出力先の実体パスが事前検査から変化した: "
            f"expected={expected_anchor.get('canonical_path')} actual={current['canonical_path']}"
        )
    if expected_anchor.get("exists"):
        if (current["dev"], current["ino"]) != (
            expected_anchor.get("dev"),
            expected_anchor.get("ino"),
        ):
            errors.append("出力先ディレクトリの inode が事前検査から差し替わった")
        if current["is_symlink"] != expected_anchor.get("is_symlink"):
            errors.append("出力先ディレクトリの symlink 状態が事前検査から変化した")
    else:
        if current["existing_ancestor"] == expected_anchor.get("existing_ancestor"):
            if (current["ancestor_dev"], current["ancestor_ino"]) != (
                expected_anchor.get("ancestor_dev"),
                expected_anchor.get("ancestor_ino"),
            ):
                errors.append("出力先親ディレクトリの inode が事前検査から差し替わった")
        elif current["is_symlink"]:
            errors.append("出力先ディレクトリが symlink に差し替わった")

    expected_targets = expected_anchor.get("targets", {})
    for target in targets:
        exp_t = expected_targets.get(target)
        cur_t = current["targets"].get(target)
        if exp_t is None or cur_t is None:
            continue
        if cur_t["canonical_path"] != exp_t.get("canonical_path"):
            errors.append(
                f"出力先ターゲット({target})の実体パスが事前検査から変化した: "
                f"expected={exp_t.get('canonical_path')} actual={cur_t['canonical_path']}"
            )
        if cur_t["is_symlink"] and not exp_t.get("is_symlink"):
            errors.append(f"出力先ターゲット({target})が symlink に差し替わった")
        if exp_t.get("exists") and (cur_t["dev"], cur_t["ino"]) != (
            exp_t.get("dev"),
            exp_t.get("ino"),
        ):
            errors.append(f"出力先ターゲット({target})の inode が事前検査から差し替わった")
    return errors


def capture_baseline_snapshot(
    baseline_dir: Path,
    capture_anchor: dict[str, Any] | None = None,
) -> dict[str, Any]:
    root_info = resolve_path_strict(baseline_dir, label="--baseline-dir")
    if not root_info.exists or not root_info.is_dir or root_info.dev_ino is None:
        raise ValueError(f"--baseline-dir が存在しないかディレクトリではない: {baseline_dir}")

    root_path = root_info.canonical_path
    entries: list[dict[str, Any]] = []
    for dirpath, dirnames, filenames in os.walk(root_path, followlinks=False):
        dirnames.sort()
        filenames.sort()
        current_dir = Path(dirpath)
        for name in dirnames:
            full = current_dir / name
            info = resolve_path_strict(full, label="基準ディレクトリ配下")
            if info.dev_ino is None:
                raise ValueError(f"基準ディレクトリ配下の実体 ID を取得できない: {full}")
            rel = full.relative_to(root_path).as_posix()
            entries.append(
                {
                    "rel_path": rel,
                    "kind": "dir",
                    "exists": True,
                    "is_symlink": os.path.islink(full),
                    "dev": info.dev_ino[0],
                    "ino": info.dev_ino[1],
                }
            )
        for name in filenames:
            full = current_dir / name
            info = resolve_path_strict(full, label="基準ファイル")
            if info.dev_ino is None:
                raise ValueError(f"基準ファイルの実体 ID を取得できない: {full}")
            st = os.stat(info.canonical_path)
            rel = full.relative_to(root_path).as_posix()
            entries.append(
                {
                    "rel_path": rel,
                    "kind": "file",
                    "exists": True,
                    "is_symlink": os.path.islink(full),
                    "dev": info.dev_ino[0],
                    "ino": info.dev_ino[1],
                    "size": st.st_size,
                    "sha256": sha256_file(info.canonical_path),
                }
            )

    entries.sort(key=lambda item: (item["rel_path"], item["kind"]))
    snapshot: dict[str, Any] = {
        "schema_version": SCHEMA_VERSION,
        "baseline_dir": str(root_path),
        "root_exists": True,
        "root_dev": root_info.dev_ino[0],
        "root_ino": root_info.dev_ino[1],
        "entries": entries,
    }
    if capture_anchor is not None:
        snapshot["capture_anchor"] = capture_anchor
    return snapshot


def load_baseline_manifest(manifest_path: Path) -> dict[str, Any]:
    try:
        data = json.loads(manifest_path.read_text(encoding="utf-8"))
    except Exception as exc:
        raise ValueError(f"--baseline-manifest の読み込みに失敗: {manifest_path} ({exc})") from exc
    if not isinstance(data, dict) or data.get("schema_version") != SCHEMA_VERSION:
        raise ValueError(f"--baseline-manifest のスキーマが不正: {manifest_path}")
    if not isinstance(data.get("entries"), list):
        raise ValueError(f"--baseline-manifest の entries が不正: {manifest_path}")
    return data


def verify_baseline_snapshot(
    expected: dict[str, Any], baseline_dir: Path
) -> list[str]:
    try:
        actual = capture_baseline_snapshot(baseline_dir)
    except ValueError as exc:
        return [f"基準ディレクトリの再検証に失敗: {exc}"]

    diffs: list[str] = []
    if actual["baseline_dir"] != expected.get("baseline_dir"):
        diffs.append(
            f"基準ディレクトリ実体パスが変化: expected={expected.get('baseline_dir')} actual={actual['baseline_dir']}"
        )
    if (actual["root_dev"], actual["root_ino"]) != (
        expected.get("root_dev"),
        expected.get("root_ino"),
    ):
        diffs.append(
            f"基準ディレクトリの実体 ID が変化: "
            f"expected=({expected.get('root_dev')},{expected.get('root_ino')}) "
            f"actual=({actual['root_dev']},{actual['root_ino']})"
        )

    exp_map = {e["rel_path"]: e for e in expected.get("entries", [])}
    act_map = {e["rel_path"]: e for e in actual.get("entries", [])}

    for missing in sorted(set(exp_map) - set(act_map)):
        diffs.append(f"基準エントリが消失: {missing}")
    for added in sorted(set(act_map) - set(exp_map)):
        diffs.append(f"基準エントリが新規追加された: {added}")

    for rel in sorted(set(exp_map) & set(act_map)):
        exp_e = exp_map[rel]
        act_e = act_map[rel]
        for key in ("kind", "exists", "is_symlink", "dev", "ino", "size", "sha256"):
            if exp_e.get(key) != act_e.get(key):
                diffs.append(
                    f"基準エントリが変化 ({rel}, {key}): expected={exp_e.get(key)!r} actual={act_e.get(key)!r}"
                )
    return diffs


def _collect_existing_png_infos(root: Path, label_prefix: str) -> list[ResolvedPathInfo]:
    found: list[ResolvedPathInfo] = []
    if not os.path.lexists(root):
        return found
    root_info = resolve_path_strict(root, label=label_prefix)
    if not root_info.exists or not root_info.is_dir:
        return found
    for dirpath, dirnames, filenames in os.walk(root_info.canonical_path, followlinks=False):
        dirnames.sort()
        filenames.sort()
        current_dir = Path(dirpath)
        for name in dirnames:
            found.append(
                resolve_path_strict(current_dir / name, label=f"{label_prefix} 配下ディレクトリ")
            )
        for name in filenames:
            if name.lower().endswith(".png"):
                found.append(
                    resolve_path_strict(current_dir / name, label=f"{label_prefix} 既存 PNG")
                )
    return found


def validate_entity_separation(
    capture_dir: str | None,
    positional_paths: list[str],
    targets_filter: list[str],
    parsed_resolutions: list[tuple[str, tuple[int, int]]],
    baseline_dir: str | None,
    json_out: str | None,
    write_baseline_manifest: str | None = None,
) -> tuple[str | None, int]:
    output_entries: list[ResolvedPathInfo] = []

    try:
        if capture_dir is not None:
            cap_path = Path(capture_dir)
            cap_info = resolve_path_strict(cap_path, label="--capture-dir")
            if cap_info.exists and not cap_info.is_dir:
                return f"--capture-dir がディレクトリではない: {capture_dir}", EXIT_ARG_ERROR
            output_entries.append(cap_info)

            for target_name in targets_filter:
                t_dir = cap_path / target_name
                t_info = resolve_path_strict(t_dir, label=f"出力先ターゲット({target_name})")
                if t_info.exists and not t_info.is_dir:
                    return f"出力先ターゲットがディレクトリではない: {t_dir}", EXIT_ARG_ERROR
                output_entries.append(t_info)
                for res_str, _ in parsed_resolutions:
                    png_path = t_dir / f"{res_str}.png"
                    png_info = resolve_path_strict(
                        png_path, label=f"出力予定 PNG({target_name}/{res_str}.png)"
                    )
                    if png_info.exists and png_info.is_dir:
                        return f"出力予定 PNG パスがディレクトリである: {png_path}", EXIT_ARG_ERROR
                    output_entries.append(png_info)

            output_entries.extend(_collect_existing_png_infos(cap_path, "--capture-dir"))

        for raw_pos in positional_paths:
            pos_path = Path(raw_pos)
            pos_info = resolve_path_strict(pos_path, label=f"指定パス({raw_pos})")
            output_entries.append(pos_info)
            if pos_info.exists and pos_info.is_dir:
                output_entries.extend(_collect_existing_png_infos(pos_path, f"指定ディレクトリ({raw_pos})"))

        report_info: ResolvedPathInfo | None = None
        report_parent_info: ResolvedPathInfo | None = None
        if json_out is not None:
            report_path = Path(json_out)
            report_info = resolve_path_strict(report_path, label="JSON レポート出力先")
            if report_info.exists and report_info.is_dir:
                return f"JSON レポート出力先がディレクトリである: {json_out}", EXIT_ARG_ERROR
            report_parent_info = resolve_path_strict(
                report_path.parent, label="JSON レポート親ディレクトリ"
            )
            output_entries.append(report_info)

        manifest_out_info: ResolvedPathInfo | None = None
        manifest_parent_info: ResolvedPathInfo | None = None
        if write_baseline_manifest is not None:
            manifest_path = Path(write_baseline_manifest)
            manifest_out_info = resolve_path_strict(
                manifest_path, label="基準マニフェスト出力先"
            )
            if manifest_out_info.exists and manifest_out_info.is_dir:
                return (
                    f"基準マニフェスト出力先がディレクトリである: {write_baseline_manifest}",
                    EXIT_ARG_ERROR,
                )
            manifest_parent_info = resolve_path_strict(
                manifest_path.parent, label="基準マニフェスト親ディレクトリ"
            )
            output_entries.append(manifest_out_info)

        if baseline_dir is None:
            return None, EXIT_OK

        base_root_info, baseline_entries = collect_baseline_inventory(Path(baseline_dir))
    except ValueError as exc:
        return str(exc), EXIT_ARG_ERROR
    except OSError as exc:
        return f"実体分離検査のファイル参照に失敗: {exc}", EXIT_ENV_ERROR

    # 出力先群 × 基準ディレクトリ・基準全件 の直積で衝突を検査する
    for out_info in output_entries:
        for base_info in baseline_entries:
            if paths_overlap_folded(out_info, base_info):
                return (
                    f"出力先と基準が衝突している（同一/包含/大小同一視）: "
                    f"{out_info.label}={out_info.canonical_path} <-> "
                    f"{base_info.label}={base_info.canonical_path}",
                    EXIT_ARG_ERROR,
                )
            if (
                out_info.dev_ino is not None
                and base_info.dev_ino is not None
                and out_info.dev_ino == base_info.dev_ino
            ):
                return (
                    f"出力先と基準が同一実体（inode/hardlink/symlink）を指している: "
                    f"{out_info.label}={out_info.raw_path} <-> "
                    f"{base_info.label}={base_info.raw_path}",
                    EXIT_ARG_ERROR,
                )

    for parent_info in (report_parent_info, manifest_parent_info):
        if parent_info is None:
            continue
        if is_same_or_descendant_folded(
            parent_info.parts_folded, base_root_info.parts_folded
        ):
            return (
                f"{parent_info.label} が基準ディレクトリ配下に位置している: "
                f"{parent_info.canonical_path} <-> {base_root_info.canonical_path}",
                EXIT_ARG_ERROR,
            )
        if (
            parent_info.dev_ino is not None
            and base_root_info.dev_ino is not None
            and parent_info.dev_ino == base_root_info.dev_ino
        ):
            return (
                f"{parent_info.label} が基準ディレクトリと同一実体を指している: "
                f"{parent_info.raw_path}",
                EXIT_ARG_ERROR,
            )

    return None, EXIT_OK


def publish_from_stage(
    stage_dir: Path,
    capture_dir: Path,
    targets: list[str],
    parsed_resolutions: list[tuple[str, tuple[int, int]]],
    baseline_dir: Path | None,
    baseline_manifest_path: Path | None,
    json_out: str | None,
) -> tuple[str | None, int]:
    if not targets or not parsed_resolutions:
        return "--publish-from には --target と --resolution の指定が必要", EXIT_ARG_ERROR

    try:
        stage_info = resolve_path_strict(stage_dir, label="--publish-from")
    except ValueError as exc:
        return str(exc), EXIT_ARG_ERROR
    if not stage_info.exists or not stage_info.is_dir:
        return f"--publish-from が存在しないかディレクトリではない: {stage_dir}", EXIT_ARG_ERROR

    # 1. 出力対象・出力先・基準の実体分離を再検査
    sep_err, sep_code = validate_entity_separation(
        capture_dir=str(capture_dir),
        positional_paths=[],
        targets_filter=targets,
        parsed_resolutions=parsed_resolutions,
        baseline_dir=str(baseline_dir) if baseline_dir is not None else None,
        json_out=json_out,
    )
    if sep_err is not None:
        return sep_err, sep_code

    expected_manifest: dict[str, Any] | None = None
    if baseline_manifest_path is not None:
        try:
            expected_manifest = load_baseline_manifest(baseline_manifest_path)
        except ValueError as exc:
            return str(exc), EXIT_ARG_ERROR
        if "capture_anchor" in expected_manifest:
            anchor_errs = verify_output_anchor(
                expected_manifest["capture_anchor"], capture_dir, targets
            )
            if anchor_errs:
                return "; ".join(anchor_errs), EXIT_FAIL
        if baseline_dir is not None:
            pre_diffs = verify_baseline_snapshot(expected_manifest, baseline_dir)
            if pre_diffs:
                return f"公開前の基準不変性検証に失敗: {'; '.join(pre_diffs[:5])}", EXIT_FAIL
    elif baseline_dir is not None:
        try:
            expected_manifest = capture_baseline_snapshot(baseline_dir)
        except ValueError as exc:
            return str(exc), EXIT_ARG_ERROR

    # ステージ側 PNG の存在確認
    publish_pairs: list[tuple[Path, Path]] = []
    for target_name in targets:
        for res_str, _ in parsed_resolutions:
            src_png = stage_info.canonical_path / target_name / f"{res_str}.png"
            if not src_png.is_file() or src_png.stat().st_size <= 0:
                return f"ステージ出力 PNG が存在しないか空: {src_png}", EXIT_FAIL
            dst_png = capture_dir / target_name / f"{res_str}.png"
            publish_pairs.append((src_png, dst_png))

    # 2. 同一親の新規一時ファイルから os.replace（rename）で原子的に公開する
    for src_png, dst_png in publish_pairs:
        dst_parent = dst_png.parent
        try:
            dst_parent.mkdir(parents=True, exist_ok=True)
            # 作成直後にも親リンク差替えや基準衝突がないことを再確認
            parent_info = resolve_path_strict(dst_parent, label="公開先親ディレクトリ")
            if not parent_info.is_dir:
                return f"公開先親がディレクトリではない: {dst_parent}", EXIT_FAIL
            if baseline_dir is not None:
                base_root_info = resolve_path_strict(baseline_dir, label="--baseline-dir")
                if paths_overlap_folded(parent_info, base_root_info):
                    return (
                        f"公開先親ディレクトリが基準と衝突した: {parent_info.canonical_path}",
                        EXIT_FAIL,
                    )
        except (ValueError, OSError) as exc:
            return f"公開先親ディレクトリの検証に失敗: {dst_parent} ({exc})", EXIT_FAIL

        tmp_name: str | None = None
        try:
            fd, tmp_name = tempfile.mkstemp(
                prefix=".ui-capture-publish-",
                suffix=".tmp",
                dir=str(parent_info.canonical_path),
            )
            with os.fdopen(fd, "wb") as out_handle:
                with src_png.open("rb") as in_handle:
                    shutil.copyfileobj(in_handle, out_handle)
                out_handle.flush()
                os.fsync(out_handle.fileno())
            os.replace(tmp_name, parent_info.canonical_path / dst_png.name)
            tmp_name = None
        except OSError as exc:
            return f"公開先 PNG の原子的配置に失敗: {dst_png} ({exc})", EXIT_ENV_ERROR
        finally:
            if tmp_name is not None and os.path.exists(tmp_name):
                try:
                    os.unlink(tmp_name)
                except OSError:
                    pass

    # 3. 公開後の基準不変性照合
    if baseline_dir is not None and expected_manifest is not None:
        post_diffs = verify_baseline_snapshot(expected_manifest, baseline_dir)
        if post_diffs:
            return f"公開後の基準不変性検証に失敗: {'; '.join(post_diffs[:5])}", EXIT_FAIL

    return None, EXIT_OK


def load_pillow() -> tuple[Any, Any, Any]:
    try:
        from PIL import Image, ImageChops, ImageStat
    except ModuleNotFoundError as exc:
        raise RuntimeError(
            "Pillow (PIL) が導入されていないため検査を実行できない"
        ) from exc
    return Image, ImageChops, ImageStat


def infer_capture_target(
    image_path: Path, explicit_resolution: tuple[int, int] | None
) -> CaptureTarget:
    resolved = image_path.resolve()
    stem_size = parse_resolution(resolved.stem)
    resolution_str = f"{stem_size[0]}x{stem_size[1]}" if stem_size is not None else None
    expected_size = explicit_resolution or stem_size
    target_name = resolved.parent.name if resolved.parent.name else resolved.stem
    return CaptureTarget(
        image_path=resolved,
        target=target_name,
        resolution=resolution_str,
        expected_size=expected_size,
    )


def _iter_png_files(root: Path) -> list[Path]:
    found: list[Path] = []
    for path in root.rglob("*"):
        if path.is_file() and path.suffix.lower() == ".png":
            found.append(path)
    return sorted(found)


def collect_targets(
    positional_paths: list[str],
    capture_dir: str | None,
    targets_filter: list[str],
    resolutions_filter: list[str],
    explicit_resolution: tuple[int, int] | None,
) -> tuple[list[CaptureTarget], str | None, int]:
    for target_name in targets_filter:
        if not validate_target_name(target_name):
            return [], f"--target に不正なパス要素が含まれている: {target_name}", EXIT_ARG_ERROR

    parsed_resolutions: list[tuple[str, tuple[int, int]]] = []
    for res_token in resolutions_filter:
        parsed = parse_resolution(res_token)
        if parsed is None:
            return [], f"--resolution の形式が不正: {res_token}", EXIT_ARG_ERROR
        parsed_resolutions.append((f"{parsed[0]}x{parsed[1]}", parsed))

    items: list[CaptureTarget] = []
    seen_paths: set[Path] = set()

    if capture_dir is not None:
        root = Path(capture_dir).resolve()
        try:
            exists_dir = root.exists() and root.is_dir()
        except OSError as exc:
            return [], f"--capture-dir の参照に失敗: {capture_dir} ({exc})", EXIT_ENV_ERROR
        if not exists_dir:
            return [], f"--capture-dir が存在しないかディレクトリではない: {capture_dir}", EXIT_ARG_ERROR

        dir_items_count = 0
        if targets_filter and parsed_resolutions:
            for target_name in targets_filter:
                for res_str, parsed_size in parsed_resolutions:
                    png_path = (root / target_name / f"{res_str}.png").resolve()
                    if png_path not in seen_paths:
                        seen_paths.add(png_path)
                        items.append(
                            CaptureTarget(
                                image_path=png_path,
                                target=target_name,
                                resolution=res_str,
                                expected_size=explicit_resolution or parsed_size,
                            )
                        )
                        dir_items_count += 1
        else:
            allowed_targets = {t.lower() for t in targets_filter} if targets_filter else None
            allowed_res = {res_str for res_str, _ in parsed_resolutions} if parsed_resolutions else None
            matched_targets: set[str] = set()
            try:
                png_files = _iter_png_files(root)
            except OSError as exc:
                return [], f"--capture-dir の走査に失敗: {capture_dir} ({exc})", EXIT_ENV_ERROR
            for png_path in png_files:
                resolved = png_path.resolve()
                item = infer_capture_target(resolved, explicit_resolution)
                if allowed_targets and item.target.lower() not in allowed_targets:
                    continue
                if allowed_res and (item.resolution is None or item.resolution.lower() not in allowed_res):
                    continue
                matched_targets.add(item.target.lower())
                if resolved not in seen_paths:
                    seen_paths.add(resolved)
                    items.append(item)
                    dir_items_count += 1
            if allowed_targets:
                missing_targets = sorted(allowed_targets - matched_targets)
                if missing_targets:
                    return (
                        [],
                        f"--capture-dir に対象画像が存在しない: {', '.join(missing_targets)}",
                        EXIT_ARG_ERROR,
                    )
        if dir_items_count == 0:
            return [], f"--capture-dir から検査対象の PNG 画像が見つからない: {capture_dir}", EXIT_ARG_ERROR

    for raw_path in positional_paths:
        path = Path(raw_path)
        try:
            exists = path.exists()
            is_dir = path.is_dir() if exists else False
        except OSError as exc:
            return [], f"指定パスの参照に失敗: {raw_path} ({exc})", EXIT_ENV_ERROR
        if not exists:
            return [], f"指定パスが存在しない: {raw_path}", EXIT_ARG_ERROR
        if is_dir:
            try:
                png_files = _iter_png_files(path)
            except OSError as exc:
                return [], f"ディレクトリの走査に失敗: {raw_path} ({exc})", EXIT_ENV_ERROR
            for png_path in png_files:
                resolved = png_path.resolve()
                if resolved not in seen_paths:
                    seen_paths.add(resolved)
                    items.append(infer_capture_target(resolved, explicit_resolution))
        else:
            resolved = path.resolve()
            if resolved not in seen_paths:
                seen_paths.add(resolved)
                items.append(infer_capture_target(resolved, explicit_resolution))

    if not items:
        return [], "検査対象の PNG 画像が 0 件のため検証を実行できない", EXIT_ARG_ERROR
    return items, None, EXIT_OK


def resolve_baseline_path(baseline_dir: Path | None, item: CaptureTarget) -> Path | None:
    if baseline_dir is None:
        return None
    if item.resolution is not None:
        return (baseline_dir / item.target / f"{item.resolution}.png").resolve()
    return (baseline_dir / item.target / item.image_path.name).resolve()


def compute_dominant_color_ratio(
    rgb_image: Any, total_pixels: int, max_ratio_threshold: float
) -> float | None:
    # 支配色占有率が閾値以上なら残余画素のユニーク色数は total*(1-threshold)+1 以下に限られるため、
    # この数学的上限で打ち切ることで偽陰性ゼロと多色 UI 画像での高速化を両立する。
    max_remaining_colors = int(total_pixels * max(0.0, 1.0 - max_ratio_threshold)) + 2
    scan_limit = min(total_pixels, max(MIN_DOMINANT_COLOR_SCAN_LIMIT, max_remaining_colors))
    colors = rgb_image.getcolors(maxcolors=scan_limit)
    if colors is None:
        return None
    max_count = max(count for count, _ in colors)
    return max_count / total_pixels


def compute_pixel_diff_ratio(
    current_rgba: Any, baseline_rgba: Any, channel_tolerance: int, image_chops: Any
) -> float:
    diff = image_chops.difference(current_rgba, baseline_rgba)
    r_ch, g_ch, b_ch, a_ch = diff.split()
    max_diff = image_chops.lighter(
        image_chops.lighter(r_ch, g_ch),
        image_chops.lighter(b_ch, a_ch),
    )
    histogram = max_diff.histogram()
    total_pixels = current_rgba.width * current_rgba.height
    if channel_tolerance >= 255:
        return 0.0
    changed_pixels = sum(histogram[channel_tolerance + 1 :])
    return changed_pixels / total_pixels


def build_vlm_handoff(
    deterministic_status: str,
    baseline_status: str,
    diff_ratio: float | None,
    thresholds: Thresholds,
) -> dict[str, Any]:
    if deterministic_status != "PASS":
        return {
            "needs_vlm": False,
            "trigger": VLM_TRIGGER_DETERMINISTIC_FAILED,
        }
    if baseline_status == BASELINE_STATUS_NOT_CONFIGURED:
        return {
            "needs_vlm": True,
            "trigger": VLM_TRIGGER_NO_BASELINE_CONFIGURED,
        }
    if baseline_status == BASELINE_STATUS_MISSING:
        return {
            "needs_vlm": True,
            "trigger": VLM_TRIGGER_INITIAL_CAPTURE,
        }
    if diff_ratio is not None and diff_ratio >= thresholds.vlm_diff_threshold:
        return {
            "needs_vlm": True,
            "trigger": VLM_TRIGGER_BASELINE_DIFF,
        }
    return {
        "needs_vlm": False,
        "trigger": VLM_TRIGGER_UNCHANGED,
    }


def _inspect_image_content(
    rgba_image: Any,
    thresholds: Thresholds,
    image_mod: Any,
    image_stat: Any,
    reasons: list[dict[str, str]],
    metrics: dict[str, Any],
) -> None:
    width, height = rgba_image.size
    alpha_band = rgba_image.getchannel("A")
    _, max_alpha = alpha_band.getextrema()
    if max_alpha == 0:
        reasons.append(
            {
                "code": REASON_FULLY_TRANSPARENT,
                "message": "完全透明画像（全画素 alpha=0）を検出",
            }
        )
        return

    # 透過領域の裏 RGB バッファによるすり抜けを防ぐため黒背景へ合成してから輝度・単色評価を行う
    opaque_bg = image_mod.new("RGBA", (width, height), (0, 0, 0, 255))
    composited = image_mod.alpha_composite(opaque_bg, rgba_image)
    rgb_image = composited.convert("RGB")
    luma_image = rgb_image.convert("L")
    try:
        stat = image_stat.Stat(luma_image)
        min_luma, max_luma = stat.extrema[0]
        raw_mean = float(stat.mean[0])
        raw_stddev = float(stat.stddev[0])
        total_pixels = width * height
        raw_dominant = compute_dominant_color_ratio(
            rgb_image, total_pixels, thresholds.dominant_color_max_ratio
        )
    finally:
        luma_image.close()
        rgb_image.close()
        composited.close()
        opaque_bg.close()

    metrics["min_luma"] = int(min_luma)
    metrics["max_luma"] = int(max_luma)
    metrics["mean_luma"] = round(raw_mean, 4)
    metrics["stddev_luma"] = round(raw_stddev, 4)
    metrics["dominant_color_ratio"] = (
        round(raw_dominant, 6) if raw_dominant is not None else None
    )

    is_black = max_luma <= thresholds.black_max_luma
    is_white = min_luma >= thresholds.white_min_luma

    if is_black:
        reasons.append(
            {
                "code": REASON_ALL_BLACK,
                "message": f"真っ黒画像を検出（max_luma={max_luma} <= {thresholds.black_max_luma}）",
            }
        )
    elif is_white:
        reasons.append(
            {
                "code": REASON_ALL_WHITE,
                "message": f"真っ白画像を検出（min_luma={min_luma} >= {thresholds.white_min_luma}）",
            }
        )
    else:
        if raw_stddev < thresholds.uniform_min_stddev:
            reasons.append(
                {
                    "code": REASON_UNIFORM_IMAGE,
                    "message": (
                        f"単色またはほぼ単色画像を検出"
                        f"（stddev_luma={raw_stddev:.6f} < {thresholds.uniform_min_stddev}）"
                    ),
                }
            )
        if (
            raw_dominant is not None
            and raw_dominant >= thresholds.dominant_color_max_ratio
        ):
            reasons.append(
                {
                    "code": REASON_DOMINANT_COLOR_EXCESS,
                    "message": (
                        f"単一色の占有率が上限を超過"
                        f"（dominant_color_ratio={raw_dominant:.6f} >= {thresholds.dominant_color_max_ratio}）"
                    ),
                }
            )


def _compare_with_baseline(
    rgba_image: Any,
    baseline_path: Path,
    thresholds: Thresholds,
    image_mod: Any,
    image_chops: Any,
    reasons: list[dict[str, str]],
    metrics: dict[str, Any],
) -> float | None:
    width, height = rgba_image.size
    try:
        with image_mod.open(baseline_path) as base_opened:
            base_w, base_h = base_opened.size
            if (base_w, base_h) != (width, height):
                metrics["baseline_status"] = BASELINE_STATUS_SIZE_MISMATCH
                metrics["diff_ratio"] = 1.0
                reasons.append(
                    {
                        "code": REASON_BASELINE_SIZE_MISMATCH,
                        "message": (
                            f"基準画像と解像度不一致"
                            f"（基準: {base_w}x{base_h}, 実際: {width}x{height}）"
                        ),
                    }
                )
                return 1.0
            base_opened.load()
            base_rgba = base_opened.convert("RGBA")
    except Exception as exc:
        metrics["baseline_status"] = BASELINE_STATUS_INVALID
        reasons.append(
            {
                "code": REASON_BASELINE_INVALID,
                "message": f"基準画像を読み込めない: {baseline_path} ({exc})",
            }
        )
        return None

    try:
        raw_diff = compute_pixel_diff_ratio(
            rgba_image,
            base_rgba,
            thresholds.pixel_channel_tolerance,
            image_chops,
        )
    finally:
        base_rgba.close()

    metrics["diff_ratio"] = round(raw_diff, 6)
    if raw_diff > thresholds.max_diff_ratio:
        metrics["baseline_status"] = BASELINE_STATUS_DIFF_EXCEEDED
        reasons.append(
            {
                "code": REASON_BASELINE_DIFF_EXCEEDED,
                "message": (
                    f"基準画像とのピクセル差分率が上限を超過"
                    f"（diff_ratio={raw_diff:.6f} > {thresholds.max_diff_ratio}）"
                ),
            }
        )
    else:
        metrics["baseline_status"] = BASELINE_STATUS_MATCHED
    return raw_diff


def evaluate_capture(
    item: CaptureTarget,
    baseline_dir: Path | None,
    thresholds: Thresholds,
    pil_modules: tuple[Any, Any, Any],
) -> dict[str, Any]:
    image_mod, image_chops, image_stat = pil_modules
    reasons: list[dict[str, str]] = []
    baseline_configured = baseline_dir is not None
    baseline_path = resolve_baseline_path(baseline_dir, item)
    baseline_exists = False
    if baseline_path is not None:
        try:
            baseline_exists = baseline_path.exists()
        except OSError:
            baseline_exists = False

    metrics: dict[str, Any] = {
        "width": None,
        "height": None,
        "expected_width": item.expected_size[0] if item.expected_size else None,
        "expected_height": item.expected_size[1] if item.expected_size else None,
        "file_size_bytes": 0,
        "mean_luma": None,
        "stddev_luma": None,
        "min_luma": None,
        "max_luma": None,
        "dominant_color_ratio": None,
        "baseline_status": (
            BASELINE_STATUS_NOT_CONFIGURED
            if not baseline_configured
            else BASELINE_STATUS_SKIPPED
        ),
        "diff_ratio": None,
    }

    try:
        exists = item.image_path.exists()
    except OSError as exc:
        reasons.append(
            {
                "code": REASON_INVALID_IMAGE,
                "message": f"画像ファイルを参照できない: {item.image_path} ({exc})",
            }
        )
        return _finalize_result(item, baseline_path, baseline_exists, reasons, metrics, None, thresholds)

    if not exists:
        reasons.append(
            {
                "code": REASON_FILE_MISSING,
                "message": f"画像ファイルが存在しない: {item.image_path}",
            }
        )
        return _finalize_result(item, baseline_path, baseline_exists, reasons, metrics, None, thresholds)

    try:
        file_size = item.image_path.stat().st_size
    except OSError as exc:
        reasons.append(
            {
                "code": REASON_INVALID_IMAGE,
                "message": f"画像ファイルの情報を取得できない: {item.image_path} ({exc})",
            }
        )
        return _finalize_result(item, baseline_path, baseline_exists, reasons, metrics, None, thresholds)

    metrics["file_size_bytes"] = file_size
    if file_size <= 0:
        reasons.append(
            {
                "code": REASON_FILE_EMPTY,
                "message": f"画像ファイルが空（0 バイト）: {item.image_path}",
            }
        )
        return _finalize_result(item, baseline_path, baseline_exists, reasons, metrics, None, thresholds)

    try:
        with image_mod.open(item.image_path) as opened:
            opened.load()
            width, height = opened.size
            rgba_image = opened.convert("RGBA")
    except Exception as exc:
        reasons.append(
            {
                "code": REASON_INVALID_IMAGE,
                "message": f"画像として読み込めない: {exc}",
            }
        )
        return _finalize_result(item, baseline_path, baseline_exists, reasons, metrics, None, thresholds)

    raw_diff: float | None = None
    try:
        metrics["width"] = width
        metrics["height"] = height

        if item.expected_size is not None and (width, height) != item.expected_size:
            exp_w, exp_h = item.expected_size
            reasons.append(
                {
                    "code": REASON_RESOLUTION_MISMATCH,
                    "message": f"解像度不一致（期待: {exp_w}x{exp_h}, 実際: {width}x{height}）",
                }
            )

        _inspect_image_content(rgba_image, thresholds, image_mod, image_stat, reasons, metrics)

        if baseline_configured:
            if baseline_path is not None and baseline_exists:
                raw_diff = _compare_with_baseline(
                    rgba_image,
                    baseline_path,
                    thresholds,
                    image_mod,
                    image_chops,
                    reasons,
                    metrics,
                )
            else:
                metrics["baseline_status"] = BASELINE_STATUS_MISSING
    finally:
        rgba_image.close()

    return _finalize_result(item, baseline_path, baseline_exists, reasons, metrics, raw_diff, thresholds)


def _finalize_result(
    item: CaptureTarget,
    baseline_path: Path | None,
    baseline_exists: bool,
    reasons: list[dict[str, str]],
    metrics: dict[str, Any],
    raw_diff: float | None,
    thresholds: Thresholds,
) -> dict[str, Any]:
    det_status = "PASS" if not reasons else "FAIL"
    vlm_handoff = build_vlm_handoff(
        det_status,
        metrics["baseline_status"],
        raw_diff,
        thresholds,
    )
    return {
        "target": item.target,
        "resolution": item.resolution,
        "image_path": str(item.image_path),
        "baseline_path": str(baseline_path) if baseline_path and baseline_exists else None,
        "status": det_status,
        "deterministic": {
            "status": det_status,
            "reasons": reasons,
            "metrics": metrics,
        },
        "vlm_handoff": vlm_handoff,
    }


def write_json_atomic(output_path: Path, payload: dict[str, Any]) -> None:
    output_path.parent.mkdir(parents=True, exist_ok=True)
    serialized = json.dumps(payload, ensure_ascii=False, indent=2) + "\n"
    fd, tmp_name = tempfile.mkstemp(
        prefix=".check-ui-captures-", suffix=".tmp", dir=str(output_path.parent)
    )
    try:
        with os.fdopen(fd, "w", encoding="utf-8") as handle:
            handle.write(serialized)
        os.replace(tmp_name, output_path)
    except BaseException:
        if os.path.exists(tmp_name):
            os.unlink(tmp_name)
        raise


def build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(
        prog="check-ui-captures.py",
        description=(
            "UI キャプチャ画像の第 1 段決定論的検査を実行し、後段 VLM 検査向けの JSON 境界を出力する。"
            "--capture-dir と --target と --resolution をすべて指定した場合は期待マトリクスとして欠落も FAIL 扱いとする。"
        ),
    )
    parser.add_argument(
        "paths",
        nargs="*",
        help="検査対象の PNG ファイルまたはディレクトリ（複数指定可）",
    )
    parser.add_argument(
        "--capture-dir",
        help="UI キャプチャ出力ルートディレクトリ（<dir>/<Target>/<WxH>.png 構造）",
    )
    parser.add_argument(
        "-t",
        "--target",
        action="append",
        help="--capture-dir 配下の対象画面名フィルタ（カンマ区切り・複数回指定可）",
    )
    parser.add_argument(
        "-r",
        "--resolution",
        action="append",
        help="--capture-dir 配下の解像度フィルタ（WxH 形式・カンマ区切り・複数回指定可）",
    )
    parser.add_argument(
        "--expected-resolution",
        help="期待解像度を明示指定する（WxH 形式、省略時はファイル名 <WxH>.png から推測）",
    )
    parser.add_argument(
        "--baseline-dir",
        help="基準画像ルートディレクトリ（<dir>/<Target>/<WxH>.png）",
    )
    parser.add_argument(
        "--format",
        choices=("text", "json"),
        default="text",
        help="標準出力の表示形式（既定: text）",
    )
    parser.add_argument(
        "--json-out",
        "--report",
        dest="json_out",
        help="後段 VLM 検査向けの構造化 JSON レポート出力先パス",
    )
    parser.add_argument(
        "--preflight-only",
        action="store_true",
        help="画像比較を行わず、入力正規化と出力先・基準の実体分離検査のみを実行する",
    )
    parser.add_argument(
        "--write-baseline-manifest",
        help="基準ディレクトリのスナップショット（相対名・存在・実体ID・SHA-256）を保存する JSON パス",
    )
    parser.add_argument(
        "--baseline-manifest",
        help="事前記録した基準マニフェスト JSON と基準ディレクトリの不変性を照合する",
    )
    parser.add_argument(
        "--publish-from",
        help="隔離ステージディレクトリから出力先へ再検査・原子的 rename 公開・基準不変性照合を実行する",
    )
    parser.add_argument(
        "--black-max-luma",
        type=int,
        default=DEFAULT_BLACK_MAX_LUMA,
        help=f"真っ黒判定の最大輝度上限 0..255（既定: {DEFAULT_BLACK_MAX_LUMA}）",
    )
    parser.add_argument(
        "--white-min-luma",
        type=int,
        default=DEFAULT_WHITE_MIN_LUMA,
        help=f"真っ白判定の最小輝度下限 0..255（既定: {DEFAULT_WHITE_MIN_LUMA}）",
    )
    parser.add_argument(
        "--uniform-min-stddev",
        type=float,
        default=DEFAULT_UNIFORM_MIN_STDDEV,
        help=f"単色判定の輝度標準偏差下限（既定: {DEFAULT_UNIFORM_MIN_STDDEV}）",
    )
    parser.add_argument(
        "--dominant-color-max-ratio",
        type=float,
        default=DEFAULT_DOMINANT_COLOR_MAX_RATIO,
        help=f"単一色占有率の上限 0..1（既定: {DEFAULT_DOMINANT_COLOR_MAX_RATIO}）",
    )
    parser.add_argument(
        "--pixel-tolerance",
        type=int,
        default=DEFAULT_PIXEL_CHANNEL_TOLERANCE,
        help=f"基準画像比較時のチャンネル許容差 0..255（既定: {DEFAULT_PIXEL_CHANNEL_TOLERANCE}）",
    )
    parser.add_argument(
        "--max-diff-ratio",
        type=float,
        default=DEFAULT_MAX_DIFF_RATIO,
        help=f"基準画像とのピクセル差分率 FAIL 上限 0..1（既定: {DEFAULT_MAX_DIFF_RATIO}）",
    )
    parser.add_argument(
        "--vlm-diff-threshold",
        type=float,
        default=DEFAULT_VLM_DIFF_THRESHOLD,
        help=f"後段 VLM 検査対象へ回す差分率下限 0..1（既定: {DEFAULT_VLM_DIFF_THRESHOLD}）",
    )
    return parser


def validate_thresholds(args: argparse.Namespace) -> tuple[Thresholds | None, str | None]:
    if not (0 <= args.black_max_luma <= 255):
        return None, "--black-max-luma は 0〜255 の整数で指定する"
    if not (0 <= args.white_min_luma <= 255):
        return None, "--white-min-luma は 0〜255 の整数で指定する"
    if args.black_max_luma >= args.white_min_luma:
        return None, "--black-max-luma は --white-min-luma より小さく指定する"
    if not math.isfinite(args.uniform_min_stddev) or args.uniform_min_stddev < 0.0:
        return None, "--uniform-min-stddev は 0 以上の有限数で指定する"
    if (
        not math.isfinite(args.dominant_color_max_ratio)
        or not (0.0 < args.dominant_color_max_ratio <= 1.0)
    ):
        return None, "--dominant-color-max-ratio は (0, 1] の有限数で指定する"
    if not (0 <= args.pixel_tolerance <= 255):
        return None, "--pixel-tolerance は 0〜255 の整数で指定する"
    if not math.isfinite(args.max_diff_ratio) or not (0.0 <= args.max_diff_ratio <= 1.0):
        return None, "--max-diff-ratio は 0〜1 の有限数で指定する"
    if not math.isfinite(args.vlm_diff_threshold) or not (0.0 <= args.vlm_diff_threshold <= 1.0):
        return None, "--vlm-diff-threshold は 0〜1 の有限数で指定する"
    if args.vlm_diff_threshold > args.max_diff_ratio:
        return None, "--vlm-diff-threshold は --max-diff-ratio 以下で指定する"
    return (
        Thresholds(
            black_max_luma=args.black_max_luma,
            white_min_luma=args.white_min_luma,
            uniform_min_stddev=args.uniform_min_stddev,
            dominant_color_max_ratio=args.dominant_color_max_ratio,
            pixel_channel_tolerance=args.pixel_tolerance,
            max_diff_ratio=args.max_diff_ratio,
            vlm_diff_threshold=args.vlm_diff_threshold,
        ),
        None,
    )


def format_text_report(report: dict[str, Any]) -> tuple[str, str]:
    stdout_lines: list[str] = []
    stderr_lines: list[str] = []
    summary = report["summary"]

    for entry in report["results"]:
        label = (
            f"{entry['target']} ({entry['resolution']})"
            if entry["resolution"]
            else entry["image_path"]
        )
        handoff = entry["vlm_handoff"]
        if entry["status"] == "PASS":
            diff_ratio = entry["deterministic"]["metrics"]["diff_ratio"]
            diff_note = f" diff={diff_ratio:.6f}" if diff_ratio is not None else ""
            vlm_state = "PENDING" if handoff["needs_vlm"] else "SKIPPED"
            vlm_note = f" vlm={vlm_state}({handoff['trigger']})"
            stdout_lines.append(f"PASS: {label}{diff_note}{vlm_note}")
        else:
            for reason in entry["deterministic"]["reasons"]:
                stderr_lines.append(
                    f"FAIL: {label} [{reason['code']}] {reason['message']}"
                )

    if report["overall_status"] == "PASS":
        stdout_lines.append(
            f"check-ui-captures: OK ({summary['passed']}/{summary['total']} 件通過, VLM 候補 {summary['vlm_candidates']} 件)"
        )
    else:
        stderr_lines.append(
            f"check-ui-captures: FAIL ({summary['failed']}/{summary['total']} 件失敗, VLM 候補 {summary['vlm_candidates']} 件)"
        )
    return "\n".join(stdout_lines), "\n".join(stderr_lines)


def main(argv: list[str]) -> int:
    parser = build_parser()
    args = parser.parse_args(argv)

    if args.preflight_only and args.publish_from is not None:
        print(
            "check-ui-captures: --preflight-only と --publish-from は同時に指定できない",
            file=sys.stderr,
        )
        return EXIT_ARG_ERROR

    thresholds, err = validate_thresholds(args)
    if err is not None or thresholds is None:
        print(f"check-ui-captures: {err}", file=sys.stderr)
        return EXIT_ARG_ERROR

    explicit_resolution: tuple[int, int] | None = None
    if args.expected_resolution is not None:
        explicit_resolution = parse_resolution(args.expected_resolution)
        if explicit_resolution is None:
            print(
                f"check-ui-captures: --expected-resolution の形式が不正: {args.expected_resolution}",
                file=sys.stderr,
            )
            return EXIT_ARG_ERROR

    targets_filter, parsed_resolutions, arg_err = validate_target_and_resolution_args(
        args.target,
        args.resolution,
    )
    if arg_err is not None:
        print(f"check-ui-captures: {arg_err}", file=sys.stderr)
        return EXIT_ARG_ERROR

    if not args.paths and args.capture_dir is None:
        print(
            "check-ui-captures: 検査対象のパスまたは --capture-dir を指定する",
            file=sys.stderr,
        )
        return EXIT_ARG_ERROR

    baseline_dir: Path | None = None
    if args.baseline_dir is not None:
        try:
            baseline_info = resolve_path_strict(Path(args.baseline_dir), label="--baseline-dir")
        except ValueError as exc:
            print(f"check-ui-captures: {exc}", file=sys.stderr)
            return EXIT_ARG_ERROR
        if not baseline_info.exists or not baseline_info.is_dir:
            print(
                f"check-ui-captures: --baseline-dir が存在しないかディレクトリではない: {args.baseline_dir}",
                file=sys.stderr,
            )
            return EXIT_ARG_ERROR
        baseline_dir = baseline_info.canonical_path

    if args.write_baseline_manifest is not None and baseline_dir is None:
        print(
            "check-ui-captures: --write-baseline-manifest には --baseline-dir の指定が必要",
            file=sys.stderr,
        )
        return EXIT_ARG_ERROR

    if args.baseline_manifest is not None and baseline_dir is None:
        print(
            "check-ui-captures: --baseline-manifest には --baseline-dir の指定が必要",
            file=sys.stderr,
        )
        return EXIT_ARG_ERROR

    # 読取・公開・レポート作成の前に必ず実体分離検査を実行する
    sep_err, sep_code = validate_entity_separation(
        capture_dir=args.capture_dir,
        positional_paths=args.paths,
        targets_filter=targets_filter,
        parsed_resolutions=parsed_resolutions,
        baseline_dir=args.baseline_dir,
        json_out=args.json_out,
        write_baseline_manifest=args.write_baseline_manifest,
    )
    if sep_err is not None:
        print(f"check-ui-captures: {sep_err}", file=sys.stderr)
        return sep_code

    if args.preflight_only:
        if baseline_dir is not None and args.baseline_manifest is not None:
            try:
                expected_manifest = load_baseline_manifest(Path(args.baseline_manifest))
            except ValueError as exc:
                print(f"check-ui-captures: {exc}", file=sys.stderr)
                return EXIT_ARG_ERROR
            diffs = verify_baseline_snapshot(expected_manifest, baseline_dir)
            if diffs:
                print(
                    f"check-ui-captures: 基準不変性検証に失敗: {'; '.join(diffs[:5])}",
                    file=sys.stderr,
                )
                return EXIT_FAIL

        if args.write_baseline_manifest is not None and baseline_dir is not None:
            try:
                anchor = (
                    capture_output_anchor(Path(args.capture_dir), targets_filter)
                    if args.capture_dir is not None
                    else None
                )
                snapshot = capture_baseline_snapshot(baseline_dir, capture_anchor=anchor)
                write_json_atomic(Path(args.write_baseline_manifest).resolve(), snapshot)
            except (ValueError, OSError) as exc:
                print(
                    f"check-ui-captures: 基準マニフェストの保存に失敗: {exc}",
                    file=sys.stderr,
                )
                return EXIT_ENV_ERROR

        preflight_payload = {
            "schema_version": SCHEMA_VERSION,
            "stage": "preflight",
            "overall_status": "PASS",
            "capture_dir": str(resolve_path_strict(Path(args.capture_dir), "--capture-dir").canonical_path)
            if args.capture_dir is not None
            else None,
            "baseline_dir": str(baseline_dir) if baseline_dir is not None else None,
            "targets": targets_filter,
            "resolutions": [r for r, _ in parsed_resolutions],
        }
        if args.format == "json":
            print(json.dumps(preflight_payload, ensure_ascii=False, indent=2))
        else:
            print("check-ui-captures: preflight OK")
        return EXIT_OK

    if args.publish_from is not None:
        if args.capture_dir is None:
            print(
                "check-ui-captures: --publish-from には --capture-dir の指定が必要",
                file=sys.stderr,
            )
            return EXIT_ARG_ERROR
        pub_err, pub_code = publish_from_stage(
            stage_dir=Path(args.publish_from),
            capture_dir=Path(args.capture_dir),
            targets=targets_filter,
            parsed_resolutions=parsed_resolutions,
            baseline_dir=baseline_dir,
            baseline_manifest_path=(
                Path(args.baseline_manifest) if args.baseline_manifest is not None else None
            ),
            json_out=args.json_out,
        )
        if pub_err is not None:
            print(f"check-ui-captures: {pub_err}", file=sys.stderr)
            return pub_code
        return EXIT_OK

    # 通常比較モード: 比較前の基準スナップショット検証 / 取得
    baseline_snapshot: dict[str, Any] | None = None
    if baseline_dir is not None:
        if args.baseline_manifest is not None:
            try:
                baseline_snapshot = load_baseline_manifest(Path(args.baseline_manifest))
            except ValueError as exc:
                print(f"check-ui-captures: {exc}", file=sys.stderr)
                return EXIT_ARG_ERROR
            pre_diffs = verify_baseline_snapshot(baseline_snapshot, baseline_dir)
            if pre_diffs:
                print(
                    f"check-ui-captures: 比較前の基準不変性検証に失敗: {'; '.join(pre_diffs[:5])}",
                    file=sys.stderr,
                )
                return EXIT_FAIL
        else:
            try:
                baseline_snapshot = capture_baseline_snapshot(baseline_dir)
            except ValueError as exc:
                print(f"check-ui-captures: {exc}", file=sys.stderr)
                return EXIT_ARG_ERROR

    resolutions_filter = [r for r, _ in parsed_resolutions]
    capture_targets, collect_err, collect_code = collect_targets(
        args.paths,
        args.capture_dir,
        targets_filter,
        resolutions_filter,
        explicit_resolution,
    )
    if collect_err is not None:
        print(f"check-ui-captures: {collect_err}", file=sys.stderr)
        return collect_code

    try:
        pil_modules = load_pillow()
    except RuntimeError as exc:
        print(f"check-ui-captures: {exc}", file=sys.stderr)
        return EXIT_ENV_ERROR

    results = [
        evaluate_capture(item, baseline_dir, thresholds, pil_modules)
        for item in capture_targets
    ]
    passed = sum(1 for r in results if r["status"] == "PASS")
    failed = len(results) - passed
    vlm_candidates = sum(1 for r in results if r["vlm_handoff"]["needs_vlm"])

    report: dict[str, Any] = {
        "schema_version": SCHEMA_VERSION,
        "stage": STAGE_NAME,
        "overall_status": "PASS" if failed == 0 else "FAIL",
        "capture_dir": str(Path(args.capture_dir).resolve()) if args.capture_dir is not None else None,
        "baseline_dir": str(baseline_dir) if baseline_dir is not None else None,
        "summary": {
            "total": len(results),
            "passed": passed,
            "failed": failed,
            "vlm_candidates": vlm_candidates,
        },
        "thresholds": thresholds.to_dict(),
        "results": results,
    }

    if args.json_out is not None:
        try:
            write_json_atomic(Path(args.json_out).resolve(), report)
        except OSError as exc:
            print(
                f"check-ui-captures: JSON レポートの書き込みに失敗: {exc}",
                file=sys.stderr,
            )
            return EXIT_ENV_ERROR

    if args.write_baseline_manifest is not None and baseline_dir is not None and baseline_snapshot is not None:
        try:
            write_json_atomic(Path(args.write_baseline_manifest).resolve(), baseline_snapshot)
        except OSError as exc:
            print(
                f"check-ui-captures: 基準マニフェストの保存に失敗: {exc}",
                file=sys.stderr,
            )
            return EXIT_ENV_ERROR

    # 比較・レポート出力後の基準不変性検証
    if baseline_dir is not None and baseline_snapshot is not None:
        post_diffs = verify_baseline_snapshot(baseline_snapshot, baseline_dir)
        if post_diffs:
            print(
                f"check-ui-captures: 比較後の基準不変性検証に失敗: {'; '.join(post_diffs[:5])}",
                file=sys.stderr,
            )
            return EXIT_FAIL

    if args.format == "json":
        print(json.dumps(report, ensure_ascii=False, indent=2))
    else:
        stdout_text, stderr_text = format_text_report(report)
        if stdout_text:
            print(stdout_text)
        if stderr_text:
            print(stderr_text, file=sys.stderr)

    return EXIT_OK if failed == 0 else EXIT_FAIL


if __name__ == "__main__":
    raise SystemExit(main(sys.argv[1:]))
