#!/usr/bin/env python3
"""Independent verifier for Pathfinding crowd gates (Phase F frozen skeleton, expanded in Phase M).

Enforces:
- Strict JSON parsing (rejects duplicate keys at any nesting level, NaN/Infinity, truncation)
- Exact integer tick / integer byte / cross-multiplied ratio comparisons (< vs <=)
- Multi-violation accumulation (never stops at first violation)
- Three-stage gating (--stage candidate | review | land) so V and Z never circularly depend
- Self-test mode (--self-test) covering positive control and mandatory negative cases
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
        "shared_other": (6 * BYTES_PER_MIB, "<="),
    },
    "Tier2Budget128MiB": {
        "total": (128 * BYTES_PER_MIB, "<"),
        "shared": (52 * BYTES_PER_MIB, "<="),
        "ground": (28 * BYTES_PER_MIB, "<="),
        "surface": (20 * BYTES_PER_MIB, "<="),
        "air": (12 * BYTES_PER_MIB, "<="),
        "shared_other": (6784 * 1024, "<="),
    },
    "Tier3BandABudget128MiB": {
        "total": (128 * BYTES_PER_MIB, "<"),
        "shared": (64 * BYTES_PER_MIB, "<="),
        "ground": (24 * BYTES_PER_MIB, "<="),
        "surface": (20 * BYTES_PER_MIB, "<="),
        "air": (12 * BYTES_PER_MIB, "<="),
        "shared_other": (6 * BYTES_PER_MIB, "<="),
    },
    "Tier3BandBBudget128MiB": {
        "total": (128 * BYTES_PER_MIB, "<"),
        "shared": (72 * BYTES_PER_MIB, "<"),
        "ground": (22 * BYTES_PER_MIB, "<="),
        "surface": (18 * BYTES_PER_MIB, "<="),
        "air": (12 * BYTES_PER_MIB, "<="),
        "shared_other": (6 * BYTES_PER_MIB, "<="),
    },
}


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


def to_exact_fraction(value: Any, label: str, violations: List[str]) -> Fraction | None:
    if isinstance(value, bool) or not isinstance(value, (int, float)):
        violations.append(f"TYPE_ERROR:{label}:expected numeric, got {type(value).__name__}")
        return None
    if isinstance(value, float) and not math.isfinite(value):
        violations.append(f"NON_FINITE:{label}")
        return None
    return Fraction(str(value))


def verify_manifest(manifest: Dict[str, Any], stage: str) -> List[str]:
    violations: List[str] = []

    if not isinstance(manifest, dict):
        return ["MANIFEST_INVALID:root must be object"]

    for req_key in ("candidate_sha", "candidate_tree", "base_main_sha", "trials", "warnings_count"):
        if req_key not in manifest:
            violations.append(f"MISSING_FIELD:{req_key}")

    if manifest.get("warnings_count", -1) != 0:
        violations.append(f"WARNINGS_NONZERO:{manifest.get('warnings_count')}")

    trials = manifest.get("trials", [])
    if not isinstance(trials, list) or len(trials) == 0:
        violations.append("TRIALS_EMPTY:at least 1 trial required")
    else:
        for idx, trial in enumerate(trials):
            prefix = f"trial[{idx}]"
            if not isinstance(trial, dict):
                violations.append(f"{prefix}:INVALID_TYPE")
                continue

            if trial.get("status") != "passed":
                violations.append(f"{prefix}:TRIAL_NOT_PASSED:{trial.get('status')}")
            if trial.get("skipped_count", 0) != 0:
                violations.append(f"{prefix}:SKIPPED_TESTS:{trial.get('skipped_count')}")
            if trial.get("gc_alloc_bytes", 0) != 0:
                violations.append(f"{prefix}:GC_ALLOC_NONZERO:{trial.get('gc_alloc_bytes')}")

            cases = trial.get("cases", [])
            if not isinstance(cases, list) or len(cases) == 0:
                violations.append(f"{prefix}:CASES_EMPTY")
                continue

            for case in cases:
                cid = case.get("case_id", "<missing>")
                cprefix = f"{prefix}.{cid}"

                expected_agents = case.get("expected_agents")
                actual_agents = case.get("actual_agents")
                if expected_agents is not None and actual_agents != expected_agents:
                    violations.append(
                        f"{cprefix}:AGENT_COUNT_MISMATCH:expected={expected_agents},actual={actual_agents}"
                    )

                # Destruction chunk count check
                if "expected_destruction_chunks" in case:
                    if case.get("actual_destruction_chunks") != case.get("expected_destruction_chunks"):
                        violations.append(
                            f"{cprefix}:DESTRUCTION_CHUNK_MISMATCH:"
                            f"expected={case.get('expected_destruction_chunks')},"
                            f"actual={case.get('actual_destruction_chunks')}"
                        )

                # CPU threshold checks (exact Fraction)
                for metric_key, limit_key, op_key in (
                    ("total_p95_ms", "total_p95_limit_ms", "total_p95_op"),
                    ("total_max_ms", "total_max_limit_ms", "total_max_op"),
                    ("air_max_ms", "air_max_limit_ms", "air_max_op"),
                ):
                    if metric_key in case and limit_key in case:
                        val_f = to_exact_fraction(case[metric_key], f"{cprefix}.{metric_key}", violations)
                        lim_f = to_exact_fraction(case[limit_key], f"{cprefix}.{limit_key}", violations)
                        op = case.get(op_key, "<")
                        if val_f is not None and lim_f is not None:
                            if not check_threshold(val_f, lim_f, op):
                                violations.append(
                                    f"{cprefix}:CPU_LIMIT_EXCEEDED:{metric_key}={case[metric_key]} not {op} {case[limit_key]}"
                                )

                # Surface penetration eta checks
                if "orca_eta_p99" in case:
                    eta_p99 = to_exact_fraction(case["orca_eta_p99"], f"{cprefix}.orca_eta_p99", violations)
                    if eta_p99 is not None and not check_threshold(eta_p99, Fraction("0.10"), "<="):
                        violations.append(f"{cprefix}:ORCA_ETA_P99_EXCEEDED:{case['orca_eta_p99']} > 0.10")
                if "orca_eta_max" in case:
                    eta_max = to_exact_fraction(case["orca_eta_max"], f"{cprefix}.orca_eta_max", violations)
                    if eta_max is not None and not check_threshold(eta_max, Fraction("0.25"), "<="):
                        violations.append(f"{cprefix}:ORCA_ETA_MAX_EXCEEDED:{case['orca_eta_max']} > 0.25")

                # Memory tier exact integer byte checks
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
                        "memory_tier": "Tier3BandBBudget128MiB",
                        "memory_peak_bytes": {
                            "total": 128 * BYTES_PER_MIB - 1,
                            "shared": 72 * BYTES_PER_MIB - 1,
                        },
                    }
                ],
            }
        ],
    }

    # Positive control must pass
    good_violations = verify_manifest(base_good, "land")
    if good_violations:
        print(f"SELF-TEST FAIL: positive control rejected: {good_violations}", file=sys.stderr)
        return 1

    # Duplicate key JSON negative test
    try:
        parse_strict_json('{"gaps": 0, "gaps": 1}')
        print("SELF-TEST FAIL: duplicate JSON key was accepted", file=sys.stderr)
        return 1
    except StrictJsonError:
        pass

    # Exact equality boundary negative tests (3.50 strict <, Tier3B 72 MiB strict <, dense 0.2128, 1004 agents, etc.)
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
