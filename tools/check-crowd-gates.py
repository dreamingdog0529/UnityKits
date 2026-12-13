#!/usr/bin/env python3
"""Pathfinding群衆 軽量案 独立判定器。

生整数tick・バイト数・件数・集合・経路B/C採取結果・Unity XMLから独立再計算し、
重複キー・欠落・負値・時計逆転・GC帰属・Nativeピーク・CPU分位を有理数交差積で判定する。
"""

from __future__ import annotations

import argparse
from fractions import Fraction
import hashlib
import json
import math
from pathlib import Path
import sys
from typing import Any
import xml.etree.ElementTree as ET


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


def compare_rational(lhs: Fraction, op: str, rhs: Fraction) -> bool:
    # 交差積と等価な厳密有理数比較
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
    # ceil((pct_num * n) / pct_den)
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
            violations.append({"id": "EVIDENCE", "detail": f"Native event order non-monotonic at {idx}: {order} <= {prev_order}"})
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
                violations.append({"id": "NATIVE_PEAK", "detail": f"Double or unknown free for physical_id {physical_id}"})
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
    """経路C(確定フレームGC)と経路B(全スレッド生GC.Alloc)を突合し帰属判定する。"""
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
                attribution = str(ev["attribution"])
            except (KeyError, ValueError) as exc:
                violations.append({"id": "GC_INCOMPLETE", "detail": str(exc)})
                continue
            b_by_frame.setdefault(frame, [0, 0])
            b_by_frame[frame][0] += ev_bytes
            b_by_frame[frame][1] += 1

            if attribution in ("target_main", "target_job"):
                target_bytes += ev_bytes
                target_count += 1
            elif attribution == "background_proven":
                # 背景認定は対象外親・スタック根拠が必須
                if not ev.get("proven_external_parent"):
                    unknown_bytes += ev_bytes
                    unknown_count += 1
                    violations.append(
                        {
                            "id": "GC_UNKNOWN",
                            "detail": f"Background attribution lacks proven_external_parent at frame {frame}",
                        }
                    )
                else:
                    background_bytes += ev_bytes
                    background_count += 1
            else:
                unknown_bytes += ev_bytes
                unknown_count += 1
                violations.append(
                    {
                        "id": "GC_UNKNOWN",
                        "detail": f"Unattributed GC.Alloc ({ev_bytes} B) at frame {frame}",
                    }
                )

        # C と B のフレーム単位一対一突合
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


def check_triple_overlap(spans: list[dict[str, Any]]) -> dict[str, Any]:
    """Ground / Surface / Air の実働spanの三重重なりを独立判定する。予約のみのspanは拒否する。"""
    by_step: dict[int, dict[str, list[tuple[int, int]]]] = {}
    reserved_only_count = 0
    for s in spans:
        cat = str(s.get("category", ""))
        if cat not in ("Ground", "Surface", "Air"):
            continue
        if bool(s.get("is_reserved_only", False)) or not bool(s.get("executed", True)):
            reserved_only_count += 1
            continue
        step_id = require_int(s["step_id"], "span.step_id")
        b = require_int(s["begin_tick"], "span.begin_tick")
        e = require_int(s["end_tick"], "span.end_tick")
        if e < b:
            raise ValueError(f"CLOCK: span end_tick ({e}) < begin_tick ({b})")
        by_step.setdefault(step_id, {}).setdefault(cat, []).append((b, e))

    overlap_steps = 0
    total_tri_steps = 0
    for step_id, cats in by_step.items():
        if not ("Ground" in cats and "Surface" in cats and "Air" in cats):
            continue
        total_tri_steps += 1
        found = False
        for gb, ge in cats["Ground"]:
            for sb, se in cats["Surface"]:
                lo2 = max(gb, sb)
                hi2 = min(ge, se)
                if hi2 <= lo2:
                    continue
                for ab, ae in cats["Air"]:
                    if min(hi2, ae) > max(lo2, ab):
                        found = True
                        break
                if found:
                    break
            if found:
                break
        if found:
            overlap_steps += 1

    return {
        "total_tri_steps": total_tri_steps,
        "overlap_steps": overlap_steps,
        "reserved_only_spans": reserved_only_count,
    }


def evaluate_calibration(raw: dict[str, Any], config: dict[str, Any]) -> dict[str, Any]:
    violations: list[dict[str, Any]] = []
    cal_cfg = config["calibration"]
    required_sites = list(cal_cfg["required_injection_sites"])
    payload_bytes = int(cal_cfg["injection_payload_bytes"])

    # 1. 無割当5回
    zero_loops = raw.get("zero_alloc_loops", [])
    if len(zero_loops) < int(cal_cfg["zero_alloc_control_loops"]):
        violations.append({"id": "GC_INCOMPLETE", "detail": f"Expected >= {cal_cfg['zero_alloc_control_loops']} zero_alloc_loops, got {len(zero_loops)}"})
    for idx, z in enumerate(zero_loops):
        zb = require_int(z["bytes"], f"zero_alloc_loops[{idx}].bytes")
        zc = require_int(z["count"], f"zero_alloc_loops[{idx}].count")
        if zb != 0 or zc != 0:
            violations.append({"id": "GC_TARGET", "detail": f"Zero-alloc loop {idx} allocated {zb} B ({zc} allocs)"})

    # 2. 単発割当 (4096 B, 64 B)
    single_probes = raw.get("single_alloc_probes", [])
    expected_sizes = list(cal_cfg["single_alloc_probes_bytes"])
    found_sizes: list[int] = []
    for idx, p in enumerate(single_probes):
        req_b = require_pos_int(p["requested_bytes"], f"single_alloc_probes[{idx}].requested_bytes")
        c_b = require_int(p["c_bytes"], f"single_alloc_probes[{idx}].c_bytes")
        c_n = require_int(p["c_count"], f"single_alloc_probes[{idx}].c_count")
        b_b = require_int(p["b_bytes"], f"single_alloc_probes[{idx}].b_bytes")
        b_n = require_int(p["b_count"], f"single_alloc_probes[{idx}].b_count")
        found_sizes.append(req_b)
        if c_b < req_b or c_n < 1 or b_b != c_b or b_n != c_n:
            violations.append(
                {
                    "id": "GC_INCOMPLETE",
                    "detail": f"Single probe {req_b}B mismatch: C=({c_b}B,{c_n}) B=({b_b}B,{b_n})",
                }
            )
    if sorted(found_sizes) != sorted(expected_sizes):
        violations.append({"id": "GC_INCOMPLETE", "detail": f"Single probe sizes {found_sizes} != expected {expected_sizes}"})

    # 3. 7箇所注入の捕捉率100%・不明0・重複0・欠落0
    injections = raw.get("site_injections", [])
    seen_sites: dict[str, int] = {}
    matched_sites = 0
    for idx, inj in enumerate(injections):
        site = str(inj.get("site", ""))
        seen_sites[site] = seen_sites.get(site, 0) + 1
        fired = require_int(inj.get("fired_count", 0), f"site_injections[{idx}].fired_count")
        b_bytes = require_int(inj.get("b_bytes", 0), f"site_injections[{idx}].b_bytes")
        b_count = require_int(inj.get("b_count", 0), f"site_injections[{idx}].b_count")
        c_bytes = require_int(inj.get("c_bytes", 0), f"site_injections[{idx}].c_bytes")
        c_count = require_int(inj.get("c_count", 0), f"site_injections[{idx}].c_count")
        span_matched = bool(inj.get("span_id_matched", False))
        thread_ok = bool(inj.get("thread_kind_valid", False))
        observer_gc = require_int(inj.get("observer_target_gc_bytes", 0), f"site_injections[{idx}].observer_target_gc_bytes")

        if observer_gc != 0:
            violations.append({"id": "GC_TARGET", "detail": f"Observer allocated {observer_gc} B during site {site}"})
        if fired != 1:
            violations.append({"id": "PROBE_SITE", "detail": f"Site {site} fired_count={fired} (expected 1)"})
            continue
        if not span_matched or not thread_ok:
            violations.append({"id": "PROBE_SITE", "detail": f"Site {site} span_matched={span_matched}, thread_ok={thread_ok}"})
            continue
        if b_bytes < payload_bytes or b_count < 1:
            violations.append({"id": "GC_INCOMPLETE", "detail": f"Site {site} Path-B missed injection: {b_bytes}B/{b_count}"})
            continue
        if c_bytes < b_bytes or c_count < b_count:
            violations.append({"id": "GC_INCOMPLETE", "detail": f"Site {site} Path-C < Path-B: C=({c_bytes}B,{c_count}) B=({b_bytes}B,{b_count})"})
            continue
        matched_sites += 1

    missing_sites = [s for s in required_sites if seen_sites.get(s, 0) == 0]
    duplicate_sites = [s for s, cnt in seen_sites.items() if cnt > 1]
    unknown_sites = [s for s in seen_sites if s not in required_sites]
    if missing_sites:
        violations.append({"id": "PROBE_SITE", "detail": f"Missing injection sites: {missing_sites}"})
    if duplicate_sites:
        violations.append({"id": "PROBE_SITE", "detail": f"Duplicate injection sites: {duplicate_sites}"})
    if unknown_sites:
        violations.append({"id": "PROBE_SITE", "detail": f"Unknown injection sites: {unknown_sites}"})

    # 4. 背景・遅延回収・最終回収の対照
    controls = raw.get("gc_controls", {})
    for key in ("background_only", "delayed_job_before_harvest", "final_drain_only"):
        ctrl = controls.get(key)
        if not isinstance(ctrl, dict) or not bool(ctrl.get("captured_bc_consistent", False)):
            violations.append({"id": "GC_INCOMPLETE", "detail": f"GC control {key!r} failed or missing"})

    # 5. 時計の直列・実重なり校正
    clock_cal = raw.get("clock_calibration", {})
    hz = require_pos_int(clock_cal.get("hz", 0), "clock_calibration.hz")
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
    par_res = check_triple_overlap(par_spans)
    if par_res["overlap_steps"] < 1 or par_res["reserved_only_spans"] > 0:
        violations.append({"id": "OVERLAP", "detail": f"Parallel clock calibration failed: {par_res}"})

    # 6. Native校正 (1->2 MiB 拡張で同時3 MiB以上、40+40=80 MiB 超過検出)
    nat_grow = evaluate_native_events(raw.get("native_calibration_grow_1_to_2_mib", []))
    if not nat_grow["passed"] or nat_grow["total_peak_bytes"] < 3 * 1024 * 1024:
        violations.append({"id": "NATIVE_PEAK", "detail": f"Native 1->2 MiB growth calibration failed: {nat_grow}"})

    nat_limit = int(config["native_gates_bytes"]["calibration_overlap_limit"]["num"])
    nat_overlap_pos = evaluate_native_events(raw.get("native_calibration_40_40_sequential", []), limit_bytes=nat_limit)
    if not nat_overlap_pos["passed"] or nat_overlap_pos["total_peak_bytes"] >= nat_limit:
        violations.append({"id": "NATIVE_PEAK", "detail": f"Native 40->40 sequential failed: {nat_overlap_pos}"})

    nat_overlap_neg = evaluate_native_events(raw.get("native_calibration_40_40_overlap_negative", []), limit_bytes=nat_limit)
    if nat_overlap_neg["passed"] or nat_overlap_neg["total_peak_bytes"] < 80 * 1024 * 1024:
        violations.append({"id": "NATIVE_PEAK", "detail": f"Native 40+40 overlap negative was not rejected: {nat_overlap_neg}"})

    capture_rate_num = matched_sites
    capture_rate_den = len(required_sites)
    return {
        "case_id": raw.get("case_id", "M_CAL_SMALL_WORLD"),
        "passed": len(violations) == 0,
        "capture_rate": f"{capture_rate_num}/{capture_rate_den}",
        "native_grow_peak_bytes": nat_grow["total_peak_bytes"],
        "native_overlap_neg_peak_bytes": nat_overlap_neg["total_peak_bytes"],
        "violations": violations,
    }


def evaluate_benchmark_case(raw: dict[str, Any], config: dict[str, Any]) -> dict[str, Any]:
    violations: list[dict[str, Any]] = []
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

    for idx, fr in enumerate(frames):
        step_id = require_int(fr.get("step_id", 0), f"frames[{idx}].step_id")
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

        for k in metrics_keys:
            b_key = f"{k}_begin_tick"
            e_key = f"{k}_end_tick"
            try:
                ms = tick_delta_to_ms(fr[b_key], fr[e_key], hz)
            except (KeyError, ValueError) as exc:
                violations.append({"id": "CLOCK", "detail": f"Step {step_id} {k}: {exc}"})
                continue
            all_series[k].append(ms)
            if steady_start <= step_id <= steady_end:
                steady_series[k].append(ms)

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

    # 三重並列重なりチェック
    spans = raw.get("mode_spans", [])
    overlap = check_triple_overlap(spans)
    if overlap["reserved_only_spans"] > 0:
        violations.append({"id": "OVERLAP", "detail": f"Reserved-only spans found: {overlap['reserved_only_spans']}"})
    if overlap["total_tri_steps"] > 0 and overlap["overlap_steps"] == 0:
        violations.append(
            {
                "id": "PARALLEL_MISSING",
                "detail": f"0/{overlap['total_tri_steps']} steps had Ground/Surface/Air real overlap (sequential execution)",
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


def evaluate_h_case(raw: dict[str, Any], config: dict[str, Any]) -> dict[str, Any]:
    violations: list[dict[str, Any]] = []
    gc_gates = config["gc_gates"]

    empty_solve_b = require_int(raw["empty_solve_bytes"], "empty_solve_bytes")
    empty_solve_n = require_int(raw["empty_solve_count"], "empty_solve_count")
    empty_ch_b = require_int(raw["empty_channel_bytes"], "empty_channel_bytes")
    empty_ch_n = require_int(raw["empty_channel_count"], "empty_channel_count")
    if empty_solve_b != 0 or empty_solve_n != 0 or empty_ch_b != 0 or empty_ch_n != 0:
        violations.append({"id": "GC_TARGET", "detail": "H empty control loop allocated non-zero GC"})

    solve_b = require_int(raw["solve_20_bytes"], "solve_20_bytes")
    ch_b = require_int(raw["channel_1000_bytes"], "channel_1000_bytes")

    lim_solve = Fraction(int(gc_gates["h_solve_20_max_bytes"]["num"]), int(gc_gates["h_solve_20_max_bytes"]["den"]))
    lim_ch = Fraction(int(gc_gates["h_channel_1000_max_bytes"]["num"]), int(gc_gates["h_channel_1000_max_bytes"]["den"]))
    if not compare_rational(Fraction(solve_b, 1), gc_gates["h_solve_20_max_bytes"]["op"], lim_solve):
        violations.append({"id": "GC_TARGET", "detail": f"H Solve 20 calls {solve_b} B >= {lim_solve}"})
    if not compare_rational(Fraction(ch_b, 1), gc_gates["h_channel_1000_max_bytes"]["op"], lim_ch):
        violations.append({"id": "GC_TARGET", "detail": f"H TryFindChannel 1000 calls {ch_b} B >= {lim_ch}"})

    if not bool(raw.get("all_returns_verified", False)):
        violations.append({"id": "EVIDENCE", "detail": "H return values not fully verified"})
    if not bool(raw.get("profiler_b_causal_verified", False)):
        violations.append({"id": "GC_INCOMPLETE", "detail": "H Path-B causal verification missing or failed"})

    return {
        "case_id": raw.get("case_id", "H_EDITMODE_BENCH"),
        "passed": len(violations) == 0,
        "solve_20_bytes": solve_b,
        "channel_1000_bytes": ch_b,
        "legacy_quarantine": config["legacy_quarantine"]["h_try_find_channel_bytes_per_call"],
        "violations": violations,
    }


def evaluate_ticket(ticket_path: Path, config_path: Path) -> dict[str, Any]:
    violations: list[dict[str, Any]] = []
    config = load_strict_json(config_path)
    ticket = load_strict_json(ticket_path)

    expected_cfg_sha = sha256_file(config_path)
    if ticket.get("config_sha256") != expected_cfg_sha:
        violations.append(
            {
                "id": "EVIDENCE",
                "detail": f"config_sha256 mismatch: ticket={ticket.get('config_sha256')} actual={expected_cfg_sha}",
            }
        )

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
        if role == "calibration":
            res = evaluate_calibration(raw_data, config)
        elif role == "h_causal_check":
            res = evaluate_h_case(raw_data, config)
        else:
            res = evaluate_benchmark_case(raw_data, config)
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
    # calibration と h_causal_check が落ちたら非0、stage1_diagnostic の本体未達は診断として別扱い
    for c in report["cases"]:
        if c["role"] in ("calibration", "h_causal_check") and not c["passed"]:
            return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
