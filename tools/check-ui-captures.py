#!/usr/bin/env python3
"""UI キャプチャ画像の第 1 段（決定論的）検査ツール。

UnityKits の UI キャプチャ出力（<output_dir>/<Target>/<WxH>.png）を対象に、
破損・空ファイル・解像度不一致・完全透明・真っ黒・真っ白・単色・基準画像との
ピクセル差分率を決定論的に検査し、後段の VLM 検査へ引き渡すための構造化 JSON 境界を出力する。

契約メモ:
- 公開（--publish-from）はディレクトリ全体の一括世代交代ではなく、各 PNG の
  ファイル単位の原子的置換（同一親 dir_fd 内での一時ファイル作成・fsync・os.replace）である。
  途中の入出力失敗時は配置済みファイルが残り得る。
- 基準画像欠落（baseline_status="missing"）は第 1 段決定論的検査では FAIL とせず
  vlm_handoff.needs_vlm=true / trigger="initial_capture"（初回撮影扱い）として PASS する。
  呼び出し側は必ず JSON レポートの vlm_handoff.needs_vlm（および summary.vlm_candidates）を
  消費して後段 VLM 検査または初回基準承認を実施する契約である。
"""

from __future__ import annotations

import argparse
import hashlib
import json
import math
import os
import re
import secrets
import shutil
import stat as stat_mod
import sys
from dataclasses import dataclass
from pathlib import Path
from typing import Any

_SUPPORTS_DIR_FD = (
    hasattr(os, "O_DIRECTORY")
    and hasattr(os, "O_NOFOLLOW")
    and os.open in os.supports_dir_fd
    and os.rename in os.supports_dir_fd
    and os.unlink in os.supports_dir_fd
    and os.mkdir in os.supports_dir_fd
    and os.stat in os.supports_dir_fd
)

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
    ancestor_dev_ino: tuple[int, int]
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
        try:
            anc_st = os.stat(current)
        except OSError as exc:
            raise ValueError(
                f"{label} の既存祖先の実体情報を取得できない: {current} ({exc})"
            ) from exc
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
            ancestor_dev_ino=(anc_st.st_dev, anc_st.st_ino),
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
        ancestor_dev_ino=(st.st_dev, st.st_ino),
        parts_folded=tuple(p.casefold() for p in current.parts),
    )


def collect_ancestor_dev_inos(path: Path) -> set[tuple[int, int]]:
    """既存パスおよびその全祖先ディレクトリの (st_dev, st_ino) 集合を返す。"""
    result: set[tuple[int, int]] = set()
    current = path
    while True:
        st = os.stat(current)
        dev_ino = (st.st_dev, st.st_ino)
        if dev_ino in result:
            break
        result.add(dev_ino)
        parent = current.parent
        if parent == current:
            break
        current = parent
    return result


def _raise_walk_error(exc: OSError) -> None:
    raise exc


def _iter_tree_with_symlinks(
    root_path: Path,
    root_dev_ino: tuple[int, int],
    label_dir: str,
    label_file: str,
) -> list[tuple[Path, str, str, bool, ResolvedPathInfo]]:
    """os.walk(onerror=_raise_walk_error) でディレクトリ木を走査する。

    ディレクトリ symlink も循環検出付きで再帰走査し、resolve_baseline_path が到達し得る
    配下の全ディレクトリ・ファイルを漏れなく返す。
    """
    results: list[tuple[Path, str, str, bool, ResolvedPathInfo]] = []

    def _walk_subtree(
        walk_root: Path,
        rel_prefix: str,
        active_ancestors: set[tuple[int, int]],
    ) -> None:
        for dirpath, dirnames, filenames in os.walk(
            walk_root, followlinks=False, onerror=_raise_walk_error
        ):
            dirnames.sort()
            filenames.sort()
            current_dir = Path(dirpath)
            cur_rel = current_dir.relative_to(walk_root)
            if cur_rel == Path("."):
                cur_prefix = rel_prefix
            else:
                cur_rel_posix = cur_rel.as_posix()
                cur_prefix = f"{rel_prefix}/{cur_rel_posix}" if rel_prefix else cur_rel_posix

            branch_ancestors = set(active_ancestors)
            if cur_rel != Path("."):
                probe = walk_root
                for part in cur_rel.parts:
                    probe = probe / part
                    st = os.stat(probe)
                    branch_ancestors.add((st.st_dev, st.st_ino))

            for name in dirnames:
                full = current_dir / name
                is_link = os.path.islink(full)
                info = resolve_path_strict(full, label=label_dir)
                if info.dev_ino is None:
                    raise ValueError(f"{label_dir}の実体 ID を取得できない: {full}")
                rel = f"{cur_prefix}/{name}" if cur_prefix else name
                results.append((full, rel, "dir", is_link, info))
                if is_link:
                    if info.dev_ino in branch_ancestors:
                        raise ValueError(
                            f"{label_dir}に循環 symlink が含まれている: {full} -> {info.canonical_path}"
                        )
                    _walk_subtree(
                        info.canonical_path,
                        rel,
                        branch_ancestors | {info.dev_ino},
                    )

            for name in filenames:
                full = current_dir / name
                is_link = os.path.islink(full)
                info = resolve_path_strict(full, label=label_file)
                if info.dev_ino is None:
                    raise ValueError(f"{label_file}の実体 ID を取得できない: {full}")
                rel = f"{cur_prefix}/{name}" if cur_prefix else name
                results.append((full, rel, "file", is_link, info))

    _walk_subtree(root_path, "", {root_dev_ino})
    return results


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
    if not root_info.exists or not root_info.is_dir or root_info.dev_ino is None:
        raise ValueError(f"--baseline-dir が存在しないかディレクトリではない: {baseline_dir}")

    entries: list[ResolvedPathInfo] = [root_info]
    for _, _, _, _, info in _iter_tree_with_symlinks(
        root_info.canonical_path,
        root_info.dev_ino,
        label_dir="基準ディレクトリ配下",
        label_file="基準ファイル",
    ):
        entries.append(info)
    return root_info, entries


def capture_dir_anchor(dir_path: Path, label: str) -> dict[str, Any]:
    info = resolve_path_strict(dir_path, label=label)
    if info.exists and not info.is_dir:
        raise ValueError(f"{label} がディレクトリではない: {dir_path}")
    return {
        "canonical_path": str(info.canonical_path),
        "existing_ancestor": str(info.existing_ancestor),
        "ancestor_dev": info.ancestor_dev_ino[0],
        "ancestor_ino": info.ancestor_dev_ino[1],
        "tail_parts": list(info.tail_parts),
        "exists": info.exists,
        "is_symlink": info.is_symlink,
        "dev": info.dev_ino[0] if info.dev_ino else None,
        "ino": info.dev_ino[1] if info.dev_ino else None,
    }


def _verify_dir_anchor(
    expected_anchor: dict[str, Any], dir_path: Path, label: str
) -> list[str]:
    errors: list[str] = []
    try:
        current = capture_dir_anchor(dir_path, label=label)
    except (ValueError, OSError) as exc:
        return [f"{label}の再解決に失敗: {exc}"]

    if current["canonical_path"] != expected_anchor.get("canonical_path"):
        errors.append(
            f"{label}の実体パスが事前検査から変化した: "
            f"expected={expected_anchor.get('canonical_path')} actual={current['canonical_path']}"
        )
    if expected_anchor.get("exists"):
        if (current["dev"], current["ino"]) != (
            expected_anchor.get("dev"),
            expected_anchor.get("ino"),
        ):
            errors.append(f"{label}の inode が事前検査から差し替わった")
        if current["is_symlink"] != expected_anchor.get("is_symlink"):
            errors.append(f"{label}の symlink 状態が事前検査から変化した")
    else:
        if current["existing_ancestor"] == expected_anchor.get("existing_ancestor"):
            if (current["ancestor_dev"], current["ancestor_ino"]) != (
                expected_anchor.get("ancestor_dev"),
                expected_anchor.get("ancestor_ino"),
            ):
                errors.append(f"{label}の親ディレクトリの inode が事前検査から差し替わった")
        else:
            # 未作成だった階層が作成済みになった場合も、元の既存祖先 inode と symlink 状態を確認する
            try:
                anc_st = os.stat(expected_anchor["existing_ancestor"])
                if (anc_st.st_dev, anc_st.st_ino) != (
                    expected_anchor.get("ancestor_dev"),
                    expected_anchor.get("ancestor_ino"),
                ):
                    errors.append(f"{label}の既存祖先ディレクトリの inode が事前検査から差し替わった")
            except OSError as exc:
                errors.append(f"{label}の既存祖先ディレクトリの確認に失敗: {exc}")
        if current["is_symlink"] and not expected_anchor.get("is_symlink"):
            errors.append(f"{label}が symlink に差し替わった")
    return errors


def capture_output_anchor(
    capture_dir: Path,
    targets: list[str],
    json_out: Path | None = None,
    write_baseline_manifest: Path | None = None,
) -> dict[str, Any]:
    root_anchor = capture_dir_anchor(capture_dir, label="--capture-dir")
    target_anchors: dict[str, dict[str, Any]] = {}
    for target in targets:
        target_anchors[target] = capture_dir_anchor(
            capture_dir / target, label=f"出力先ターゲット({target})"
        )
    result: dict[str, Any] = {
        **root_anchor,
        "targets": target_anchors,
    }
    if json_out is not None:
        result["report_parent"] = capture_dir_anchor(
            json_out.parent, label="JSON レポート親ディレクトリ"
        )
    if write_baseline_manifest is not None:
        result["manifest_parent"] = capture_dir_anchor(
            write_baseline_manifest.parent, label="基準マニフェスト親ディレクトリ"
        )
    return result


def verify_output_anchor(
    expected_anchor: dict[str, Any],
    capture_dir: Path,
    targets: list[str],
    json_out: Path | None = None,
    write_baseline_manifest: Path | None = None,
) -> list[str]:
    errors = _verify_dir_anchor(expected_anchor, capture_dir, label="出力先ディレクトリ")

    expected_targets = expected_anchor.get("targets", {})
    for target in targets:
        exp_t = expected_targets.get(target)
        if exp_t is None:
            continue
        errors.extend(
            _verify_dir_anchor(
                exp_t, capture_dir / target, label=f"出力先ターゲット({target})"
            )
        )

    if json_out is not None and "report_parent" in expected_anchor:
        errors.extend(
            _verify_dir_anchor(
                expected_anchor["report_parent"],
                json_out.parent,
                label="JSON レポート親ディレクトリ",
            )
        )

    if write_baseline_manifest is not None and "manifest_parent" in expected_anchor:
        errors.extend(
            _verify_dir_anchor(
                expected_anchor["manifest_parent"],
                write_baseline_manifest.parent,
                label="基準マニフェスト親ディレクトリ",
            )
        )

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
    for _, rel, kind, is_link, info in _iter_tree_with_symlinks(
        root_path,
        root_info.dev_ino,
        label_dir="基準ディレクトリ配下",
        label_file="基準ファイル",
    ):
        assert info.dev_ino is not None
        if kind == "dir":
            entries.append(
                {
                    "rel_path": rel,
                    "kind": "dir",
                    "exists": True,
                    "is_symlink": is_link,
                    "dev": info.dev_ino[0],
                    "ino": info.dev_ino[1],
                }
            )
        else:
            st = os.stat(info.canonical_path)
            entries.append(
                {
                    "rel_path": rel,
                    "kind": "file",
                    "exists": True,
                    "is_symlink": is_link,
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
    except (ValueError, OSError) as exc:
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
    for dirpath, dirnames, filenames in os.walk(
        root_info.canonical_path, followlinks=False, onerror=_raise_walk_error
    ):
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


def _same_entity_or_target(a: ResolvedPathInfo, b: ResolvedPathInfo) -> bool:
    """2 つの出力先が同一ファイル実体または同一作成先を指しているかを判定する。"""
    if a.parts_folded == b.parts_folded:
        return True
    if a.dev_ino is not None and b.dev_ino is not None and a.dev_ino == b.dev_ino:
        return True
    if (
        a.ancestor_dev_ino == b.ancestor_dev_ino
        and tuple(p.casefold() for p in a.tail_parts)
        == tuple(p.casefold() for p in b.tail_parts)
    ):
        return True
    return False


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
    planned_png_entries: list[ResolvedPathInfo] = []
    capture_file_entries: list[ResolvedPathInfo] = []
    capture_dir_entries: list[ResolvedPathInfo] = []

    try:
        if capture_dir is not None:
            cap_path = Path(capture_dir)
            cap_info = resolve_path_strict(cap_path, label="--capture-dir")
            if cap_info.exists and not cap_info.is_dir:
                return f"--capture-dir がディレクトリではない: {capture_dir}", EXIT_ARG_ERROR
            output_entries.append(cap_info)
            capture_dir_entries.append(cap_info)

            for target_name in targets_filter:
                t_dir = cap_path / target_name
                t_info = resolve_path_strict(t_dir, label=f"出力先ターゲット({target_name})")
                if t_info.exists and not t_info.is_dir:
                    return f"出力先ターゲットがディレクトリではない: {t_dir}", EXIT_ARG_ERROR
                output_entries.append(t_info)
                capture_dir_entries.append(t_info)
                for res_str, _ in parsed_resolutions:
                    png_path = t_dir / f"{res_str}.png"
                    png_info = resolve_path_strict(
                        png_path, label=f"出力予定 PNG({target_name}/{res_str}.png)"
                    )
                    if png_info.exists and png_info.is_dir:
                        return f"出力予定 PNG パスがディレクトリである: {png_path}", EXIT_ARG_ERROR
                    output_entries.append(png_info)
                    planned_png_entries.append(png_info)
                    capture_file_entries.append(png_info)

            existing_cap_infos = _collect_existing_png_infos(cap_path, "--capture-dir")
            output_entries.extend(existing_cap_infos)
            for info in existing_cap_infos:
                if not info.is_dir:
                    capture_file_entries.append(info)

        for raw_pos in positional_paths:
            pos_path = Path(raw_pos)
            pos_info = resolve_path_strict(pos_path, label=f"指定パス({raw_pos})")
            output_entries.append(pos_info)
            if pos_info.exists and pos_info.is_dir:
                pos_existing = _collect_existing_png_infos(
                    pos_path, f"指定ディレクトリ({raw_pos})"
                )
                output_entries.extend(pos_existing)
                for info in pos_existing:
                    if not info.is_dir:
                        capture_file_entries.append(info)
            else:
                capture_file_entries.append(pos_info)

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
            if report_parent_info.exists and not report_parent_info.is_dir:
                return (
                    f"JSON レポート親ディレクトリがディレクトリではない: {report_path.parent}",
                    EXIT_ARG_ERROR,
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
            if manifest_parent_info.exists and not manifest_parent_info.is_dir:
                return (
                    f"基準マニフェスト親ディレクトリがディレクトリではない: {manifest_path.parent}",
                    EXIT_ARG_ERROR,
                )
            output_entries.append(manifest_out_info)

        # 基準の有無にかかわらず出力同士（撮影 PNG・JSON レポート・マニフェスト）の同一実体衝突を検査する
        for idx, left in enumerate(planned_png_entries):
            for right in planned_png_entries[idx + 1 :]:
                if _same_entity_or_target(left, right):
                    return (
                        f"出力予定 PNG 同士が同一実体を指している: "
                        f"{left.label}={left.raw_path} <-> {right.label}={right.raw_path}",
                        EXIT_ARG_ERROR,
                    )

        if report_info is not None and manifest_out_info is not None:
            if _same_entity_or_target(report_info, manifest_out_info):
                return (
                    f"JSON レポート出力先と基準マニフェスト出力先が衝突している: "
                    f"{report_info.raw_path} <-> {manifest_out_info.raw_path}",
                    EXIT_ARG_ERROR,
                )

        for aux_info in (report_info, manifest_out_info):
            if aux_info is None:
                continue
            for cap_file in capture_file_entries:
                if _same_entity_or_target(aux_info, cap_file):
                    return (
                        f"{aux_info.label}と撮影出力が同一実体を指している: "
                        f"{aux_info.raw_path} <-> {cap_file.label}={cap_file.raw_path}",
                        EXIT_ARG_ERROR,
                    )
            for cap_dir_info in capture_dir_entries:
                if _same_entity_or_target(aux_info, cap_dir_info):
                    return (
                        f"{aux_info.label}が出力ディレクトリと衝突している: "
                        f"{aux_info.raw_path} <-> {cap_dir_info.label}={cap_dir_info.raw_path}",
                        EXIT_ARG_ERROR,
                    )

        if baseline_dir is None:
            return None, EXIT_OK

        base_root_info, baseline_entries = collect_baseline_inventory(Path(baseline_dir))
        baseline_dev_inos: dict[tuple[int, int], ResolvedPathInfo] = {}
        for base_info in baseline_entries:
            if base_info.dev_ino is not None and base_info.dev_ino not in baseline_dev_inos:
                baseline_dev_inos[base_info.dev_ino] = base_info
        base_root_ancestor_dev_inos = collect_ancestor_dev_inos(base_root_info.canonical_path)
    except ValueError as exc:
        return str(exc), EXIT_ARG_ERROR
    except OSError as exc:
        return f"実体分離検査のファイル参照に失敗: {exc}", EXIT_ENV_ERROR

    # 出力先群 × 基準ディレクトリ・基準全件 の直積で衝突を検査する
    try:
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

            # 未作成出力先を含む全出力先の既存祖先実体（dev/ino）を検査し、bind mount / firmlink 迂回を防ぐ
            out_ancestors = collect_ancestor_dev_inos(out_info.existing_ancestor)
            for anc_dev_ino in out_ancestors:
                matched_base = baseline_dev_inos.get(anc_dev_ino)
                if matched_base is not None:
                    return (
                        f"出力先の既存祖先が基準実体（bind mount/firmlink 含む）と衝突している: "
                        f"{out_info.label}={out_info.raw_path} (ancestor={out_info.existing_ancestor}) <-> "
                        f"{matched_base.label}={matched_base.canonical_path}",
                        EXIT_ARG_ERROR,
                    )

            if (
                out_info.exists
                and out_info.is_dir
                and out_info.dev_ino is not None
                and out_info.dev_ino in base_root_ancestor_dev_inos
            ):
                return (
                    f"出力先ディレクトリが基準ディレクトリの祖先実体（bind mount/firmlink 含む）と衝突している: "
                    f"{out_info.label}={out_info.raw_path} <-> "
                    f"{base_root_info.label}={base_root_info.canonical_path}",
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
            parent_ancestors = collect_ancestor_dev_inos(parent_info.existing_ancestor)
            for anc_dev_ino in parent_ancestors:
                matched_base = baseline_dev_inos.get(anc_dev_ino)
                if matched_base is not None:
                    return (
                        f"{parent_info.label} の既存祖先が基準実体（bind mount/firmlink 含む）と衝突している: "
                        f"{parent_info.raw_path} (ancestor={parent_info.existing_ancestor}) <-> "
                        f"{matched_base.label}={matched_base.canonical_path}",
                        EXIT_ARG_ERROR,
                    )
    except OSError as exc:
        return f"実体分離検査のファイル参照に失敗: {exc}", EXIT_ENV_ERROR

    return None, EXIT_OK


def _open_anchored_dir_fd(
    target_dir: Path,
    expected_anchor: dict[str, Any] | None,
    baseline_dev_inos: set[tuple[int, int]] | None,
    label: str,
) -> tuple[int, tuple[int, int]]:
    """出力先親ディレクトリを事前確認した実体（anchor の dev/ino）へ dir_fd で固定して開く。

    dir_fd による固定（O_DIRECTORY / O_NOFOLLOW / dir_fd 付き open・mkdir・replace）が
    利用できない環境では、安全境界を黙って弱めず書込前に中止する。
    """
    if not _SUPPORTS_DIR_FD:
        raise OSError(
            f"この実行環境では dir_fd による{label}の実体固定をサポートしていないため書込を中止する"
        )

    anchor = (
        expected_anchor
        if expected_anchor is not None
        else capture_dir_anchor(target_dir, label=label)
    )
    live_info = resolve_path_strict(target_dir, label=label)
    if str(live_info.canonical_path) != anchor["canonical_path"]:
        raise ValueError(
            f"{label}の実体パスが事前検査から変化した: "
            f"expected={anchor['canonical_path']} actual={live_info.canonical_path}"
        )
    if live_info.is_symlink != anchor.get("is_symlink", False):
        raise ValueError(f"{label}の symlink 状態が事前検査から変化した: {target_dir}")

    existing_ancestor = Path(anchor["existing_ancestor"])
    expected_anc_dev_ino = (anchor["ancestor_dev"], anchor["ancestor_ino"])
    tail_parts = list(anchor.get("tail_parts", ()))

    anc_flags = os.O_RDONLY | os.O_DIRECTORY | getattr(os, "O_CLOEXEC", 0)
    try:
        cur_fd = os.open(str(existing_ancestor), anc_flags)
    except OSError as exc:
        raise ValueError(f"{label}の既存祖先を開けない: {existing_ancestor} ({exc})") from exc

    try:
        anc_st = os.fstat(cur_fd)
        actual_anc_dev_ino = (anc_st.st_dev, anc_st.st_ino)
        if actual_anc_dev_ino != expected_anc_dev_ino:
            raise ValueError(
                f"{label}の既存祖先ディレクトリが事前検査から差し替わった: "
                f"expected={expected_anc_dev_ino} actual={actual_anc_dev_ino}"
            )
        if baseline_dev_inos and actual_anc_dev_ino in baseline_dev_inos:
            raise ValueError(f"{label}の既存祖先ディレクトリが基準と衝突した: {existing_ancestor}")

        if anchor.get("exists"):
            expected_dev_ino = (anchor.get("dev"), anchor.get("ino"))
            if actual_anc_dev_ino != expected_dev_ino:
                raise ValueError(
                    f"{label}の実体 ID が事前検査から差し替わった: "
                    f"expected={expected_dev_ino} actual={actual_anc_dev_ino}"
                )
            if live_info.dev_ino != expected_dev_ino:
                raise ValueError(
                    f"{label}のパス解決先が事前検査から差し替わった: {target_dir}"
                )
            return cur_fd, actual_anc_dev_ino

        child_flags = os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW | getattr(os, "O_CLOEXEC", 0)
        for part in tail_parts:
            if not part or part in (".", "..") or "/" in part or "\\" in part:
                raise ValueError(f"{label}の末尾パス要素が不正: {part!r}")
            try:
                os.mkdir(part, dir_fd=cur_fd)
            except FileExistsError:
                pass
            except OSError as exc:
                raise ValueError(f"{label}の作成に失敗 ({part}): {exc}") from exc
            try:
                next_fd = os.open(part, child_flags, dir_fd=cur_fd)
            except OSError as exc:
                raise ValueError(
                    f"{label}の固定オープンに失敗（symlink 差替えまたは非ディレクトリ） ({part}): {exc}"
                ) from exc
            os.close(cur_fd)
            cur_fd = next_fd
            child_st = os.fstat(cur_fd)
            child_dev_ino = (child_st.st_dev, child_st.st_ino)
            if baseline_dev_inos and child_dev_ino in baseline_dev_inos:
                raise ValueError(f"{label}が基準ディレクトリと衝突した: {target_dir}")

        final_st = os.fstat(cur_fd)
        return cur_fd, (final_st.st_dev, final_st.st_ino)
    except BaseException:
        os.close(cur_fd)
        raise


def _write_and_replace_in_dir_fd(
    dir_fd: int,
    dst_name: str,
    write_fn: Any,
    prefix: str,
    baseline_dev_inos: set[tuple[int, int]] | None = None,
) -> None:
    """固定済み dir_fd 内で一時ファイルを作成・fsync し、dst_name へファイル単位で原子置換する。"""
    if not dst_name or dst_name in (".", "..") or "/" in dst_name or "\\" in dst_name:
        raise ValueError(f"出力ファイル名が不正: {dst_name!r}")

    try:
        dst_lstat = os.lstat(dst_name, dir_fd=dir_fd)
    except FileNotFoundError:
        dst_lstat = None
    if dst_lstat is not None:
        if stat_mod.S_ISDIR(dst_lstat.st_mode):
            raise ValueError(f"出力先がディレクトリである: {dst_name}")
        if baseline_dev_inos and (dst_lstat.st_dev, dst_lstat.st_ino) in baseline_dev_inos:
            raise ValueError(f"出力先が基準実体と衝突した: {dst_name}")

    tmp_name: str | None = None
    tmp_flags = (
        os.O_WRONLY
        | os.O_CREAT
        | os.O_EXCL
        | os.O_NOFOLLOW
        | getattr(os, "O_CLOEXEC", 0)
    )
    file_fd: int | None = None
    for _ in range(32):
        candidate = f"{prefix}{os.getpid()}-{secrets.token_hex(8)}.tmp"
        try:
            file_fd = os.open(candidate, tmp_flags, 0o600, dir_fd=dir_fd)
            tmp_name = candidate
            break
        except FileExistsError:
            continue
    if file_fd is None or tmp_name is None:
        raise OSError(f"一時ファイルの作成に失敗: {dst_name}")

    try:
        write_fn(file_fd)
        os.replace(tmp_name, dst_name, src_dir_fd=dir_fd, dst_dir_fd=dir_fd)
        tmp_name = None
    finally:
        if tmp_name is not None:
            try:
                os.unlink(tmp_name, dir_fd=dir_fd)
            except OSError:
                pass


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

    baseline_dev_inos: set[tuple[int, int]] | None = None
    if baseline_dir is not None:
        try:
            _, baseline_entries = collect_baseline_inventory(baseline_dir)
            baseline_dev_inos = {
                entry.dev_ino for entry in baseline_entries if entry.dev_ino is not None
            }
        except ValueError as exc:
            return str(exc), EXIT_ARG_ERROR
        except OSError as exc:
            return f"基準実体の参照に失敗: {exc}", EXIT_ENV_ERROR

    expected_manifest: dict[str, Any] | None = None
    expected_anchor: dict[str, Any] | None = None
    if baseline_manifest_path is not None:
        try:
            expected_manifest = load_baseline_manifest(baseline_manifest_path)
        except ValueError as exc:
            return str(exc), EXIT_ARG_ERROR
        if "capture_anchor" in expected_manifest:
            expected_anchor = expected_manifest["capture_anchor"]
            anchor_errs = verify_output_anchor(
                expected_anchor,
                capture_dir,
                targets,
                json_out=Path(json_out) if json_out is not None else None,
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
        except (ValueError, OSError) as exc:
            return str(exc), EXIT_ARG_ERROR

    if expected_anchor is None:
        try:
            expected_anchor = capture_output_anchor(
                capture_dir,
                targets,
                json_out=Path(json_out) if json_out is not None else None,
            )
        except (ValueError, OSError) as exc:
            return f"公開先アンカーの取得に失敗: {exc}", EXIT_FAIL

    # ステージ側 PNG の存在確認（ターゲット単位にまとめる）
    publish_by_target: list[tuple[str, list[tuple[Path, str]]]] = []
    for target_name in targets:
        res_files: list[tuple[Path, str]] = []
        for res_str, _ in parsed_resolutions:
            src_png = stage_info.canonical_path / target_name / f"{res_str}.png"
            if not src_png.is_file() or src_png.stat().st_size <= 0:
                return f"ステージ出力 PNG が存在しないか空: {src_png}", EXIT_FAIL
            res_files.append((src_png, f"{res_str}.png"))
        publish_by_target.append((target_name, res_files))

    # 2. 各ターゲットの親ディレクトリを anchor の dev/ino 照合付き dir_fd に固定し、
    #    各出力 PNG を同一親内の一時ファイルから os.replace（rename）でファイル単位に原子置換する。
    #    （ディレクトリ全体の一括世代交代ではなくファイル単位の原子的置換であり、途中失敗時は配置済みファイルが残り得る）
    target_anchors = expected_anchor.get("targets", {})
    for target_name, res_files in publish_by_target:
        dst_parent = capture_dir / target_name
        t_anchor = target_anchors.get(target_name)
        try:
            dir_fd, _ = _open_anchored_dir_fd(
                dst_parent,
                expected_anchor=t_anchor,
                baseline_dev_inos=baseline_dev_inos,
                label=f"公開先親ディレクトリ({target_name})",
            )
        except ValueError as exc:
            return f"公開先親ディレクトリの固定検証に失敗: {dst_parent} ({exc})", EXIT_FAIL
        except OSError as exc:
            return f"公開先親ディレクトリの固定に失敗: {dst_parent} ({exc})", EXIT_ENV_ERROR

        try:
            for src_png, dst_name in res_files:
                def _copy_png(file_fd: int, _src: Path = src_png) -> None:
                    with os.fdopen(file_fd, "wb") as out_handle:
                        with _src.open("rb") as in_handle:
                            shutil.copyfileobj(in_handle, out_handle)
                        out_handle.flush()
                        os.fsync(out_handle.fileno())

                try:
                    _write_and_replace_in_dir_fd(
                        dir_fd,
                        dst_name,
                        _copy_png,
                        prefix=".ui-capture-publish-",
                        baseline_dev_inos=baseline_dev_inos,
                    )
                except ValueError as exc:
                    return (
                        f"公開先 PNG のファイル単位原子的置換に失敗: {dst_parent / dst_name} ({exc})",
                        EXIT_FAIL,
                    )
                except OSError as exc:
                    return (
                        f"公開先 PNG のファイル単位原子的置換に失敗: {dst_parent / dst_name} ({exc})",
                        EXIT_ENV_ERROR,
                    )
        finally:
            os.close(dir_fd)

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
    for dirpath, dirnames, filenames in os.walk(
        root, followlinks=False, onerror=_raise_walk_error
    ):
        dirnames.sort()
        filenames.sort()
        current_dir = Path(dirpath)
        for name in filenames:
            if name.lower().endswith(".png"):
                full = current_dir / name
                if full.is_file():
                    found.append(full)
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
    """基準画像のパスを解決する。

    baseline_dir 配下のディレクトリ/ファイル symlink は _iter_tree_with_symlinks により
    循環検出付きで不変性台帳へ全収録されるため、resolve 後の比較対象と台帳範囲が整合する。
    """
    if baseline_dir is None:
        return None
    if not validate_target_name(item.target):
        return None
    filename = f"{item.resolution}.png" if item.resolution is not None else item.image_path.name
    if not validate_target_name(filename):
        return None
    target_dir = baseline_dir / item.target
    if os.path.lexists(target_dir) and not os.path.isdir(target_dir):
        return None
    candidate = target_dir / filename
    return resolve_path_strict(candidate, label="基準画像").canonical_path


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
    """後段 VLM 検査への引き渡し判定を構築する。

    契約: 基準画像が欠落している場合（baseline_status == "missing"）は決定論的検査を
    FAIL とせず needs_vlm=True / trigger="initial_capture"（初回撮影扱い）で返す。
    呼び出し側は終了コード 0 のみで基準一致とみなさず、必ず needs_vlm を消費して
    初回撮影の VLM 検査・基準承認へ回すこと。
    """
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


def write_json_atomic(
    output_path: Path,
    payload: dict[str, Any],
    parent_anchor: dict[str, Any] | None = None,
    baseline_dev_inos: set[tuple[int, int]] | None = None,
    label: str = "出力親ディレクトリ",
) -> None:
    """出力親ディレクトリを anchor 照合付き dir_fd に固定したうえで JSON をファイル単位で原子置換する。"""
    serialized = (json.dumps(payload, ensure_ascii=False, indent=2) + "\n").encode("utf-8")
    dir_fd, _ = _open_anchored_dir_fd(
        output_path.parent,
        expected_anchor=parent_anchor,
        baseline_dev_inos=baseline_dev_inos,
        label=label,
    )
    try:
        def _write_json(file_fd: int) -> None:
            with os.fdopen(file_fd, "wb") as handle:
                handle.write(serialized)
                handle.flush()
                os.fsync(handle.fileno())

        _write_and_replace_in_dir_fd(
            dir_fd,
            output_path.name,
            _write_json,
            prefix=".check-ui-captures-",
            baseline_dev_inos=baseline_dev_inos,
        )
    finally:
        os.close(dir_fd)


def build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(
        prog="check-ui-captures.py",
        description=(
            "UI キャプチャ画像の第 1 段決定論的検査を実行し、後段 VLM 検査向けの JSON 境界を出力する。"
            "--capture-dir と --target と --resolution をすべて指定した場合は期待マトリクスとして欠落も FAIL 扱いとする。"
            "基準画像が欠落している項目は FAIL にせず needs_vlm=true (initial_capture) として初回撮影扱いで通過させるため、"
            "呼び出し側は必ず JSON レポートの vlm_handoff.needs_vlm を消費して後段 VLM 検査へ引き渡すこと。"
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
        help=(
            "基準画像ルートディレクトリ（<dir>/<Target>/<WxH>.png）。"
            "対象基準画像が欠落している場合は初回撮影扱い（needs_vlm=true, trigger=initial_capture）となり、"
            "呼び出し側が needs_vlm を必ず消費する契約"
        ),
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
        help=(
            "後段 VLM 検査向けの構造化 JSON レポート出力先パス"
            "（呼び出し側は vlm_handoff.needs_vlm を必ず消費すること）"
        ),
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
        help=(
            "隔離ステージディレクトリから出力先へ再検査・ファイル単位の原子的置換（os.replace）・"
            "基準不変性照合を実行する（ディレクトリ全体の一括世代交代ではない）"
        ),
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
    has_initial_capture = False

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
            if handoff["needs_vlm"] and handoff["trigger"] == VLM_TRIGGER_INITIAL_CAPTURE:
                has_initial_capture = True
        else:
            for reason in entry["deterministic"]["reasons"]:
                stderr_lines.append(
                    f"FAIL: {label} [{reason['code']}] {reason['message']}"
                )

    if report["overall_status"] == "PASS":
        stdout_lines.append(
            f"check-ui-captures: OK ({summary['passed']}/{summary['total']} 件通過, VLM 候補 {summary['vlm_candidates']} 件)"
        )
        if has_initial_capture:
            stdout_lines.append(
                "NOTE: 基準画像欠落により初回撮影扱い (initial_capture) となった項目あり。"
                "呼び出し側は JSON レポートの vlm_handoff.needs_vlm を必ず消費して後段 VLM 検査を実施すること。"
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

    # レポート・マニフェストの親ディレクトリ実体を検査時点で固定するためのアンカーを取得する
    report_parent_anchor: dict[str, Any] | None = None
    manifest_parent_anchor: dict[str, Any] | None = None
    baseline_dev_inos: set[tuple[int, int]] | None = None
    try:
        if args.json_out is not None:
            report_parent_anchor = capture_dir_anchor(
                Path(args.json_out).parent, label="JSON レポート親ディレクトリ"
            )
        if args.write_baseline_manifest is not None:
            manifest_parent_anchor = capture_dir_anchor(
                Path(args.write_baseline_manifest).parent,
                label="基準マニフェスト親ディレクトリ",
            )
        if baseline_dir is not None:
            _, baseline_entries = collect_baseline_inventory(baseline_dir)
            baseline_dev_inos = {
                entry.dev_ino for entry in baseline_entries if entry.dev_ino is not None
            }
    except ValueError as exc:
        print(f"check-ui-captures: {exc}", file=sys.stderr)
        return EXIT_ARG_ERROR
    except OSError as exc:
        print(f"check-ui-captures: 出力親ディレクトリの確認に失敗: {exc}", file=sys.stderr)
        return EXIT_ENV_ERROR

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
                    capture_output_anchor(
                        Path(args.capture_dir),
                        targets_filter,
                        json_out=Path(args.json_out) if args.json_out is not None else None,
                        write_baseline_manifest=Path(args.write_baseline_manifest),
                    )
                    if args.capture_dir is not None
                    else None
                )
                snapshot = capture_baseline_snapshot(baseline_dir, capture_anchor=anchor)
                write_json_atomic(
                    Path(args.write_baseline_manifest),
                    snapshot,
                    parent_anchor=manifest_parent_anchor,
                    baseline_dev_inos=baseline_dev_inos,
                    label="基準マニフェスト親ディレクトリ",
                )
            except ValueError as exc:
                print(
                    f"check-ui-captures: 基準マニフェストの保存検証に失敗: {exc}",
                    file=sys.stderr,
                )
                return EXIT_FAIL
            except OSError as exc:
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
            if (
                args.json_out is not None
                and isinstance(baseline_snapshot.get("capture_anchor"), dict)
                and "report_parent" in baseline_snapshot["capture_anchor"]
            ):
                preflight_report_anchor = baseline_snapshot["capture_anchor"]["report_parent"]
                anchor_errs = _verify_dir_anchor(
                    preflight_report_anchor,
                    Path(args.json_out).parent,
                    label="JSON レポート親ディレクトリ",
                )
                if anchor_errs:
                    print(
                        f"check-ui-captures: {'; '.join(anchor_errs)}",
                        file=sys.stderr,
                    )
                    return EXIT_FAIL
                report_parent_anchor = preflight_report_anchor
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
            except OSError as exc:
                print(f"check-ui-captures: 基準スナップショットの取得に失敗: {exc}", file=sys.stderr)
                return EXIT_ENV_ERROR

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

    # 最終基準不変性検証は PASS レポートおよびマニフェストの公開より前に完了させる。
    # 照合失敗時に保存済み PASS レポートが残ることを防ぐ。
    if baseline_dir is not None and baseline_snapshot is not None:
        post_diffs = verify_baseline_snapshot(baseline_snapshot, baseline_dir)
        if post_diffs:
            print(
                f"check-ui-captures: 比較後の基準不変性検証に失敗: {'; '.join(post_diffs[:5])}",
                file=sys.stderr,
            )
            return EXIT_FAIL

    if args.write_baseline_manifest is not None and baseline_dir is not None and baseline_snapshot is not None:
        try:
            write_json_atomic(
                Path(args.write_baseline_manifest),
                baseline_snapshot,
                parent_anchor=manifest_parent_anchor,
                baseline_dev_inos=baseline_dev_inos,
                label="基準マニフェスト親ディレクトリ",
            )
        except ValueError as exc:
            print(
                f"check-ui-captures: 基準マニフェストの保存検証に失敗: {exc}",
                file=sys.stderr,
            )
            return EXIT_FAIL
        except OSError as exc:
            print(
                f"check-ui-captures: 基準マニフェストの保存に失敗: {exc}",
                file=sys.stderr,
            )
            return EXIT_ENV_ERROR

    if args.json_out is not None:
        try:
            write_json_atomic(
                Path(args.json_out),
                report,
                parent_anchor=report_parent_anchor,
                baseline_dev_inos=baseline_dev_inos,
                label="JSON レポート親ディレクトリ",
            )
        except ValueError as exc:
            print(
                f"check-ui-captures: JSON レポートの書き込み検証に失敗: {exc}",
                file=sys.stderr,
            )
            return EXIT_FAIL
        except OSError as exc:
            print(
                f"check-ui-captures: JSON レポートの書き込みに失敗: {exc}",
                file=sys.stderr,
            )
            return EXIT_ENV_ERROR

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
