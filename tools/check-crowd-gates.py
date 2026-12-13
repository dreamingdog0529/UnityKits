#!/usr/bin/env python3
"""Pathfinding群衆 軽量案 独立判定器。

生整数tick・バイト数・件数・集合・経路B全イベント・マーカー実在・経路C・同期事実・Unity XMLから
独立再計算し、重複キー・欠落・負値・時計逆転・GC帰属・Nativeピーク・CPU分位・三重worker実働を
有理数交差積で判定する。
"""

from __future__ import annotations

import argparse
from fractions import Fraction
import hashlib
import json
from pathlib import Path
import re
import sys
from typing import Any
import xml.etree.ElementTree as ET


SHA40_RE = re.compile(r"^[0-9a-f]{40}$")
SHA64_RE = re.compile(r"^[0-9a-f]{64}$")

TARGET_MARKER_PREFIXES = ("Crowd.", "HpaStar.")
PROVEN_ENGINE_BACKGROUND_TOKENS = (
    "Application.TickSceneTracker",
    "UpdatePostFrame",
    "RuntimeContentSystem",
    "MonoCompiler.Tick",
    "Profiler.FlushCounters",
    "Profiler.CollectMethodsMetadata",
    "FixedUpdate.PhysicsFixedUpdate",
)
REQUIRED_ENV_KEYS = (
    "unity_version",
    "burst_enabled",
    "safety_checks",
    "job_worker_count",
    "cpu_model",
    "cpu_logical_cores",
    "os",
)
REQUIRED_IDENTITY_KEYS = (
    "run_id",
    "boot_id",
    "candidate_sha",
    "config_sha256",
    "case_id",
    "trial",
    "seed",
    "actual_input_id",
)


class StrictJsonError(ValueError):
    """重複キー・非有限値・型違反など厳格JSON構文エラー。"""


def _reject_duplicate_keys(pairs: list[tuple[str, Any]]) -> dict[str, Any]:
    obj: dict[str, Any] = {}
    for key, value in pairs:
        if key in obj:
            raise StrictJsonError(f"Duplicate JSON key detected: {key!r}")
        obj[key] = value
    return obj


def _reject_non_finite(token: str) -> Any:
    raise StrictJsonError(f"Non-finite JSON constant rejected: {token!r}")


def load_strict_json(path: Path) -> Any:
    text = path.read_text(encoding="utf-8")
    return parse_strict_json_text(text)


def parse_strict_json_text(text: str) -> Any:
    return json.loads(
        text,
        object_pairs_hook=_reject_duplicate_keys,
        parse_constant=_reject_non_finite,
    )


def sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as f:
        while True:
            chunk = f.read(65536)
            if not chunk:
                break
            h.update(chunk)
    return h.hexdigest()


def require_int(value: Any, name: str, *, allow_negative: bool = False) -> int:
    if isinstance(value, bool) or not isinstance(value, int):
        raise ValueError(f"{name} must be an integer (got {type(value).__name__})")
    if not allow_negative and value < 0:
        raise ValueError(f"{name} must be non-negative (got {value})")
    return value


def require_pos_int(value: Any, name: str) -> int:
    v = require_int(value, name, allow_negative=False)
    if v <= 0:
        raise ValueError(f"{name} must be positive (got {v})")
    return v


def require_non_empty_str(value: Any, name: str) -> str:
    if not isinstance(value, str) or not value.strip():
        raise ValueError(f"{name} must be a non-empty string")
    return value.strip()


def compare_rational(lhs: Fraction, op: str, rhs: Fraction) -> bool:
    if op == "lt":
        return lhs < rhs
    if op == "le":
        return lhs <= rhs
    if op == "eq":
        return lhs == rhs
    if op == "ge":
        return lhs >= rhs
    if op == "gt":
        return lhs > rhs
    raise ValueError(f"Unsupported operator: {op!r}")


def percentile_ceil_1indexed(values: list[Fraction], pct_num: int, pct_den: int) -> Fraction:
    """昇順1始まり ceil(p * N) で分位を厳密計算する。"""
    if not values:
        raise ValueError("Cannot compute percentile of empty sequence")
    ordered = sorted(values)
    n = len(ordered)
    rank = (pct_num * n + pct_den - 1) // pct_den
    rank = max(1, min(n, rank))
    return ordered[rank - 1]


def tick_delta_to_ms(begin_tick: int, end_tick: int, hz: int) -> Fraction:
    b = require_int(begin_tick, "begin_tick", allow_negative=False)
    e = require_int(end_tick, "end_tick", allow_negative=False)
    h = require_pos_int(hz, "hz")
    if e < b:
        raise ValueError(f"CLOCK: end_tick ({e}) < begin_tick ({b})")
    return Fraction((e - b) * 1000, h)


def fraction_to_float_str(val: Fraction, digits: int = 6) -> str:
    return f"{float(val):.{digits}f}"


def validate_environment(env: Any, prefix: str) -> list[dict[str, Any]]:
    violations: list[dict[str, Any]] = []
    if not isinstance(env, dict):
        return [{"id": "EVIDENCE", "detail": f"{prefix}: missing environment object"}]
    for key in REQUIRED_ENV_KEYS:
        if key not in env:
            violations.append({"id": "EVIDENCE", "detail": f"{prefix}.environment.{key} missing"})
            continue
        val = env[key]
        if key in ("burst_enabled", "safety_checks"):
            if not isinstance(val, bool):
                violations.append({"id": "EVIDENCE", "detail": f"{prefix}.environment.{key} must be bool"})
        elif key in ("job_worker_count", "cpu_logical_cores"):
            try:
                require_pos_int(val, f"{prefix}.environment.{key}")
            except ValueError as exc:
                violations.append({"id": "EVIDENCE", "detail": str(exc)})
        else:
            if not isinstance(val, str) or not val.strip():
                violations.append({"id": "EVIDENCE", "detail": f"{prefix}.environment.{key} must be non-empty string"})
    return violations


def validate_identity(
    identity: Any,
    prefix: str,
    *,
    expected_ticket: dict[str, Any] | None = None,
    expected_case_id: str | None = None,
) -> list[dict[str, Any]]:
    violations: list[dict[str, Any]] = []
    if not isinstance(identity, dict):
        return [{"id": "EVIDENCE", "detail": f"{prefix}: missing identity object"}]
    for key in REQUIRED_IDENTITY_KEYS:
        if key not in identity:
            violations.append({"id": "EVIDENCE", "detail": f"{prefix}.identity.{key} missing"})
    if violations:
        return violations

    for s_key in ("run_id", "boot_id", "case_id", "actual_input_id"):
        if not isinstance(identity[s_key], str) or not identity[s_key].strip():
            violations.append({"id": "EVIDENCE", "detail": f"{prefix}.identity.{s_key} must be non-empty string"})

    cand = str(identity.get("candidate_sha", ""))
    if not SHA40_RE.match(cand):
        violations.append({"id": "EVIDENCE", "detail": f"{prefix}.identity.candidate_sha invalid SHA-1: {cand!r}"})

    cfg_sha = str(identity.get("config_sha256", ""))
    if not SHA64_RE.match(cfg_sha):
        violations.append({"id": "EVIDENCE", "detail": f"{prefix}.identity.config_sha256 invalid SHA-256: {cfg_sha!r}"})

    try:
        require_pos_int(identity["trial"], f"{prefix}.identity.trial")
        require_int(identity["seed"], f"{prefix}.identity.seed")
    except ValueError as exc:
        violations.append({"id": "EVIDENCE", "detail": str(exc)})

    if expected_case_id is not None and identity.get("case_id") != expected_case_id:
        violations.append(
            {
                "id": "EVIDENCE",
                "detail": f"{prefix}.identity.case_id={identity.get('case_id')!r} != expected {expected_case_id!r}",
            }
        )

    if expected_ticket is not None:
        for t_key in ("run_id", "candidate_sha", "config_sha256", "trial"):
            if identity.get(t_key) != expected_ticket.get(t_key):
                violations.append(
                    {
                        "id": "EVIDENCE",
                        "detail": f"{prefix}.identity.{t_key}={identity.get(t_key)!r} != ticket {expected_ticket.get(t_key)!r}",
                    }
                )
    return violations


def classify_pathb_event(ev: dict[str, Any]) -> tuple[str, str]:
    """Path-B生イベントを親チェーン・マーカー・スレッド名から独立分類する。"""
    parent_chain = str(ev.get("parent_chain", "") or "")
    active_marker = str(ev.get("active_marker", "") or "")
    thread_name = str(ev.get("thread_name", "") or "")

    segments = [s.strip() for s in parent_chain.split(">") if s.strip()]
    has_bg_probe = "Crowd.BackgroundProbe" in segments
    other_target_markers = [
        seg
        for seg in segments
        if any(seg.startswith(pfx) for pfx in TARGET_MARKER_PREFIXES) and seg != "Crowd.BackgroundProbe"
    ]

    if has_bg_probe and not other_target_markers:
        return ("background_proven", "Crowd.BackgroundProbe")

    if other_target_markers or (
        any(active_marker.startswith(pfx) for pfx in TARGET_MARKER_PREFIXES) and active_marker != "Crowd.BackgroundProbe"
    ):
        marker_label = active_marker or (other_target_markers[-1] if other_target_markers else "Crowd.Target")
        if thread_name == "Main Thread":
            return ("target_main", marker_label)
        return ("target_job", marker_label)

    # 対象テストメソッド本体配下でのマーカー外割当は不明(unknown)として残す
    if any(seg.startswith("Stage1_") or seg.startswith("HpaStar_") for seg in segments):
        return ("unknown", "")

    # Unity TestRunner のコルーチン管理枠自身(テスト本体へ入る前)
    if segments and segments[-1].startswith("UnityEngine.TestRunner.dll!"):
        return ("background_proven", segments[-1])

    # 対象外かつ明確な Unity Editor / Engine 背景フレームワーク親チェーン
    for token in PROVEN_ENGINE_BACKGROUND_TOKENS:
        if any(seg.startswith(token) for seg in segments):
            return ("background_proven", token)

    return ("unknown", "")


def parse_unity_xml(xml_path: Path) -> dict[str, Any]:
    if not xml_path.exists():
        return {"exists": False, "error": f"Unity XML missing: {xml_path}"}
    tree = ET.parse(xml_path)
    root = tree.getroot()
    total = int(root.attrib.get("total", "0"))
    passed = int(root.attrib.get("passed", "0"))
    failed = int(root.attrib.get("failed", "0"))
    skipped = int(root.attrib.get("skipped", "0"))
    inconclusive = int(root.attrib.get("inconclusive", "0"))
    test_cases: dict[str, str] = {}
    for tc in root.iter("test-case"):
        full_name = tc.attrib.get("fullname") or tc.attrib.get("name") or ""
        result = tc.attrib.get("result") or ""
        if full_name:
            test_cases[full_name] = result
    return {
        "exists": True,
        "total": total,
        "passed": passed,
        "failed": failed,
        "skipped": skipped,
        "inconclusive": inconclusive,
        "test_cases": test_cases,
    }


def evaluate_native_events(
    events: list[dict[str, Any]],
    limit_bytes: int | None = None,
) -> dict[str, Any]:
    """順序付きNative確保/解放イベント列から残高・同時生存ピーク・整合性を独立再計算する。"""
    violations: list[dict[str, Any]] = []
    active_blocks: dict[int, tuple[str, int]] = {}
    owner_current: dict[str, int] = {}
    owner_peak: dict[str, int] = {}
    total_current = 0
    total_peak = 0
    prev_order = -1

    for idx, ev in enumerate(events):
        try:
            order = require_int(ev["order"], f"native[{idx}].order")
            physical_id = require_pos_int(ev["physical_id"], f"native[{idx}].physical_id")
            size_bytes = require_int(ev["bytes"], f"native[{idx}].bytes")
            owner = str(ev["owner"])
            event_kind = str(ev["event"])
        except (KeyError, ValueError) as exc:
            violations.append({"id": "EVIDENCE", "detail": str(exc)})
            continue

        if order <= prev_order:
            violations.append(
                {"id": "EVIDENCE", "detail": f"Native event order non-monotonic at {idx}: {order} <= {prev_order}"}
            )
        prev_order = order

        if event_kind == "alloc":
            if physical_id in active_blocks:
                violations.append({"id": "NATIVE_PEAK", "detail": f"Duplicate active physical_id {physical_id}"})
                continue
            active_blocks[physical_id] = (owner, size_bytes)
            owner_current[owner] = owner_current.get(owner, 0) + size_bytes
            if owner_current[owner] > owner_peak.get(owner, 0):
                owner_peak[owner] = owner_current[owner]
            total_current += size_bytes
            if total_current > total_peak:
                total_peak = total_current
        elif event_kind == "free":
            if physical_id not in active_blocks:
                violations.append(
                    {"id": "NATIVE_PEAK", "detail": f"Double or unknown free for physical_id {physical_id}"}
                )
                continue
            prev_owner, prev_size = active_blocks.pop(physical_id)
            if prev_owner != owner or prev_size != size_bytes:
                violations.append(
                    {
                        "id": "EVIDENCE",
                        "detail": f"Free mismatch for physical_id {physical_id}: alloc=({prev_owner},{prev_size}) free=({owner},{size_bytes})",
                    }
                )
            owner_current[prev_owner] = owner_current.get(prev_owner, 0) - prev_size
            total_current -= prev_size
            if total_current < 0 or owner_current[prev_owner] < 0:
                violations.append({"id": "EVIDENCE", "detail": f"Negative native balance at order {order}"})
        else:
            violations.append({"id": "EVIDENCE", "detail": f"Unknown native event kind: {event_kind!r}"})

    leaked_ids = sorted(active_blocks.keys())
    if leaked_ids:
        violations.append({"id": "NATIVE_PEAK", "detail": f"Leaked physical blocks at end: {leaked_ids}"})

    if limit_bytes is not None and total_peak >= limit_bytes:
        violations.append(
            {
                "id": "NATIVE_PEAK",
                "detail": f"Simultaneous native peak {total_peak} B >= limit {limit_bytes} B",
            }
        )

    return {
        "passed": len(violations) == 0,
        "total_peak_bytes": total_peak,
        "final_bytes": total_current,
        "owner_peak_bytes": owner_peak,
        "leaked_ids": leaked_ids,
        "violations": violations,
    }


def evaluate_gc_bc(
    c_frames: list[dict[str, Any]],
    b_events: list[dict[str, Any]] | None,
    *,
    require_b: bool,
    allow_target_gc: bool = False,
) -> dict[str, Any]:
    """経路C(確定フレームGC)と経路B(全スレッド生GC.Alloc)を突合し、生親チェーンから独立帰属判定する。"""
    violations: list[dict[str, Any]] = []
    if not c_frames:
        violations.append({"id": "GC_INCOMPLETE", "detail": "No Path-C frame samples recorded"})
        return {"passed": False, "violations": violations}

    c_by_frame: dict[int, tuple[int, int]] = {}
    c_total_bytes = 0
    c_total_count = 0
    for idx, row in enumerate(c_frames):
        try:
            frame = require_int(row["frame"], f"c_frames[{idx}].frame")
            b_val = require_int(row["bytes"], f"c_frames[{idx}].bytes")
            c_val = require_int(row["count"], f"c_frames[{idx}].count")
            valid = bool(row.get("valid", False))
            wrapped = bool(row.get("wrapped", False))
        except (KeyError, ValueError) as exc:
            violations.append({"id": "GC_INCOMPLETE", "detail": str(exc)})
            continue
        if not valid or wrapped:
            violations.append({"id": "GC_INCOMPLETE", "detail": f"Invalid or wrapped Path-C sample at frame {frame}"})
        if frame in c_by_frame:
            violations.append({"id": "GC_INCOMPLETE", "detail": f"Duplicate Path-C frame {frame}"})
        c_by_frame[frame] = (b_val, c_val)
        c_total_bytes += b_val
        c_total_count += c_val

    target_bytes = 0
    target_count = 0
    background_bytes = 0
    background_count = 0
    unknown_bytes = 0
    unknown_count = 0

    if b_events is None:
        if require_b:
            violations.append({"id": "GC_INCOMPLETE", "detail": "Path-B raw events required but missing"})
        elif c_total_bytes > 0 or c_total_count > 0:
            unknown_bytes = c_total_bytes
            unknown_count = c_total_count
            violations.append(
                {
                    "id": "GC_UNKNOWN",
                    "detail": f"Non-zero Path-C GC ({c_total_bytes} B / {c_total_count} allocs) without Path-B causal trace",
                }
            )
    else:
        b_by_frame: dict[int, list[int]] = {}
        for idx, ev in enumerate(b_events):
            try:
                frame = require_int(ev["frame"], f"b_events[{idx}].frame")
                ev_bytes = require_int(ev["bytes"], f"b_events[{idx}].bytes")
            except (KeyError, ValueError) as exc:
                violations.append({"id": "GC_INCOMPLETE", "detail": str(exc)})
                continue
            b_by_frame.setdefault(frame, [0, 0])
            b_by_frame[frame][0] += ev_bytes
            b_by_frame[frame][1] += 1

            attribution, _ = classify_pathb_event(ev)
            if attribution in ("target_main", "target_job"):
                target_bytes += ev_bytes
                target_count += 1
            elif attribution == "background_proven":
                background_bytes += ev_bytes
                background_count += 1
            else:
                unknown_bytes += ev_bytes
                unknown_count += 1
                violations.append(
                    {
                        "id": "GC_UNKNOWN",
                        "detail": f"Unattributed GC.Alloc ({ev_bytes} B) at frame {frame} parent={ev.get('parent_chain', '')!r}",
                    }
                )

        all_frames = sorted(set(c_by_frame.keys()) | set(b_by_frame.keys()))
        for frame in all_frames:
            cb, cc = c_by_frame.get(frame, (0, 0))
            bb, bc = b_by_frame.get(frame, [0, 0])
            if cb != bb or cc != bc:
                violations.append(
                    {
                        "id": "GC_INCOMPLETE",
                        "detail": f"Path-B/C mismatch at frame {frame}: C=({cb}B,{cc}) vs B=({bb}B,{bc})",
                    }
                )

    if not allow_target_gc and (target_bytes > 0 or target_count > 0):
        violations.append(
            {
                "id": "GC_TARGET",
                "detail": f"Target GC non-zero: {target_bytes} B ({target_count} allocs)",
            }
        )

    return {
        "passed": len(violations) == 0,
        "c_total_bytes": c_total_bytes,
        "c_total_count": c_total_count,
        "target_bytes": target_bytes,
        "target_count": target_count,
        "background_bytes": background_bytes,
        "background_count": background_count,
        "unknown_bytes": unknown_bytes,
        "unknown_count": unknown_count,
        "violations": violations,
    }


def check_triple_overlap(
    spans: list[dict[str, Any]],
    *,
    main_thread_id: int | None = None,
) -> dict[str, Any]:
    """Ground / Surface / Air の実Job・3つの異なる非メインworkerスレッド上の三重重なりを独立判定する。

    予約のみ・未実行・非実Job・メインスレッド・同一スレッド重複はすべて拒否する。
    """
    by_step: dict[int, dict[str, list[tuple[int, int, int]]]] = {}
    reserved_only_count = 0
    non_actual_job_count = 0
    main_thread_span_count = 0
    same_thread_overlap_rejected = 0

    for s in spans:
        cat = str(s.get("category", ""))
        if cat not in ("Ground", "Surface", "Air"):
            continue
        if bool(s.get("is_reserved_only", False)) or not bool(s.get("executed", False)):
            reserved_only_count += 1
            continue
        if not bool(s.get("is_actual_job", False)):
            non_actual_job_count += 1
            continue
        step_id = require_int(s["step_id"], "span.step_id")
        b = require_int(s["begin_tick"], "span.begin_tick")
        e = require_int(s["end_tick"], "span.end_tick")
        tid = require_pos_int(s["thread_id"], "span.thread_id")
        m_tid = s.get("main_thread_id", main_thread_id)
        if m_tid is not None:
            m_tid_int = require_pos_int(m_tid, "span.main_thread_id")
            if tid == m_tid_int:
                main_thread_span_count += 1
                continue
        if e < b:
            raise ValueError(f"CLOCK: span end_tick ({e}) < begin_tick ({b})")
        by_step.setdefault(step_id, {}).setdefault(cat, []).append((b, e, tid))

    overlap_steps = 0
    total_tri_steps = 0
    for step_id, cats in by_step.items():
        if not ("Ground" in cats and "Surface" in cats and "Air" in cats):
            continue
        total_tri_steps += 1
        found = False
        had_time_overlap_same_thread = False
        for gb, ge, gt in cats["Ground"]:
            for sb, se, st in cats["Surface"]:
                lo2 = max(gb, sb)
                hi2 = min(ge, se)
                if hi2 <= lo2:
                    continue
                for ab, ae, at in cats["Air"]:
                    if min(hi2, ae) > max(lo2, ab):
                        if len({gt, st, at}) == 3:
                            found = True
                            break
                        had_time_overlap_same_thread = True
                if found:
                    break
            if found:
                break
        if found:
            overlap_steps += 1
        elif had_time_overlap_same_thread:
            same_thread_overlap_rejected += 1

    return {
        "total_tri_steps": total_tri_steps,
        "overlap_steps": overlap_steps,
        "reserved_only_spans": reserved_only_count,
        "non_actual_job_spans": non_actual_job_count,
        "main_thread_spans": main_thread_span_count,
        "same_thread_overlap_rejected": same_thread_overlap_rejected,
    }


def evaluate_calibration(
    pm_raw: dict[str, Any],
    pb_raw: dict[str, Any],
    config: dict[str, Any],
    *,
    expected_ticket: dict[str, Any] | None = None,
) -> dict[str, Any]:
    """PlayMode生出力とPath-B全抽出イベント・マーカーから校正を完全に独立判定する。"""
    violations: list[dict[str, Any]] = []
    violations.extend(
        validate_identity(
            pm_raw.get("identity"),
            "calibration",
            expected_ticket=expected_ticket,
            expected_case_id=str(pm_raw.get("case_id", "M_CAL_SMALL_WORLD")),
        )
    )
    violations.extend(validate_environment(pm_raw.get("environment"), "calibration"))

    cal_cfg = config["calibration"]
    required_sites = list(cal_cfg["required_injection_sites"])
    payload_bytes = int(cal_cfg["injection_payload_bytes"])

    events: list[dict[str, Any]] = pb_raw.get("events", [])
    markers: list[dict[str, Any]] = pb_raw.get("markers", [])
    path_c_samples: list[dict[str, Any]] = pm_raw.get("path_c_samples", [])
    if bool(pm_raw.get("path_c_wrapped", True)):
        violations.append({"id": "GC_INCOMPLETE", "detail": "Path-C recorder wrapped during calibration"})

    # 1. 全Path-Bイベントの独立分類 & フレーム集計
    classified_events: list[tuple[dict[str, Any], str, str]] = []
    b_by_frame: dict[int, list[int]] = {}
    events_by_span: dict[int, list[tuple[dict[str, Any], str, str]]] = {}
    unknown_count = 0
    unknown_bytes = 0
    bg_count = 0
    target_count = 0

    for idx, ev in enumerate(events):
        try:
            fr = require_int(ev["frame"], f"pathb.events[{idx}].frame")
            by = require_int(ev["bytes"], f"pathb.events[{idx}].bytes")
            sp = require_int(ev.get("span_id", 0), f"pathb.events[{idx}].span_id")
        except (KeyError, ValueError) as exc:
            violations.append({"id": "GC_INCOMPLETE", "detail": str(exc)})
            continue
        attr, reason = classify_pathb_event(ev)
        classified_events.append((ev, attr, reason))
        b_by_frame.setdefault(fr, [0, 0])
        b_by_frame[fr][0] += by
        b_by_frame[fr][1] += 1
        if sp != 0:
            events_by_span.setdefault(sp, []).append((ev, attr, reason))

        if attr == "unknown":
            unknown_count += 1
            unknown_bytes += by
        elif attr == "background_proven":
            bg_count += 1
        else:
            target_count += 1

    # マーカー索引 (name, span_id)
    markers_by_span: dict[int, list[dict[str, Any]]] = {}
    for mk in markers:
        sp = int(mk.get("span_id", 0))
        if sp != 0:
            markers_by_span.setdefault(sp, []).append(mk)

    # Path-C インデックス
    c_by_pframe: dict[int, tuple[int, int]] = {}
    for s in path_c_samples:
        pidx = require_int(s["sample_index"], "path_c_samples.sample_index")
        cb = require_int(s["bytes"], "path_c_samples.bytes")
        cc = require_int(s["count"], "path_c_samples.count")
        c_by_pframe[pidx] = (cb, cc)

    all_pframes = sorted(set(c_by_pframe.keys()) | set(b_by_frame.keys()))
    min_pf = all_pframes[0] if all_pframes else 0
    max_pf = all_pframes[-1] if all_pframes else 0

    # Profiler attach/detach の半端フレーム（先頭0番・末尾最終番の最大各1フレーム）のみ境界半端枠として識別可能
    if "measured_profiler_frame_first" in pm_raw or "measured_profiler_frame_last" in pm_raw:
        m_first = require_int(pm_raw.get("measured_profiler_frame_first", min_pf), "measured_profiler_frame_first")
        m_last = require_int(pm_raw.get("measured_profiler_frame_last", max_pf), "measured_profiler_frame_last")
        if m_first < min_pf or m_first > min_pf + 1 or m_last > max_pf or m_last < max_pf - 1 or m_first > m_last:
            violations.append(
                {
                    "id": "EVIDENCE",
                    "detail": (
                        f"Invalid measured profiler frame window [{m_first}..{m_last}] "
                        f"for recorded range [{min_pf}..{max_pf}] (only at most 1 attach/detach boundary frame allowed)"
                    ),
                }
            )
            m_first, m_last = min_pf, max_pf
    else:
        m_first, m_last = min_pf, max_pf

    # 計測窓内の unknown は 0 必須。境界半端フレームにも対象マーカー・対象イベントの混入を一切許さない
    measured_unknown_count = 0
    measured_unknown_bytes = 0
    for ev, attr, _ in classified_events:
        fr = int(ev.get("frame", -1))
        by = int(ev.get("bytes", 0))
        if m_first <= fr <= m_last:
            if attr == "unknown":
                measured_unknown_count += 1
                measured_unknown_bytes += by
        else:
            if attr in ("target_main", "target_job"):
                violations.append(
                    {
                        "id": "GC_TARGET",
                        "detail": f"Target GC event leaked into attach/detach boundary frame {fr}: {by} B",
                    }
                )
    for mk in markers:
        fr = int(mk.get("frame", -1))
        name = str(mk.get("name", ""))
        if not (m_first <= fr <= m_last) and any(name.startswith(pfx) for pfx in TARGET_MARKER_PREFIXES):
            violations.append(
                {
                    "id": "GC_INCOMPLETE",
                    "detail": f"Target marker {name!r} appeared on attach/detach boundary frame {fr}",
                }
            )

    if measured_unknown_count > 0:
        sample_unknown = next(
            (
                e.get("parent_chain", "")
                for e, a, _ in classified_events
                if a == "unknown" and m_first <= int(e.get("frame", -1)) <= m_last
            ),
            "",
        )
        violations.append(
            {
                "id": "GC_UNKNOWN",
                "detail": (
                    f"Calibration Path-B has {measured_unknown_count} unknown events "
                    f"({measured_unknown_bytes} B) in measured window [{m_first}..{m_last}]; sample={sample_unknown!r}"
                ),
            }
        )

    # 全計測フレームで Path-B vs Path-C 一対一突合
    bc_mismatch_frames = 0
    for pf in all_pframes:
        if not (m_first <= pf <= m_last):
            continue
        cb, cc = c_by_pframe.get(pf, (0, 0))
        bb, bc = b_by_frame.get(pf, [0, 0])
        if cb != bb or cc != bc:
            bc_mismatch_frames += 1
            if bc_mismatch_frames <= 5:
                violations.append(
                    {
                        "id": "GC_INCOMPLETE",
                        "detail": f"Calibration Path-B/C mismatch at frame {pf}: C=({cb}B,{cc}) vs B=({bb}B,{bc})",
                    }
                )

    # Unity frame -> Profiler frame のオフセットを注入プローブマーカーから独立導出・一貫性検証
    frame_offset: int | None = None
    for inj in pm_raw.get("site_injection_meta", []):
        sp = int(inj.get("span_id", 0))
        inj_markers = [m for m in markers_by_span.get(sp, []) if m.get("name") == "Crowd.InjectionProbe"]
        if len(inj_markers) == 1:
            off = int(inj["unity_frame"]) - int(inj_markers[0]["frame"])
            if frame_offset is None:
                frame_offset = off
            elif frame_offset != off:
                violations.append(
                    {
                        "id": "GC_INCOMPLETE",
                        "detail": f"Inconsistent frame_offset across injections: {frame_offset} vs {off}",
                    }
                )
    if frame_offset is None:
        violations.append({"id": "GC_INCOMPLETE", "detail": "Could not align Unity frame to Path-B profiler frame"})

    # 2. 無割当5回 (マーカー実在 + 割当0)
    zero_meta = pm_raw.get("zero_alloc_meta", [])
    if len(zero_meta) < int(cal_cfg["zero_alloc_control_loops"]):
        violations.append(
            {
                "id": "GC_INCOMPLETE",
                "detail": f"Expected >= {cal_cfg['zero_alloc_control_loops']} zero_alloc_meta, got {len(zero_meta)}",
            }
        )
    for idx, z in enumerate(zero_meta):
        sp = require_pos_int(z["span_id"], f"zero_alloc_meta[{idx}].span_id")
        sentinels = [m for m in markers_by_span.get(sp, []) if m.get("name") == "Crowd.CalibrationSentinel"]
        if len(sentinels) != 1:
            violations.append(
                {
                    "id": "GC_INCOMPLETE",
                    "detail": f"Zero-alloc loop {idx} missing Crowd.CalibrationSentinel marker for span {sp}",
                }
            )
        z_evs = events_by_span.get(sp, [])
        if z_evs:
            zb = sum(int(e["bytes"]) for e, _, _ in z_evs)
            violations.append(
                {"id": "GC_TARGET", "detail": f"Zero-alloc loop {idx} allocated {zb} B ({len(z_evs)} allocs)"}
            )

    # 3. 単発割当 (4096 B, 64 B)
    single_meta = pm_raw.get("single_probe_meta", [])
    expected_sizes = list(cal_cfg["single_alloc_probes_bytes"])
    found_sizes: list[int] = []
    for idx, p in enumerate(single_meta):
        req_b = require_pos_int(p["requested_bytes"], f"single_probe_meta[{idx}].requested_bytes")
        sp = require_pos_int(p["span_id"], f"single_probe_meta[{idx}].span_id")
        found_sizes.append(req_b)
        s_mks = [m for m in markers_by_span.get(sp, []) if m.get("name") == "Crowd.SingleAllocProbe"]
        s_evs = events_by_span.get(sp, [])
        if len(s_mks) != 1 or len(s_evs) != 1:
            violations.append(
                {
                    "id": "GC_INCOMPLETE",
                    "detail": f"Single probe {req_b}B marker/event count invalid: markers={len(s_mks)}, events={len(s_evs)}",
                }
            )
            continue
        ev_b = int(s_evs[0][0]["bytes"])
        if ev_b < req_b:
            violations.append(
                {"id": "GC_INCOMPLETE", "detail": f"Single probe {req_b}B captured {ev_b} B < {req_b} B"}
            )
    if sorted(found_sizes) != sorted(expected_sizes):
        violations.append(
            {"id": "GC_INCOMPLETE", "detail": f"Single probe sizes {found_sizes} != expected {expected_sizes}"}
        )

    # 4. 7箇所注入 (捕捉100%・重複0・欠落0・親マーカー実在・観測器対象GC 0)
    expected_parent_marker = {
        "Warmup": "Crowd.Warmup",
        "DestructionApply": "Crowd.DestructionApply",
        "GroundStep": "CrowdAllocationProbeJob",
        "SurfaceStep": "CrowdAllocationProbeJob",
        "AirStep": "CrowdAllocationProbeJob",
        "PostDrainCollect": "Crowd.PostDrainCollect",
        "TransformSync": "Crowd.TransformSync",
    }
    site_meta = pm_raw.get("site_injection_meta", [])
    seen_sites: dict[str, int] = {}
    matched_sites = 0
    site_details: list[dict[str, Any]] = []
    for idx, inj in enumerate(site_meta):
        site = str(inj.get("site", ""))
        seen_sites[site] = seen_sites.get(site, 0) + 1
        sp = require_pos_int(inj["span_id"], f"site_injection_meta[{idx}].span_id")
        fired = require_int(inj.get("fired_count", 0), f"site_injection_meta[{idx}].fired_count")
        inj_evs = [
            (e, a, r)
            for (e, a, r) in events_by_span.get(sp, [])
            if bool(e.get("inside_injection_probe", False))
        ]
        if fired != 1 or len(inj_evs) != 1:
            violations.append(
                {
                    "id": "PROBE_SITE",
                    "detail": f"Site {site} fired={fired}, captured_events={len(inj_evs)} (expected 1)",
                }
            )
            continue

        ev_obj, ev_attr, _ = inj_evs[0]
        ev_b = int(ev_obj["bytes"])
        ev_pf = int(ev_obj["frame"])
        ev_thread = str(ev_obj.get("thread_name", ""))
        ev_chain = str(ev_obj.get("parent_chain", ""))
        req_parent = expected_parent_marker.get(site, "")
        if req_parent and req_parent not in ev_chain:
            violations.append(
                {
                    "id": "PROBE_SITE",
                    "detail": f"Site {site} missing required parent {req_parent!r} in chain {ev_chain!r}",
                }
            )
            continue
        if ev_b < payload_bytes:
            violations.append(
                {"id": "GC_INCOMPLETE", "detail": f"Site {site} captured {ev_b} B < {payload_bytes} B"}
            )
            continue

        # 同一フレームで注入プローブ以外の対象帰属GCが0であること
        obs_gc = sum(
            int(e["bytes"])
            for (e, a, _) in classified_events
            if int(e["frame"]) == ev_pf
            and not bool(e.get("inside_injection_probe", False))
            and a in ("target_main", "target_job")
        )
        if obs_gc != 0:
            violations.append(
                {
                    "id": "GC_TARGET",
                    "detail": f"Observer/unexpected target GC {obs_gc} B on site {site} frame {ev_pf}",
                }
            )
            continue

        matched_sites += 1
        site_details.append(
            {
                "site": site,
                "span_id": sp,
                "profiler_frame": ev_pf,
                "bytes": ev_b,
                "thread_name": ev_thread,
                "executed_on_worker": bool(inj.get("executed_on_worker", False)),
                "attribution": ev_attr,
            }
        )

    missing_sites = [s for s in required_sites if seen_sites.get(s, 0) == 0]
    duplicate_sites = [s for s, cnt in seen_sites.items() if cnt > 1]
    unknown_sites = [s for s in seen_sites if s not in required_sites]
    if missing_sites:
        violations.append({"id": "PROBE_SITE", "detail": f"Missing injection sites: {missing_sites}"})
    if duplicate_sites:
        violations.append({"id": "PROBE_SITE", "detail": f"Duplicate injection sites: {duplicate_sites}"})
    if unknown_sites:
        violations.append({"id": "PROBE_SITE", "detail": f"Unknown injection sites: {unknown_sites}"})

    # 5. 非空虚な3対照 (background_only, delayed_job_before_harvest, final_drain_only)
    controls = pm_raw.get("gc_controls_meta", {})

    # 5a. background_only
    bg_ctrl = controls.get("background_only")
    if not isinstance(bg_ctrl, dict):
        violations.append({"id": "GC_INCOMPLETE", "detail": "Missing gc_controls_meta.background_only"})
    else:
        bg_sp = require_pos_int(bg_ctrl.get("span_id", 0), "gc_controls_meta.background_only.span_id")
        bg_req = require_pos_int(bg_ctrl.get("payload_bytes", 0), "gc_controls_meta.background_only.payload_bytes")
        bg_evs = events_by_span.get(bg_sp, [])
        if len(bg_evs) != 1 or int(bg_evs[0][0]["bytes"]) < bg_req or bg_evs[0][1] != "background_proven":
            violations.append(
                {
                    "id": "GC_INCOMPLETE",
                    "detail": f"background_only control failed: events={len(bg_evs)}, req={bg_req}",
                }
            )

    # 5b. delayed_job_before_harvest (非空虚: 既知サイズ実割当が Crowd.DelayedControlProbe に帰属し、回収が予約より後フレーム)
    del_ctrl = controls.get("delayed_job_before_harvest")
    if not isinstance(del_ctrl, dict):
        violations.append({"id": "GC_INCOMPLETE", "detail": "Missing gc_controls_meta.delayed_job_before_harvest"})
    else:
        del_sp = require_int(del_ctrl.get("span_id", 0), "delayed_job_before_harvest.span_id")
        del_req = require_int(del_ctrl.get("payload_bytes", 0), "delayed_job_before_harvest.payload_bytes")
        sched_f = require_int(del_ctrl.get("schedule_unity_frame", 0), "delayed_job_before_harvest.schedule_unity_frame")
        harv_f = require_int(del_ctrl.get("harvest_unity_frame", 0), "delayed_job_before_harvest.harvest_unity_frame")
        del_evs = [
            (e, a, r)
            for (e, a, r) in events_by_span.get(del_sp, [])
            if bool(e.get("inside_delayed_control", False))
            and "Crowd.DelayedControlProbe" in str(e.get("parent_chain", ""))
        ]
        if del_sp <= 0 or del_req < payload_bytes or harv_f <= sched_f or len(del_evs) != 1:
            violations.append(
                {
                    "id": "GC_INCOMPLETE",
                    "detail": f"delayed_job_before_harvest vacuous or invalid: span={del_sp}, req={del_req}, sched={sched_f}, harvest={harv_f}, matched_events={len(del_evs)}",
                }
            )
        elif int(del_evs[0][0]["bytes"]) < del_req:
            violations.append(
                {
                    "id": "GC_INCOMPLETE",
                    "detail": f"delayed_job_before_harvest bytes {del_evs[0][0]['bytes']} < {del_req}",
                }
            )

    # 5c. final_drain_only (非空虚: 既知サイズ実割当が Crowd.PostDrainCollect > Crowd.FinalDrainControlProbe に帰属)
    drn_ctrl = controls.get("final_drain_only")
    if not isinstance(drn_ctrl, dict):
        violations.append({"id": "GC_INCOMPLETE", "detail": "Missing gc_controls_meta.final_drain_only"})
    else:
        drn_sp = require_int(drn_ctrl.get("span_id", 0), "final_drain_only.span_id")
        drn_req = require_int(drn_ctrl.get("payload_bytes", 0), "final_drain_only.payload_bytes")
        drn_evs = [
            (e, a, r)
            for (e, a, r) in events_by_span.get(drn_sp, [])
            if bool(e.get("inside_final_drain_control", False))
            and "Crowd.PostDrainCollect" in str(e.get("parent_chain", ""))
            and "Crowd.FinalDrainControlProbe" in str(e.get("parent_chain", ""))
        ]
        if drn_sp <= 0 or drn_req < payload_bytes or len(drn_evs) != 1:
            violations.append(
                {
                    "id": "GC_INCOMPLETE",
                    "detail": f"final_drain_only vacuous or invalid: span={drn_sp}, req={drn_req}, matched_events={len(drn_evs)}",
                }
            )
        elif int(drn_evs[0][0]["bytes"]) < drn_req:
            violations.append(
                {
                    "id": "GC_INCOMPLETE",
                    "detail": f"final_drain_only bytes {drn_evs[0][0]['bytes']} < {drn_req}",
                }
            )

    # 6. 時計の直列・実3worker重なり校正
    clock_cal = pm_raw.get("clock_calibration", {})
    hz = require_pos_int(clock_cal.get("hz", 0), "clock_calibration.hz")
    cal_main_tid = clock_cal.get("main_thread_id", pm_raw.get("main_thread_id"))
    serial_a = clock_cal.get("serial_a")
    serial_b = clock_cal.get("serial_b")
    if isinstance(serial_a, dict) and isinstance(serial_b, dict):
        tick_delta_to_ms(serial_a["begin_tick"], serial_a["end_tick"], hz)
        tick_delta_to_ms(serial_b["begin_tick"], serial_b["end_tick"], hz)
        if serial_b["begin_tick"] < serial_a["end_tick"]:
            violations.append({"id": "CLOCK", "detail": "Serial clock calibration overlapped unexpectedly"})
    else:
        violations.append({"id": "CLOCK", "detail": "Missing serial clock calibration spans"})

    par_spans = clock_cal.get("parallel_overlap_spans", [])
    par_res = check_triple_overlap(par_spans, main_thread_id=cal_main_tid)
    if (
        par_res["overlap_steps"] < 1
        or par_res["reserved_only_spans"] > 0
        or par_res["non_actual_job_spans"] > 0
        or par_res["main_thread_spans"] > 0
        or par_res["same_thread_overlap_rejected"] > 0
    ):
        violations.append({"id": "OVERLAP", "detail": f"Parallel 3-worker clock calibration failed: {par_res}"})

    # 7. Native校正 (1->2 MiB 拡張で同時3 MiB以上、40+40=80 MiB 超過検出)
    nat_grow = evaluate_native_events(pm_raw.get("native_calibration_grow_1_to_2_mib", []))
    if not nat_grow["passed"] or nat_grow["total_peak_bytes"] < 3 * 1024 * 1024:
        violations.append({"id": "NATIVE_PEAK", "detail": f"Native 1->2 MiB growth calibration failed: {nat_grow}"})

    nat_limit = int(config["native_gates_bytes"]["calibration_overlap_limit"]["num"])
    nat_overlap_pos = evaluate_native_events(
        pm_raw.get("native_calibration_40_40_sequential", []), limit_bytes=nat_limit
    )
    if not nat_overlap_pos["passed"] or nat_overlap_pos["total_peak_bytes"] >= nat_limit:
        violations.append({"id": "NATIVE_PEAK", "detail": f"Native 40->40 sequential failed: {nat_overlap_pos}"})

    nat_overlap_neg = evaluate_native_events(
        pm_raw.get("native_calibration_40_40_overlap_negative", []), limit_bytes=nat_limit
    )
    if nat_overlap_neg["passed"] or nat_overlap_neg["total_peak_bytes"] < 80 * 1024 * 1024:
        violations.append(
            {"id": "NATIVE_PEAK", "detail": f"Native 40+40 overlap negative was not rejected: {nat_overlap_neg}"}
        )

    return {
        "case_id": pm_raw.get("case_id", "M_CAL_SMALL_WORLD"),
        "passed": len(violations) == 0,
        "capture_rate": f"{matched_sites}/{len(required_sites)}",
        "measured_window": [m_first, m_last],
        "recorded_window": [min_pf, max_pf],
        "total_pathb_events": len(events),
        "unknown_events": unknown_count,
        "unknown_bytes": unknown_bytes,
        "measured_unknown_events": measured_unknown_count,
        "measured_unknown_bytes": measured_unknown_bytes,
        "background_proven_events": bg_count,
        "target_events": target_count,
        "bc_mismatch_frames": bc_mismatch_frames,
        "site_details": site_details,
        "clock_parallel_overlap": par_res,
        "native_grow_peak_bytes": nat_grow["total_peak_bytes"],
        "native_overlap_neg_peak_bytes": nat_overlap_neg["total_peak_bytes"],
        "violations": violations,
    }


def evaluate_benchmark_case(
    raw: dict[str, Any],
    config: dict[str, Any],
    *,
    expected_ticket: dict[str, Any] | None = None,
) -> dict[str, Any]:
    violations: list[dict[str, Any]] = []
    violations.extend(
        validate_identity(
            raw.get("identity"),
            str(raw.get("case_id", "BENCH")),
            expected_ticket=expected_ticket,
            expected_case_id=str(raw.get("case_id", "UNKNOWN")),
        )
    )
    violations.extend(validate_environment(raw.get("environment"), str(raw.get("case_id", "BENCH"))))

    hz = require_pos_int(raw.get("hz", 0), "hz")
    frames = raw.get("frames", [])
    if not frames:
        violations.append({"id": "EVIDENCE", "detail": "No frame rows recorded"})
        return {"case_id": raw.get("case_id", "UNKNOWN"), "passed": False, "violations": violations}

    win = config["windows"]["standard_or_mutation"]
    steady_start = int(win["warmup_steps"]) + 1
    steady_end = int(win["warmup_steps"]) + int(win["steady_steps"])

    expected_pop = raw.get("expected_population", {})
    exp_g = require_int(expected_pop.get("ground", 600), "expected_population.ground")
    exp_s = require_int(expected_pop.get("surface", 250), "expected_population.surface")
    exp_a = require_int(expected_pop.get("air", 150), "expected_population.air")

    metrics_keys = ("outer", "shared", "sync", "ground", "surface", "air")
    steady_series: dict[str, list[Fraction]] = {k: [] for k in metrics_keys}
    all_series: dict[str, list[Fraction]] = {k: [] for k in metrics_keys}
    transform_sync_series: list[Fraction] = []
    step_ids_seen: set[int] = set()

    for idx, fr in enumerate(frames):
        step_id = require_int(fr.get("step_id", 0), f"frames[{idx}].step_id")
        step_ids_seen.add(step_id)
        g_cnt = require_int(fr.get("ground_active", 0), f"frames[{idx}].ground_active")
        s_cnt = require_int(fr.get("surface_active", 0), f"frames[{idx}].surface_active")
        a_cnt = require_int(fr.get("air_active", 0), f"frames[{idx}].air_active")
        if g_cnt != exp_g or s_cnt != exp_s or a_cnt != exp_a:
            violations.append(
                {
                    "id": "POPULATION",
                    "detail": f"Step {step_id} active counts ({g_cnt},{s_cnt},{a_cnt}) != ({exp_g},{exp_s},{exp_a})",
                }
            )
            break

        # TransformSync 必須検査 (同期枠と外側枠の両方へ包含)
        if "transform_sync_begin_tick" not in fr or "transform_sync_end_tick" not in fr:
            violations.append({"id": "SYNC", "detail": f"Step {step_id}: missing transform_sync ticks"})
            continue
        ts_b = require_int(fr["transform_sync_begin_tick"], f"frames[{idx}].transform_sync_begin_tick")
        ts_e = require_int(fr["transform_sync_end_tick"], f"frames[{idx}].transform_sync_end_tick")
        if ts_b <= 0 or ts_e <= 0 or ts_e < ts_b:
            violations.append(
                {"id": "SYNC", "detail": f"Step {step_id}: invalid transform_sync window [{ts_b}, {ts_e}]"}
            )
            continue

        outer_b = require_int(fr["outer_begin_tick"], f"frames[{idx}].outer_begin_tick")
        outer_e = require_int(fr["outer_end_tick"], f"frames[{idx}].outer_end_tick")
        if outer_e < ts_e:
            violations.append(
                {
                    "id": "SYNC",
                    "detail": f"Step {step_id}: outer_end_tick ({outer_e}) < transform_sync_end_tick ({ts_e})",
                }
            )

        if "internal_sync_begin_tick" not in fr or "internal_sync_end_tick" not in fr:
            violations.append({"id": "SYNC", "detail": f"Step {step_id}: missing internal_sync ticks"})
            continue
        is_b = require_int(fr["internal_sync_begin_tick"], f"frames[{idx}].internal_sync_begin_tick")
        is_e = require_int(fr["internal_sync_end_tick"], f"frames[{idx}].internal_sync_end_tick")

        try:
            outer_ms = tick_delta_to_ms(outer_b, outer_e, hz)
            shared_ms = tick_delta_to_ms(fr["shared_begin_tick"], fr["shared_end_tick"], hz)
            int_sync_ms = tick_delta_to_ms(is_b, is_e, hz)
            ts_ms = tick_delta_to_ms(ts_b, ts_e, hz)
            sync_ms = int_sync_ms + ts_ms
            ground_ms = tick_delta_to_ms(fr["ground_begin_tick"], fr["ground_end_tick"], hz)
            surface_ms = tick_delta_to_ms(fr["surface_begin_tick"], fr["surface_end_tick"], hz)
            air_ms = tick_delta_to_ms(fr["air_begin_tick"], fr["air_end_tick"], hz)
        except (KeyError, ValueError) as exc:
            violations.append({"id": "CLOCK", "detail": f"Step {step_id}: {exc}"})
            continue

        transform_sync_series.append(ts_ms)
        per_key = {
            "outer": outer_ms,
            "shared": shared_ms,
            "sync": sync_ms,
            "ground": ground_ms,
            "surface": surface_ms,
            "air": air_ms,
        }
        for k, val_ms in per_key.items():
            all_series[k].append(val_ms)
            if steady_start <= step_id <= steady_end:
                steady_series[k].append(val_ms)

    # 同期対象の対応 (sync_facts) 検証
    sync_facts = raw.get("sync_facts")
    if not isinstance(sync_facts, list) or not sync_facts:
        violations.append({"id": "SYNC", "detail": "Missing sync_facts for TransformSync target correspondence"})
    else:
        modes_by_step: dict[int, set[str]] = {}
        for idx, sf in enumerate(sync_facts):
            st_id = require_int(sf.get("step_id", 0), f"sync_facts[{idx}].step_id")
            mode = str(sf.get("mode", ""))
            exp_c = require_int(sf.get("expected_agent_count", -1), f"sync_facts[{idx}].expected_agent_count")
            syn_c = require_int(sf.get("synced_agent_count", -1), f"sync_facts[{idx}].synced_agent_count")
            mis_c = require_int(sf.get("target_id_mismatch_count", -1), f"sync_facts[{idx}].target_id_mismatch_count")
            modes_by_step.setdefault(st_id, set()).add(mode)
            if syn_c != exp_c or mis_c != 0:
                violations.append(
                    {
                        "id": "SYNC",
                        "detail": f"Step {st_id} mode {mode}: synced={syn_c} != expected={exp_c} or mismatch={mis_c}",
                    }
                )
                break
        for st_id in sorted(step_ids_seen):
            if modes_by_step.get(st_id, set()) != {"Ground", "Surface", "Air"}:
                violations.append(
                    {
                        "id": "SYNC",
                        "detail": f"Step {st_id}: incomplete TransformSync modes {sorted(modes_by_step.get(st_id, set()))}",
                    }
                )
                break

    # 要約との独立再計算照合
    reported = raw.get("reported_summary_ticks")
    recomputed: dict[str, dict[str, str]] = {}
    scale_key = "scale_3000" if (exp_g + exp_s + exp_a) >= 3000 else "scale_1000"
    gates = config["cpu_gates_ms"][scale_key]

    for k in metrics_keys:
        if not steady_series[k] or not all_series[k]:
            violations.append({"id": "EVIDENCE", "detail": f"Missing steady or all series for {k}"})
            continue
        p50 = percentile_ceil_1indexed(steady_series[k], 50, 100)
        p95 = percentile_ceil_1indexed(steady_series[k], 95, 100)
        mx = max(all_series[k])
        recomputed[k] = {
            "p50_ms": fraction_to_float_str(p50, 4),
            "p95_ms": fraction_to_float_str(p95, 4),
            "max_ms": fraction_to_float_str(mx, 4),
        }

        if isinstance(reported, dict) and k in reported:
            rep_p95_ticks = require_int(reported[k].get("p95_ticks", -1), f"reported.{k}.p95_ticks")
            rep_p95_ms = Fraction(rep_p95_ticks * 1000, hz)
            if rep_p95_ms != p95:
                violations.append(
                    {
                        "id": "RAW_SUMMARY",
                        "detail": f"{k} p95 mismatch: reported={rep_p95_ticks} ticks vs recomputed={p95}",
                    }
                )

        g_p95 = gates["p95"][k]
        limit_p95 = Fraction(int(g_p95["num"]), int(g_p95["den"]))
        if not compare_rational(p95, g_p95["op"], limit_p95):
            violations.append(
                {
                    "id": "CPU_LIMIT",
                    "detail": f"{k} p95 {float(p95):.4f} ms failed {g_p95['op']} {float(limit_p95):.4f} ms",
                }
            )

        g_max = gates["max"][k]
        limit_max = Fraction(int(g_max["num"]), int(g_max["den"]))
        if not compare_rational(mx, g_max["op"], limit_max):
            violations.append(
                {
                    "id": "CPU_LIMIT",
                    "detail": f"{k} max {float(mx):.4f} ms failed {g_max['op']} {float(limit_max):.4f} ms",
                }
            )

    if transform_sync_series:
        recomputed["transform_sync"] = {
            "p50_ms": fraction_to_float_str(percentile_ceil_1indexed(transform_sync_series, 50, 100), 4),
            "p95_ms": fraction_to_float_str(percentile_ceil_1indexed(transform_sync_series, 95, 100), 4),
            "max_ms": fraction_to_float_str(max(transform_sync_series), 4),
        }

    # 三重並列重なりチェック (実Job + 3つの異なる非メインworkerスレッド)
    spans = raw.get("mode_spans", [])
    overlap = check_triple_overlap(spans, main_thread_id=raw.get("main_thread_id"))
    if overlap["reserved_only_spans"] > 0 or overlap["non_actual_job_spans"] > 0:
        violations.append(
            {
                "id": "OVERLAP",
                "detail": f"Invalid non-actual or reserved spans: {overlap}",
            }
        )
    if overlap["overlap_steps"] == 0:
        violations.append(
            {
                "id": "PARALLEL_MISSING",
                "detail": f"0/{len(frames)} steps had 3-distinct-worker real job overlap (overlap={overlap})",
            }
        )

    # GC チェック
    gc_res = evaluate_gc_bc(
        raw.get("path_c_frames", []),
        raw.get("path_b_events"),
        require_b=bool(raw.get("require_profiler_b", False)),
        allow_target_gc=False,
    )
    violations.extend(gc_res["violations"])

    return {
        "case_id": raw.get("case_id", "UNKNOWN"),
        "passed": len(violations) == 0,
        "hz": hz,
        "frame_count": len(frames),
        "steady_count": len(steady_series["outer"]),
        "recomputed_ms": recomputed,
        "overlap": overlap,
        "gc": {
            "c_total_bytes": gc_res.get("c_total_bytes", 0),
            "c_total_count": gc_res.get("c_total_count", 0),
            "target_bytes": gc_res.get("target_bytes", 0),
            "unknown_bytes": gc_res.get("unknown_bytes", 0),
        },
        "first_failure": violations[0] if violations else None,
        "violations": violations,
    }


def evaluate_h_case(
    h_raw: dict[str, Any],
    pb_raw: dict[str, Any],
    config: dict[str, Any],
    *,
    expected_ticket: dict[str, Any] | None = None,
) -> dict[str, Any]:
    """HのPath-B生イベント・マーカー実在・全返値配列から独立判定する。マーカー欠落は0 B合格にしない。"""
    violations: list[dict[str, Any]] = []
    violations.extend(
        validate_identity(
            h_raw.get("identity"),
            "H_EDITMODE_BENCH",
            expected_ticket=expected_ticket,
            expected_case_id=str(h_raw.get("case_id", "H_EDITMODE_BENCH")),
        )
    )
    violations.extend(validate_environment(h_raw.get("environment"), "H_EDITMODE_BENCH"))

    gc_gates = config["gc_gates"]
    required_markers = ("HpaStar.EmptySolve", "HpaStar.Solve20", "HpaStar.EmptyChannel", "HpaStar.Channel1000")

    markers: list[dict[str, Any]] = pb_raw.get("markers", [])
    events: list[dict[str, Any]] = pb_raw.get("events", [])
    marker_counts: dict[str, int] = {m: 0 for m in required_markers}
    for mk in markers:
        name = str(mk.get("name", ""))
        if name in marker_counts:
            marker_counts[name] += 1

    missing_markers = [m for m, cnt in marker_counts.items() if cnt == 0]
    if missing_markers:
        violations.append(
            {
                "id": "GC_INCOMPLETE",
                "detail": f"H required Path-B markers missing: {missing_markers}",
            }
        )

    # Path-B生イベントから4マーカー配下の割当を独立再集計
    marker_bytes: dict[str, int] = {m: 0 for m in required_markers}
    marker_allocs: dict[str, int] = {m: 0 for m in required_markers}
    for idx, ev in enumerate(events):
        ev_b = require_int(ev.get("bytes", 0), f"h_pathb.events[{idx}].bytes")
        chain = str(ev.get("parent_chain", ""))
        for m in required_markers:
            if m in chain:
                marker_bytes[m] += ev_b
                marker_allocs[m] += 1
                break

    if marker_bytes["HpaStar.EmptySolve"] != 0 or marker_allocs["HpaStar.EmptySolve"] != 0:
        violations.append(
            {
                "id": "GC_TARGET",
                "detail": f"H EmptySolve control allocated {marker_bytes['HpaStar.EmptySolve']} B",
            }
        )
    if marker_bytes["HpaStar.EmptyChannel"] != 0 or marker_allocs["HpaStar.EmptyChannel"] != 0:
        violations.append(
            {
                "id": "GC_TARGET",
                "detail": f"H EmptyChannel control allocated {marker_bytes['HpaStar.EmptyChannel']} B",
            }
        )

    solve_b = marker_bytes["HpaStar.Solve20"]
    ch_b = marker_bytes["HpaStar.Channel1000"]
    lim_solve = Fraction(int(gc_gates["h_solve_20_max_bytes"]["num"]), int(gc_gates["h_solve_20_max_bytes"]["den"]))
    lim_ch = Fraction(int(gc_gates["h_channel_1000_max_bytes"]["num"]), int(gc_gates["h_channel_1000_max_bytes"]["den"]))
    if not compare_rational(Fraction(solve_b, 1), gc_gates["h_solve_20_max_bytes"]["op"], lim_solve):
        violations.append({"id": "GC_TARGET", "detail": f"H Solve 20 calls {solve_b} B >= {lim_solve}"})
    if not compare_rational(Fraction(ch_b, 1), gc_gates["h_channel_1000_max_bytes"]["op"], lim_ch):
        violations.append({"id": "GC_TARGET", "detail": f"H TryFindChannel 1000 calls {ch_b} B >= {lim_ch}"})

    # 全返値配列の独立検証 (自己申告の真偽値を使わない)
    solve_returns = h_raw.get("solve_returns")
    if not isinstance(solve_returns, list) or len(solve_returns) != 20:
        violations.append(
            {
                "id": "EVIDENCE",
                "detail": f"H solve_returns must contain 20 entries (got {len(solve_returns) if isinstance(solve_returns, list) else 'missing'})",
            }
        )
    else:
        for i, sr in enumerate(solve_returns):
            if str(sr.get("status", "")) != "Complete" or require_int(sr.get("waypoint_count", 0), f"solve_returns[{i}].waypoint_count") < 3:
                violations.append({"id": "EVIDENCE", "detail": f"H solve_returns[{i}] invalid: {sr}"})
                break

    channel_returns = h_raw.get("channel_returns")
    if not isinstance(channel_returns, list) or len(channel_returns) != 1000:
        violations.append(
            {
                "id": "EVIDENCE",
                "detail": f"H channel_returns must contain 1000 entries (got {len(channel_returns) if isinstance(channel_returns, list) else 'missing'})",
            }
        )
    else:
        for i, cr in enumerate(channel_returns):
            if cr.get("found") is not True or require_int(cr.get("chunk_count", 0), f"channel_returns[{i}].chunk_count") <= 0:
                violations.append({"id": "EVIDENCE", "detail": f"H channel_returns[{i}] invalid: {cr}"})
                break

    return {
        "case_id": h_raw.get("case_id", "H_EDITMODE_BENCH"),
        "passed": len(violations) == 0,
        "marker_counts": marker_counts,
        "empty_solve_bytes": marker_bytes["HpaStar.EmptySolve"],
        "empty_channel_bytes": marker_bytes["HpaStar.EmptyChannel"],
        "solve_20_bytes": solve_b,
        "channel_1000_bytes": ch_b,
        "solve_returns_count": len(solve_returns) if isinstance(solve_returns, list) else 0,
        "channel_returns_count": len(channel_returns) if isinstance(channel_returns, list) else 0,
        "legacy_quarantine": config["legacy_quarantine"]["h_try_find_channel_bytes_per_call"],
        "violations": violations,
    }


def evaluate_ticket(ticket_path: Path, config_path: Path) -> dict[str, Any]:
    violations: list[dict[str, Any]] = []
    config = load_strict_json(config_path)
    ticket = load_strict_json(ticket_path)

    # 実行票の必須同定項目を検証
    expected_cfg_sha = sha256_file(config_path)
    if ticket.get("config_sha256") != expected_cfg_sha:
        violations.append(
            {
                "id": "EVIDENCE",
                "detail": f"config_sha256 mismatch: ticket={ticket.get('config_sha256')} actual={expected_cfg_sha}",
            }
        )
    if not isinstance(ticket.get("run_id"), str) or not str(ticket.get("run_id")).strip():
        violations.append({"id": "EVIDENCE", "detail": "ticket.run_id missing or empty"})
    cand_sha = str(ticket.get("candidate_sha", ""))
    if not SHA40_RE.match(cand_sha):
        violations.append({"id": "EVIDENCE", "detail": f"ticket.candidate_sha invalid SHA-1: {cand_sha!r}"})
    try:
        require_pos_int(ticket.get("trial"), "ticket.trial")
        require_int(ticket.get("seed"), "ticket.seed")
        sched_cnt = require_pos_int(ticket.get("scheduled_count"), "ticket.scheduled_count")
        if sched_cnt != len(ticket.get("cases", [])):
            violations.append(
                {
                    "id": "CASE_SET",
                    "detail": f"ticket.scheduled_count={sched_cnt} != len(cases)={len(ticket.get('cases', []))}",
                }
            )
    except ValueError as exc:
        violations.append({"id": "EVIDENCE", "detail": str(exc)})
    if not isinstance(ticket.get("comparison_set"), str) or not str(ticket.get("comparison_set")).strip():
        violations.append({"id": "EVIDENCE", "detail": "ticket.comparison_set missing or empty"})
    violations.extend(validate_environment(ticket.get("environment"), "ticket"))

    base_dir = ticket_path.parent
    case_results: list[dict[str, Any]] = []
    for entry in ticket.get("cases", []):
        case_id = str(entry["case_id"])
        role = str(entry["role"])
        raw_path = (base_dir / entry["raw_path"]).resolve()
        xml_path = (base_dir / entry["unity_xml_path"]).resolve()

        xml_info = parse_unity_xml(xml_path)
        if not xml_info.get("exists"):
            violations.append({"id": "EVIDENCE", "detail": f"{case_id}: {xml_info.get('error')}"})
            continue
        if xml_info["skipped"] > 0 or xml_info["inconclusive"] > 0 or xml_info["total"] == 0:
            violations.append({"id": "CASE_SET", "detail": f"{case_id}: XML invalid counts {xml_info}"})

        if not raw_path.exists():
            violations.append({"id": "EVIDENCE", "detail": f"{case_id}: raw file missing {raw_path}"})
            continue

        raw_data = load_strict_json(raw_path)
        if role in ("calibration", "h_causal_check"):
            pb_rel = entry.get("pathb_extracted_path")
            if not pb_rel:
                violations.append({"id": "EVIDENCE", "detail": f"{case_id}: pathb_extracted_path missing"})
                continue
            pb_path = (base_dir / pb_rel).resolve()
            if not pb_path.exists():
                violations.append({"id": "EVIDENCE", "detail": f"{case_id}: pathb file missing {pb_path}"})
                continue
            pb_data = load_strict_json(pb_path)
            if role == "calibration":
                res = evaluate_calibration(raw_data, pb_data, config, expected_ticket=ticket)
            else:
                res = evaluate_h_case(raw_data, pb_data, config, expected_ticket=ticket)
        else:
            res = evaluate_benchmark_case(raw_data, config, expected_ticket=ticket)

        # 環境の別版混在チェック
        t_env = ticket.get("environment", {})
        c_env = raw_data.get("environment", {})
        if isinstance(t_env, dict) and isinstance(c_env, dict):
            for ek in ("unity_version", "burst_enabled", "safety_checks"):
                if ek in t_env and ek in c_env and t_env[ek] != c_env[ek]:
                    res["violations"].append(
                        {
                            "id": "EVIDENCE",
                            "detail": f"{case_id}: environment.{ek}={c_env[ek]!r} != ticket {t_env[ek]!r}",
                        }
                    )
                    res["passed"] = False

        res["role"] = role
        res["unity_xml"] = {
            "total": xml_info["total"],
            "passed": xml_info["passed"],
            "failed": xml_info["failed"],
            "skipped": xml_info["skipped"],
        }
        case_results.append(res)

    return {
        "ticket_path": str(ticket_path),
        "run_id": ticket.get("run_id"),
        "candidate_sha": ticket.get("candidate_sha"),
        "config_sha256": expected_cfg_sha,
        "legacy_quarantine": config["legacy_quarantine"],
        "ticket_violations": violations,
        "cases": case_results,
    }


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Pathfinding群衆 軽量案 独立判定器")
    parser.add_argument("--config", required=True, type=Path, help="規則設定JSON")
    parser.add_argument("--ticket", required=True, type=Path, help="実行票JSON")
    parser.add_argument("--out", type=Path, help="判定結果JSON出力先")
    args = parser.parse_args(argv)

    try:
        report = evaluate_ticket(args.ticket, args.config)
    except (StrictJsonError, ValueError, KeyError) as exc:
        err_report = {"fatal_violation": {"id": "EVIDENCE", "detail": str(exc)}}
        output_text = json.dumps(err_report, ensure_ascii=False, indent=2)
        if args.out:
            args.out.write_text(output_text + "\n", encoding="utf-8")
        print(output_text)
        return 2

    output_text = json.dumps(report, ensure_ascii=False, indent=2)
    if args.out:
        args.out.write_text(output_text + "\n", encoding="utf-8")
    print(output_text)

    if report["ticket_violations"]:
        return 1
    for c in report["cases"]:
        if c["role"] in ("calibration", "h_causal_check") and not c["passed"]:
            return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
