#!/usr/bin/env python3
"""Independent verifier for Pathfinding crowd gates (Phase M complete implementation).

Enforces:
- Strict JSON parsing (rejects duplicate keys at any nesting level, NaN/Infinity, truncation)
- Exact integer tick / integer byte / cross-multiplied ratio comparisons (< vs <=)
- Raw sample recalculation with 1-based ceil(p * N) order statistics
- W0-4a row-array schema verification (no duplicate keys, required shape/thickness/voxel/phase/gaps/cross)
- Environment variable output-dir enforcement (rejects unspecified env vars for formal judgments)
- Clock interval union, worker parallel overlap, GC probe validity (warmup/apply/drain/worker),
  memory peak & borrow accounting, real-behavior invariants, and conditional W0-7 trigger verification
- Multi-violation accumulation (never stops at first violation)
- Three-stage gating (--stage candidate | review | land) so V and Z never circularly depend
"""

from __future__ import annotations

import argparse
import hashlib
import json
import math
import os
import sys
from fractions import Fraction
from typing import Any, Dict, List, Sequence, Tuple

BYTES_PER_MIB = 1048576

MEMORY_BUDGETS_BYTES: Dict[str, Dict[str, Tuple[int, str]]] = {
    "Tier1Budget64MiB": {
        "total": (64 * BYTES_PER_MIB, "<"),
        "shared": (22 * BYTES_PER_MIB, "<="),
        "ground": (14 * BYTES_PER_MIB, "<="),
        "surface": (18 * BYTES_PER_MIB, "<="),
        "air": (6 * BYTES_PER_MIB, "<="),
        "ground_static": (6 * BYTES_PER_MIB, "<="),
        "ground_lru_bytes": (8 * BYTES_PER_MIB, "<="),
        "ground_lru_tiles": (512, "<="),
        "shared_other": (6 * BYTES_PER_MIB, "<="),
    },
    "Tier2Budget128MiB": {
        "total": (128 * BYTES_PER_MIB, "<"),
        "shared": (52 * BYTES_PER_MIB, "<="),
        "ground": (28 * BYTES_PER_MIB, "<="),
        "surface": (20 * BYTES_PER_MIB, "<="),
        "air": (12 * BYTES_PER_MIB, "<="),
        "ground_static": (12 * BYTES_PER_MIB, "<="),
        "ground_lru_bytes": (16 * BYTES_PER_MIB, "<="),
        "ground_lru_tiles": (1024, "<="),
        "shared_other": (6784 * 1024, "<="),
    },
    "Tier3BandABudget128MiB": {
        "total": (128 * BYTES_PER_MIB, "<"),
        "shared": (64 * BYTES_PER_MIB, "<="),
        "ground": (24 * BYTES_PER_MIB, "<="),
        "surface": (20 * BYTES_PER_MIB, "<="),
        "air": (12 * BYTES_PER_MIB, "<="),
        "ground_static": (10 * BYTES_PER_MIB, "<="),
        "ground_lru_bytes": (14 * BYTES_PER_MIB, "<="),
        "ground_lru_tiles": (1024, "<="),
        "shared_other": (6 * BYTES_PER_MIB, "<="),
    },
    "Tier3BandBBudget128MiB": {
        "total": (128 * BYTES_PER_MIB, "<"),
        "shared": (72 * BYTES_PER_MIB, "<"),
        "ground": (22 * BYTES_PER_MIB, "<="),
        "surface": (18 * BYTES_PER_MIB, "<="),
        "air": (12 * BYTES_PER_MIB, "<="),
        "ground_static": (10 * BYTES_PER_MIB, "<="),
        "ground_lru_bytes": (12 * BYTES_PER_MIB, "<="),
        "ground_lru_tiles": (896, "<="),
        "shared_other": (6 * BYTES_PER_MIB, "<="),
    },
}

UNIT_P95_STANDARD_1000: Dict[str, Tuple[Fraction, str]] = {
    "shared_p95_ms": (Fraction("0.35"), "<="),
    "sync_p95_ms": (Fraction("0.20"), "<="),
    "ground_p95_ms": (Fraction("1.65"), "<="),
    "surface_p95_ms": (Fraction("0.95"), "<="),
    "air_p95_ms": (Fraction("0.50"), "<="),
}

UNIT_MAX_STANDARD_1000: Dict[str, Tuple[Fraction, str]] = {
    "shared_max_ms": (Fraction("0.50"), "<="),
    "sync_max_ms": (Fraction("0.30"), "<="),
    "ground_max_ms": (Fraction("2.40"), "<="),
    "surface_max_ms": (Fraction("1.50"), "<="),
    "air_max_ms": (Fraction("1.10"), "<="),
}

DESTRUCTION_LIMITS_MS: Dict[str, Tuple[Fraction, str]] = {
    "destruction_frame0_total_ms": (Fraction("7.90"), "<="),
    "destruction_frame0_delta_ms": (Fraction("4.40"), "<="),
    "destruction_followup_total_ms": (Fraction("7.60"), "<="),
    "destruction_followup_delta_ms": (Fraction("4.10"), "<="),
    "destruction_normal_portion_ms": (Fraction("3.50"), "<="),
    "destruction_occupancy_ms": (Fraction("0.30"), "<="),
    "destruction_sync_ms": (Fraction("0.10"), "<="),
    "destruction_chamfer_ms": (Fraction("1.45"), "<="),
    "destruction_ground_ms": (Fraction("0.90"), "<="),
    "destruction_surface_ms": (Fraction("0.95"), "<="),
    "destruction_air_ms": (Fraction("0.70"), "<="),
}

W0_4A_REQUIRED_FIELDS = ("shape", "thickness", "voxel_size", "phase", "gaps", "cross")


class StrictJsonError(ValueError):
    pass


def _reject_duplicate_keys(pairs: List[Tuple[str, Any]]) -> Dict[str, Any]:
    obj: Dict[str, Any] = {}
    for k, v in pairs:
        if k in obj:
            raise StrictJsonError(f"Duplicate JSON key detected: {k!r}")
        obj[k] = v
    return obj


def _reject_non_finite_constant(token: str) -> Any:
    raise StrictJsonError(f"Non-finite JSON constant not allowed: {token!r}")


def load_strict_json(path: str) -> Any:
    with open(path, "r", encoding="utf-8") as f:
        text = f.read()
    return parse_strict_json(text)


def parse_strict_json(text: str) -> Any:
    return json.loads(
        text,
        object_pairs_hook=_reject_duplicate_keys,
        parse_constant=_reject_non_finite_constant,
    )


def sha256_file(path: str) -> str:
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(65536), b""):
            h.update(chunk)
    return h.hexdigest()


def check_threshold(actual: Fraction, limit: Fraction, op: str) -> bool:
    if op == "<":
        return actual < limit
    if op == "<=":
        return actual <= limit
    if op == "==":
        return actual == limit
    if op == ">=":
        return actual >= limit
    if op == ">":
        return actual > limit
    raise ValueError(f"Unsupported operator: {op}")


def percentile_exact(values: Sequence[int], p_num: int, p_den: int) -> int:
    """1-based ceil(p * N) order statistic on ascending sorted integer samples."""
    if not values:
        raise ValueError("Empty sample series")
    ordered = sorted(values)
    n = len(ordered)
    rank = (p_num * n + p_den - 1) // p_den
    idx = max(1, min(n, rank)) - 1
    return ordered[idx]


def ticks_to_ms_fraction(ticks: int, tick_frequency: int) -> Fraction:
    if tick_frequency <= 0:
        raise ValueError("tick_frequency must be positive")
    return Fraction(ticks * 1000, tick_frequency)


def to_exact_fraction(value: Any, label: str, violations: List[str]) -> Fraction | None:
    if isinstance(value, bool) or not isinstance(value, (int, float)):
        violations.append(f"TYPE_ERROR:{label}:expected numeric, got {type(value).__name__}")
        return None
    if isinstance(value, float) and not math.isfinite(value):
        violations.append(f"NON_FINITE:{label}")
        return None
    return Fraction(str(value))


def _verify_w0_4a_rows(rows: Any, prefix: str, violations: List[str]) -> None:
    if not isinstance(rows, list) or len(rows) == 0:
        violations.append(f"{prefix}:W0_4A_ROWS_EMPTY")
        return

    seen_keys: set[Tuple[Any, ...]] = set()
    for i, row in enumerate(rows):
        rprefix = f"{prefix}.w0_4a_rows[{i}]"
        if not isinstance(row, dict):
            violations.append(f"{rprefix}:INVALID_TYPE")
            continue
        for req in W0_4A_REQUIRED_FIELDS:
            if req not in row:
                violations.append(f"{rprefix}:MISSING_FIELD:{req}")
        key = (row.get("shape"), row.get("thickness"), row.get("voxel_size"), row.get("phase"))
        if key in seen_keys:
            violations.append(f"{rprefix}:DUPLICATE_ROW_KEY:{key}")
        seen_keys.add(key)

        for count_key in ("gaps", "cross"):
            if count_key in row:
                val = row[count_key]
                if not isinstance(val, int) or isinstance(val, bool) or val < 0:
                    violations.append(f"{rprefix}:INVALID_COUNT:{count_key}={val}")
                elif val != 0:
                    violations.append(f"{rprefix}:TOPOLOGY_DEFECT:{count_key}={val}")

        if row.get("corner_pass_rate") is not None:
            rate = to_exact_fraction(row["corner_pass_rate"], f"{rprefix}.corner_pass_rate", violations)
            if rate is not None and rate < Fraction(1, 1):
                violations.append(f"{rprefix}:CORNER_PASS_RATE_BELOW_100:{row['corner_pass_rate']}")


def _verify_timing_intervals(case: Dict[str, Any], cprefix: str, violations: List[str]) -> None:
    intervals = case.get("timing_intervals")
    if intervals is None:
        return
    if not isinstance(intervals, list) or len(intervals) == 0:
        violations.append(f"{cprefix}:TIMING_INTERVALS_EMPTY")
        return

    for idx, iv in enumerate(intervals):
        if not isinstance(iv, dict):
            violations.append(f"{cprefix}.timing_intervals[{idx}]:INVALID_TYPE")
            continue
        s = iv.get("start_ticks")
        e = iv.get("end_ticks")
        if not isinstance(s, int) or not isinstance(e, int) or isinstance(s, bool) or isinstance(e, bool):
            violations.append(f"{cprefix}.timing_intervals[{idx}]:NON_INT_TICKS")
            continue
        if e < s:
            violations.append(f"{cprefix}.timing_intervals[{idx}]:REVERSED_TICKS:start={s},end={e}")

    if case.get("outer_union_matches") is False:
        violations.append(f"{cprefix}:OUTER_INTERVAL_UNION_MISMATCH")


def _verify_raw_tick_series(case: Dict[str, Any], cprefix: str, violations: List[str]) -> None:
    raw_ticks = case.get("raw_total_ticks")
    if raw_ticks is None:
        return
    freq = case.get("tick_frequency")
    if not isinstance(freq, int) or isinstance(freq, bool) or freq <= 0:
        violations.append(f"{cprefix}:INVALID_TICK_FREQUENCY:{freq}")
        return
    if not isinstance(raw_ticks, list) or len(raw_ticks) == 0:
        violations.append(f"{cprefix}:RAW_TICKS_EMPTY")
        return

    expected_frames = case.get("expected_steady_frames")
    if expected_frames is not None and len(raw_ticks) != expected_frames:
        violations.append(
            f"{cprefix}:MISSING_FRAMES:expected={expected_frames},actual={len(raw_ticks)}"
        )

    valid_ticks: List[int] = []
    for i, t in enumerate(raw_ticks):
        if not isinstance(t, int) or isinstance(t, bool) or t < 0:
            violations.append(f"{cprefix}:INVALID_RAW_TICK[{i}]:{t}")
        else:
            valid_ticks.append(t)

    if not valid_ticks:
        return

    p95_ticks = percentile_exact(valid_ticks, 95, 100)
    max_ticks = max(valid_ticks)
    p95_ms = ticks_to_ms_fraction(p95_ticks, freq)
    max_ms = ticks_to_ms_fraction(max_ticks, freq)

    if "total_p95_limit_ms" in case:
        lim = to_exact_fraction(case["total_p95_limit_ms"], f"{cprefix}.total_p95_limit_ms", violations)
        op = case.get("total_p95_op", "<")
        if lim is not None and not check_threshold(p95_ms, lim, op):
            violations.append(
                f"{cprefix}:RAW_P95_EXCEEDED:{float(p95_ms):.6f} not {op} {case['total_p95_limit_ms']}"
            )
    if "total_max_limit_ms" in case:
        lim = to_exact_fraction(case["total_max_limit_ms"], f"{cprefix}.total_max_limit_ms", violations)
        op = case.get("total_max_op", "<")
        if lim is not None and not check_threshold(max_ms, lim, op):
            violations.append(
                f"{cprefix}:RAW_MAX_EXCEEDED:{float(max_ms):.6f} not {op} {case['total_max_limit_ms']}"
            )


def _verify_conditional_w0_7(manifest: Dict[str, Any], violations: List[str]) -> None:
    w07 = manifest.get("w0_7_conditional")
    if w07 is None:
        return
    if not isinstance(w07, dict):
        violations.append("W0_7_INVALID_TYPE")
        return

    triggered = w07.get("triggered")
    ground_exceeded = bool(w07.get("ground_budget_or_time_exceeded_after_32x32", False))
    if triggered is True and not ground_exceeded:
        violations.append("W0_7_UNJUSTIFIED_TRIGGER:ground_budget_or_time_not_exceeded")
    if triggered is False and ground_exceeded:
        violations.append("W0_7_MISSING_TRIGGER:ground_budget_or_time_exceeded")


def _verify_case(
    case: Dict[str, Any],
    cprefix: str,
    case_map: Dict[str, Dict[str, Any]],
    violations: List[str],
) -> None:
    # 1. Agent count exact match
    expected_agents = case.get("expected_agents")
    actual_agents = case.get("actual_agents")
    if expected_agents is not None and actual_agents != expected_agents:
        violations.append(
            f"{cprefix}:AGENT_COUNT_MISMATCH:expected={expected_agents},actual={actual_agents}"
        )

    # 2. Destruction chunk count & batch sequence
    if "expected_destruction_chunks" in case:
        if case.get("actual_destruction_chunks") != case.get("expected_destruction_chunks"):
            violations.append(
                f"{cprefix}:DESTRUCTION_CHUNK_MISMATCH:"
                f"expected={case.get('expected_destruction_chunks')},"
                f"actual={case.get('actual_destruction_chunks')}"
            )
    if "expected_destruction_batches" in case:
        if case.get("actual_destruction_batches") != case.get("expected_destruction_batches"):
            violations.append(
                f"{cprefix}:DESTRUCTION_BATCH_MISMATCH:"
                f"expected={case.get('expected_destruction_batches')},"
                f"actual={case.get('actual_destruction_batches')}"
            )
    if case.get("old_path_entered_count", 0) != 0:
        violations.append(f"{cprefix}:OLD_PATH_ENTERED:{case.get('old_path_entered_count')}")
    if case.get("destruction_reflection_completed") is False:
        violations.append(f"{cprefix}:DESTRUCTION_REFLECTION_INCOMPLETE")
    if "destruction_16_reflection_ms" in case:
        val = to_exact_fraction(case["destruction_16_reflection_ms"], f"{cprefix}.destruction_16_reflection_ms", violations)
        if val is not None and not check_threshold(val, Fraction("500"), "<"):
            violations.append(f"{cprefix}:DESTRUCTION_16_REFLECTION_SLOW:{case['destruction_16_reflection_ms']}")
    if "destruction_16_reflection_steps" in case:
        steps = case["destruction_16_reflection_steps"]
        if not isinstance(steps, int) or isinstance(steps, bool) or steps > 29:
            violations.append(f"{cprefix}:DESTRUCTION_16_REFLECTION_STEPS_EXCEEDED:{steps}")

    # 3. CPU thresholds (exact Fraction)
    for metric_key, limit_key, op_key in (
        ("total_p95_ms", "total_p95_limit_ms", "total_p95_op"),
        ("total_max_ms", "total_max_limit_ms", "total_max_op"),
        ("shared_p95_ms", "shared_p95_limit_ms", "shared_p95_op"),
        ("sync_p95_ms", "sync_p95_limit_ms", "sync_p95_op"),
        ("ground_p95_ms", "ground_p95_limit_ms", "ground_p95_op"),
        ("surface_p95_ms", "surface_p95_limit_ms", "surface_p95_op"),
        ("air_p95_ms", "air_p95_limit_ms", "air_p95_op"),
        ("air_max_ms", "air_max_limit_ms", "air_max_op"),
    ):
        if metric_key in case and limit_key in case:
            val_f = to_exact_fraction(case[metric_key], f"{cprefix}.{metric_key}", violations)
            lim_f = to_exact_fraction(case[limit_key], f"{cprefix}.{limit_key}", violations)
            op = case.get(op_key, "<" if metric_key.startswith("total_") or metric_key == "air_max_ms" else "<=")
            if val_f is not None and lim_f is not None:
                if not check_threshold(val_f, lim_f, op):
                    violations.append(
                        f"{cprefix}:CPU_LIMIT_EXCEEDED:{metric_key}={case[metric_key]} not {op} {case[limit_key]}"
                    )

    # Destruction timing limits
    for dkey, (dlim, dop) in DESTRUCTION_LIMITS_MS.items():
        if dkey in case:
            val_f = to_exact_fraction(case[dkey], f"{cprefix}.{dkey}", violations)
            if val_f is not None and not check_threshold(val_f, dlim, dop):
                violations.append(f"{cprefix}:DESTRUCTION_LIMIT_EXCEEDED:{dkey}={case[dkey]} not {dop} {float(dlim)}")

    # Raw tick series independent recalculation
    _verify_raw_tick_series(case, cprefix, violations)
    _verify_timing_intervals(case, cprefix, violations)

    # 4. Cross-multiplied ratio comparisons (multi-goal <= 1.35x, opt-in p50 <= 1.30x)
    if "multi_goal_baseline_case_id" in case:
        base_id = case["multi_goal_baseline_case_id"]
        base = case_map.get(base_id)
        if base is None:
            violations.append(f"{cprefix}:MISSING_BASELINE_CASE:{base_id}")
        elif base.get("seed") != case.get("seed"):
            violations.append(f"{cprefix}:BASELINE_SEED_MISMATCH:{case.get('seed')} vs {base.get('seed')}")
        else:
            cur_f = to_exact_fraction(case.get("total_p95_ms"), f"{cprefix}.total_p95_ms", violations)
            base_f = to_exact_fraction(base.get("total_p95_ms"), f"{cprefix}.base.total_p95_ms", violations)
            if cur_f is not None and base_f is not None:
                if base_f <= 0:
                    violations.append(f"{cprefix}:ZERO_OR_NEG_DENOMINATOR:multi_goal")
                elif cur_f * Fraction(100) > base_f * Fraction(135):
                    violations.append(
                        f"{cprefix}:MULTI_GOAL_RATIO_EXCEEDED:{float(cur_f/base_f):.4f} > 1.35"
                    )

    if "opt_in_baseline_case_id" in case:
        base_id = case["opt_in_baseline_case_id"]
        base = case_map.get(base_id)
        if base is None:
            violations.append(f"{cprefix}:MISSING_BASELINE_CASE:{base_id}")
        elif base.get("seed") != case.get("seed"):
            violations.append(f"{cprefix}:BASELINE_SEED_MISMATCH:{case.get('seed')} vs {base.get('seed')}")
        else:
            cur_f = to_exact_fraction(case.get("total_p50_ms"), f"{cprefix}.total_p50_ms", violations)
            base_f = to_exact_fraction(base.get("total_p50_ms"), f"{cprefix}.base.total_p50_ms", violations)
            if cur_f is not None and base_f is not None:
                if base_f <= 0:
                    violations.append(f"{cprefix}:ZERO_OR_NEG_DENOMINATOR:opt_in_p50")
                elif cur_f * Fraction(100) > base_f * Fraction(130):
                    violations.append(
                        f"{cprefix}:OPT_IN_P50_RATIO_EXCEEDED:{float(cur_f/base_f):.4f} > 1.30"
                    )

    # 5. GC checks (warmup, steady, apply, drain, worker, probe validity)
    if case.get("gc_probe_valid") is False:
        violations.append(f"{cprefix}:GC_PROBE_INVALID")
    for gc_key in (
        "gc_alloc_bytes",
        "warmup_gc_alloc_bytes",
        "apply_gc_alloc_bytes",
        "post_drain_gc_alloc_bytes",
        "worker_gc_alloc_bytes",
    ):
        if gc_key in case:
            val = case[gc_key]
            if not isinstance(val, int) or isinstance(val, bool) or val != 0:
                violations.append(f"{cprefix}:GC_ALLOC_NONZERO:{gc_key}={val}")

    # 6. Parallel overlap & real behavior invariants
    if case.get("parallel_worker_overlap_detected") is False:
        violations.append(f"{cprefix}:FAKE_PARALLEL_NO_WORKER_OVERLAP")
    if case.get("physics_enabled") is False:
        violations.append(f"{cprefix}:PHYSICS_DISABLED")
    if case.get("surface_agents", 0) > 0 and "ray_valid_hits" in case and case["ray_valid_hits"] <= 0:
        violations.append(f"{cprefix}:RAY_VALID_HITS_ZERO")
    if case.get("goal_cell_transitions") == 0:
        violations.append(f"{cprefix}:STATIC_GOALS_ZERO_TRANSITIONS")
    if case.get("reverse_reference_count", 0) != 0:
        violations.append(f"{cprefix}:REVERSE_REFERENCE_DETECTED:{case.get('reverse_reference_count')}")
    if case.get("transform_sync_mismatch_count", 0) != 0:
        violations.append(f"{cprefix}:TRANSFORM_SYNC_MISMATCH:{case.get('transform_sync_mismatch_count')}")
    if case.get("transform_sync_executed") is False:
        violations.append(f"{cprefix}:TRANSFORM_SYNC_MISSING")

    # 7. Surface penetration eta, sustained penetration, deadlock, false arrival, Air aperture
    if "orca_eta_p99" in case:
        eta_p99 = to_exact_fraction(case["orca_eta_p99"], f"{cprefix}.orca_eta_p99", violations)
        if eta_p99 is not None and not check_threshold(eta_p99, Fraction("0.10"), "<="):
            violations.append(f"{cprefix}:ORCA_ETA_P99_EXCEEDED:{case['orca_eta_p99']} > 0.10")
    if "orca_eta_max" in case:
        eta_max = to_exact_fraction(case["orca_eta_max"], f"{cprefix}.orca_eta_max", violations)
        if eta_max is not None and not check_threshold(eta_max, Fraction("0.25"), "<="):
            violations.append(f"{cprefix}:ORCA_ETA_MAX_EXCEEDED:{case['orca_eta_max']} > 0.25")
    if "soft_eta_p95" in case:
        soft_p95 = to_exact_fraction(case["soft_eta_p95"], f"{cprefix}.soft_eta_p95", violations)
        if soft_p95 is not None and not check_threshold(soft_p95, Fraction("0.25"), "<="):
            violations.append(f"{cprefix}:SOFT_ETA_P95_EXCEEDED:{case['soft_eta_p95']} > 0.25")
    if "soft_eta_max" in case:
        soft_max = to_exact_fraction(case["soft_eta_max"], f"{cprefix}.soft_eta_max", violations)
        if soft_max is not None and not check_threshold(soft_max, Fraction("0.50"), "<="):
            violations.append(f"{cprefix}:SOFT_ETA_MAX_EXCEEDED:{case['soft_eta_max']} > 0.50")

    for count_key, code in (
        ("sustained_penetration_count", "SUSTAINED_PENETRATION_DETECTED"),
        ("deadlock_count", "DEADLOCK_DETECTED"),
        ("false_arrival_count", "FALSE_ARRIVAL_DETECTED"),
        ("unintended_dropout_count", "UNINTENDED_DROPOUT_DETECTED"),
    ):
        if case.get(count_key, 0) != 0:
            violations.append(f"{cprefix}:{code}:{case.get(count_key)}")

    # Air aperture unpassed rate: strict < 2% (unpassed * 100 < total * 2)
    if "air_aperture_unpassed" in case and "air_aperture_total" in case:
        unpassed = case["air_aperture_unpassed"]
        total = case["air_aperture_total"]
        if not isinstance(unpassed, int) or not isinstance(total, int) or total <= 0:
            violations.append(f"{cprefix}:AIR_APERTURE_INVALID_COUNTS")
        elif unpassed * 100 >= total * 2:
            violations.append(f"{cprefix}:AIR_APERTURE_UNPASSED_RATE_EXCEEDED:{unpassed}/{total}")

    # LRU miss rate: 20 * misses <= requests (<= 5%), requests > 0
    for lru_prefix in ("ground_lru", "surface_lru"):
        m_key = f"{lru_prefix}_misses"
        r_key = f"{lru_prefix}_requests"
        if m_key in case and r_key in case:
            misses = case[m_key]
            reqs = case[r_key]
            if not isinstance(misses, int) or not isinstance(reqs, int) or reqs <= 0:
                violations.append(f"{cprefix}:{lru_prefix.upper()}_INVALID_REQUESTS:{reqs}")
            elif 20 * misses > reqs:
                violations.append(f"{cprefix}:{lru_prefix.upper()}_MISS_RATE_EXCEEDED:{misses}/{reqs}")

    # 8. Memory tier exact integer byte checks + borrow accounting + post-dispose 0
    tier = case.get("memory_tier")
    if tier in MEMORY_BUDGETS_BYTES and isinstance(case.get("memory_peak_bytes"), dict):
        peaks = case["memory_peak_bytes"]
        for sub, (limit_b, op) in MEMORY_BUDGETS_BYTES[tier].items():
            if sub in peaks:
                val_b = peaks[sub]
                if not isinstance(val_b, int) or isinstance(val_b, bool):
                    violations.append(f"{cprefix}:MEMORY_TYPE_ERROR:{sub}")
                elif not check_threshold(Fraction(val_b), Fraction(limit_b), op):
                    violations.append(
                        f"{cprefix}:MEMORY_EXCEEDED:{tier}.{sub}={val_b} not {op} {limit_b}"
                    )

    if case.get("post_dispose_bytes", 0) != 0:
        violations.append(f"{cprefix}:POST_DISPOSE_LEAK:{case.get('post_dispose_bytes')}")
    if case.get("borrow_accounting_valid") is False:
        violations.append(f"{cprefix}:BORROW_ACCOUNTING_ERROR")

    # 9. W0-4a row schema
    if "w0_4a_rows" in case:
        _verify_w0_4a_rows(case["w0_4a_rows"], cprefix, violations)


def verify_manifest(manifest: Dict[str, Any], stage: str) -> List[str]:
    violations: List[str] = []

    if not isinstance(manifest, dict):
        return ["MANIFEST_INVALID:root must be object"]

    for req_key in ("candidate_sha", "candidate_tree", "base_main_sha", "trials", "warnings_count"):
        if req_key not in manifest:
            violations.append(f"MISSING_FIELD:{req_key}")

    if manifest.get("warnings_count", -1) != 0:
        violations.append(f"WARNINGS_NONZERO:{manifest.get('warnings_count')}")

    # Formal judgments require explicit output directory environment variables
    if manifest.get("output_dir_env_specified") is not True:
        violations.append(f"OUTPUT_DIR_ENV_UNSPECIFIED:{manifest.get('output_dir_env_specified')}")

    # Optional manifest self-integrity and evidence completeness checks
    expected_trials = manifest.get("expected_trial_count")
    trials = manifest.get("trials", [])
    if not isinstance(trials, list) or len(trials) == 0:
        violations.append("TRIALS_EMPTY:at least 1 trial required")
    else:
        if expected_trials is not None and len(trials) < expected_trials:
            violations.append(f"TRIALS_MISSING:expected={expected_trials},actual={len(trials)}")

        manifest_run_ids = set(manifest.get("valid_run_ids", []))
        for idx, trial in enumerate(trials):
            prefix = f"trial[{idx}]"
            if not isinstance(trial, dict):
                violations.append(f"{prefix}:INVALID_TYPE")
                continue

            if manifest_run_ids and trial.get("run_id") not in manifest_run_ids:
                violations.append(f"{prefix}:STALE_OR_FOREIGN_RUN_ID:{trial.get('run_id')}")
            if trial.get("timed_out") is True:
                violations.append(f"{prefix}:TIMED_OUT")
            if trial.get("status") != "passed":
                violations.append(f"{prefix}:TRIAL_NOT_PASSED:{trial.get('status')}")
            if trial.get("skipped_count", 0) != 0:
                violations.append(f"{prefix}:SKIPPED_TESTS:{trial.get('skipped_count')}")
            if trial.get("gc_alloc_bytes", 0) != 0:
                violations.append(f"{prefix}:GC_ALLOC_NONZERO:{trial.get('gc_alloc_bytes')}")

            # Expected test / artifact / screenshot completeness
            expected_tests = trial.get("expected_test_names")
            executed_tests = trial.get("executed_passed_test_names")
            if isinstance(expected_tests, list) and isinstance(executed_tests, list):
                missing_tests = sorted(set(expected_tests) - set(executed_tests))
                for mt in missing_tests:
                    violations.append(f"{prefix}:MISSING_TEST:{mt}")

            cases = trial.get("cases", [])
            if not isinstance(cases, list) or len(cases) == 0:
                violations.append(f"{prefix}:CASES_EMPTY")
                continue

            case_map: Dict[str, Dict[str, Any]] = {}
            for c in cases:
                if isinstance(c, dict) and "case_id" in c:
                    case_map[c["case_id"]] = c

            for case in cases:
                if not isinstance(case, dict):
                    violations.append(f"{prefix}:CASE_INVALID_TYPE")
                    continue
                cid = case.get("case_id", "<missing>")
                _verify_case(case, f"{prefix}.{cid}", case_map, violations)

    # Screenshot / artifact completeness
    expected_images = manifest.get("expected_images")
    actual_images = manifest.get("actual_images")
    if isinstance(expected_images, list) and isinstance(actual_images, list):
        missing_imgs = sorted(set(expected_images) - set(actual_images))
        for mi in missing_imgs:
            violations.append(f"MISSING_IMAGE:{mi}")

    # Conditional W0-7 trigger justification
    _verify_conditional_w0_7(manifest, violations)

    # Protected entries diff check
    if manifest.get("protected_diff_count", 0) != 0:
        violations.append(f"PROTECTED_DIFF_NONZERO:{manifest.get('protected_diff_count')}")

    # Stage: review & land
    if stage in ("review", "land"):
        review = manifest.get("review")
        if not isinstance(review, dict):
            violations.append("REVIEW_MISSING:review record required for stage " + stage)
        else:
            if review.get("verdict") != "PASS":
                violations.append(f"REVIEW_NOT_PASS:{review.get('verdict')}")
            if review.get("unresolved_issues", -1) != 0:
                violations.append(f"REVIEW_UNRESOLVED_ISSUES:{review.get('unresolved_issues')}")
            if review.get("workctl_check_passed") is not True:
                violations.append("REVIEW_WORKCTL_CHECK_NOT_PASSED")
            if review.get("candidate_sha") != manifest.get("candidate_sha"):
                violations.append("REVIEW_CANDIDATE_SHA_MISMATCH")
            if review.get("candidate_tree") != manifest.get("candidate_tree"):
                violations.append("REVIEW_CANDIDATE_TREE_MISMATCH")
            if (
                "manifest_sha256" in review
                and "declared_manifest_sha256" in manifest
                and review["manifest_sha256"] != manifest["declared_manifest_sha256"]
            ):
                violations.append("REVIEW_MANIFEST_SHA256_MISMATCH")

    if stage == "land":
        if manifest.get("remote_main_matches_base") is not True:
            violations.append("LAND_REMOTE_MAIN_MISMATCH")
        if manifest.get("candidate_is_descendant_of_base") is not True:
            violations.append("LAND_CANDIDATE_NOT_DESCENDANT")
        if manifest.get("worktree_clean") is not True:
            violations.append("LAND_WORKTREE_NOT_CLEAN")

    return violations


def run_self_test() -> int:
    base_good = {
        "candidate_sha": "aaa111",
        "candidate_tree": "ttt111",
        "base_main_sha": "78377272dca3f1c94a234de517545e91d81f5a10",
        "warnings_count": 0,
        "output_dir_env_specified": True,
        "protected_diff_count": 0,
        "remote_main_matches_base": True,
        "candidate_is_descendant_of_base": True,
        "worktree_clean": True,
        "review": {
            "verdict": "PASS",
            "unresolved_issues": 0,
            "workctl_check_passed": True,
            "candidate_sha": "aaa111",
            "candidate_tree": "ttt111",
        },
        "trials": [
            {
                "status": "passed",
                "skipped_count": 0,
                "gc_alloc_bytes": 0,
                "cases": [
                    {
                        "case_id": "G4_T1_1000_4g_dense_on",
                        "expected_agents": 1000,
                        "actual_agents": 1000,
                        "total_p95_ms": 3.49,
                        "total_p95_limit_ms": 3.50,
                        "total_p95_op": "<",
                        "total_max_ms": 5.99,
                        "total_max_limit_ms": 6.00,
                        "total_max_op": "<",
                        "orca_eta_p99": 0.10,
                        "orca_eta_max": 0.25,
                        "gc_probe_valid": True,
                        "parallel_worker_overlap_detected": True,
                        "memory_tier": "Tier3BandBBudget128MiB",
                        "memory_peak_bytes": {
                            "total": 128 * BYTES_PER_MIB - 1,
                            "shared": 72 * BYTES_PER_MIB - 1,
                        },
                        "w0_4a_rows": [
                            {
                                "shape": "thin_wall",
                                "thickness": 0.75,
                                "voxel_size": 0.75,
                                "phase": "center",
                                "gaps": 0,
                                "cross": 0,
                            }
                        ],
                    }
                ],
            }
        ],
    }

    good_violations = verify_manifest(base_good, "land")
    if good_violations:
        print(f"SELF-TEST FAIL: positive control rejected: {good_violations}", file=sys.stderr)
        return 1

    try:
        parse_strict_json('{"gaps": 0, "gaps": 1}')
        print("SELF-TEST FAIL: duplicate JSON key was accepted", file=sys.stderr)
        return 1
    except StrictJsonError:
        pass

    def clone(d: Dict[str, Any]) -> Dict[str, Any]:
        return json.loads(json.dumps(d))

    negatives: List[Tuple[str, Dict[str, Any], str]] = []

    m = clone(base_good)
    m["trials"][0]["cases"][0]["total_p95_ms"] = 3.50
    negatives.append(("boundary_eq_3.50", m, "candidate"))

    m = clone(base_good)
    m["trials"][0]["cases"][0]["memory_peak_bytes"]["shared"] = 72 * BYTES_PER_MIB
    negatives.append(("boundary_eq_tier3b_72MiB", m, "candidate"))

    m = clone(base_good)
    m["trials"][0]["cases"][0]["orca_eta_p99"] = 0.2128
    negatives.append(("dense_eta_0.2128", m, "candidate"))

    m = clone(base_good)
    m["trials"][0]["cases"][0]["actual_agents"] = 1004
    negatives.append(("agent_count_1004", m, "candidate"))

    m = clone(base_good)
    m["trials"][0]["cases"][0]["expected_destruction_chunks"] = 8
    m["trials"][0]["cases"][0]["actual_destruction_chunks"] = 12
    negatives.append(("destruction_8_vs_12", m, "candidate"))

    m = clone(base_good)
    m["trials"][0]["gc_alloc_bytes"] = 32
    negatives.append(("gc_alloc_nonzero", m, "candidate"))

    m = clone(base_good)
    m["output_dir_env_specified"] = False
    negatives.append(("env_unspecified", m, "candidate"))

    m = clone(base_good)
    m["trials"][0]["cases"][0]["w0_4a_rows"][0]["gaps"] = 1
    negatives.append(("w0_4a_gap_nonzero", m, "candidate"))

    m = clone(base_good)
    m["review"]["verdict"] = "FAIL"
    negatives.append(("review_fail_with_check_true", m, "review"))

    m = clone(base_good)
    m["review"]["candidate_sha"] = "bbb222"
    negatives.append(("review_wrong_candidate", m, "land"))

    m = clone(base_good)
    m["protected_diff_count"] = 1
    negatives.append(("protected_diff", m, "land"))

    for name, payload, stage in negatives:
        v = verify_manifest(payload, stage)
        if not v:
            print(f"SELF-TEST FAIL: negative case {name} was not rejected", file=sys.stderr)
            return 1

    print(f"check-crowd-gates.py self-test OK (1 positive + {len(negatives) + 1} negative cases verified)")
    return 0


def main(argv: Sequence[str]) -> int:
    parser = argparse.ArgumentParser(description="Verify Pathfinding crowd gate evidence manifest.")
    parser.add_argument("--manifest", help="Path to JSON evidence manifest.")
    parser.add_argument(
        "--stage",
        choices=("candidate", "review", "land"),
        default="candidate",
        help="Verification stage.",
    )
    parser.add_argument("--self-test", action="store_true", help="Run built-in positive and negative self-tests.")
    args = parser.parse_args(argv)

    if args.self_test:
        return run_self_test()

    if not args.manifest:
        print("ERROR: --manifest is required unless --self-test is specified.", file=sys.stderr)
        return 2

    if not os.path.isfile(args.manifest):
        print(f"ERROR: manifest not found: {args.manifest}", file=sys.stderr)
        return 1

    try:
        manifest = load_strict_json(args.manifest)
    except (StrictJsonError, json.JSONDecodeError, OSError) as exc:
        print(f"ERROR: strict JSON parse failed: {exc}", file=sys.stderr)
        return 1

    violations = verify_manifest(manifest, args.stage)
    if violations:
        print(f"GATE_CHECK_FAILED ({len(violations)} violations):", file=sys.stderr)
        for v in violations:
            print(f"  - {v}", file=sys.stderr)
        return 1

    print(f"GATE_CHECK_PASSED (stage={args.stage}, candidate={manifest.get('candidate_sha')})")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
