#!/usr/bin/env python3
"""Comprehensive positive and negative test suite for check-crowd-gates.py and land-crowd.sh."""

from __future__ import annotations

import copy
import importlib.util
import json
import os
import stat
import subprocess
import tempfile
import unittest
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[2]
CHECKER_PATH = REPO_ROOT / "tools" / "check-crowd-gates.py"
LANDER_PATH = REPO_ROOT / "tools" / "land-crowd.sh"

spec = importlib.util.spec_from_file_location("check_crowd_gates", CHECKER_PATH)
assert spec is not None and spec.loader is not None
cg = importlib.util.module_from_spec(spec)
spec.loader.exec_module(cg)

MIB = cg.BYTES_PER_MIB


def make_valid_manifest() -> dict:
    return {
        "candidate_sha": "cand111111111111111111111111111111111111",
        "candidate_tree": "tree111111111111111111111111111111111111",
        "base_main_sha": "78377272dca3f1c94a234de517545e91d81f5a10",
        "warnings_count": 0,
        "output_dir_env_specified": True,
        "expected_trial_count": 1,
        "valid_run_ids": ["run-001"],
        "protected_diff_count": 0,
        "remote_main_matches_base": True,
        "candidate_is_descendant_of_base": True,
        "worktree_clean": True,
        "declared_manifest_sha256": "deadbeef",
        "expected_images": ["img_a.png", "img_b.png"],
        "actual_images": ["img_a.png", "img_b.png"],
        "w0_7_conditional": {
            "triggered": False,
            "ground_budget_or_time_exceeded_after_32x32": False,
        },
        "review": {
            "verdict": "PASS",
            "unresolved_issues": 0,
            "workctl_check_passed": True,
            "candidate_sha": "cand111111111111111111111111111111111111",
            "candidate_tree": "tree111111111111111111111111111111111111",
            "manifest_sha256": "deadbeef",
        },
        "trials": [
            {
                "run_id": "run-001",
                "status": "passed",
                "timed_out": False,
                "skipped_count": 0,
                "gc_alloc_bytes": 0,
                "expected_test_names": ["TestA", "TestB"],
                "executed_passed_test_names": ["TestA", "TestB"],
                "cases": [
                    {
                        "case_id": "G4_T1_1000_4g_norm_off",
                        "seed": 41,
                        "expected_agents": 1000,
                        "actual_agents": 1000,
                        "surface_agents": 250,
                        "total_p50_ms": 2.00,
                        "total_p95_ms": 2.50,
                        "total_p95_limit_ms": 3.50,
                        "total_p95_op": "<",
                        "total_max_ms": 5.00,
                        "total_max_limit_ms": 6.00,
                        "total_max_op": "<",
                        "shared_p95_ms": 0.35,
                        "shared_p95_limit_ms": 0.35,
                        "shared_p95_op": "<=",
                        "sync_p95_ms": 0.20,
                        "sync_p95_limit_ms": 0.20,
                        "sync_p95_op": "<=",
                        "ground_p95_ms": 1.65,
                        "ground_p95_limit_ms": 1.65,
                        "ground_p95_op": "<=",
                        "surface_p95_ms": 0.95,
                        "surface_p95_limit_ms": 0.95,
                        "surface_p95_op": "<=",
                        "air_p95_ms": 0.50,
                        "air_p95_limit_ms": 0.50,
                        "air_p95_op": "<=",
                        "air_max_ms": 1.10,
                        "air_max_limit_ms": 1.10,
                        "air_max_op": "<=",
                        "gc_probe_valid": True,
                        "gc_alloc_bytes": 0,
                        "warmup_gc_alloc_bytes": 0,
                        "apply_gc_alloc_bytes": 0,
                        "post_drain_gc_alloc_bytes": 0,
                        "worker_gc_alloc_bytes": 0,
                        "parallel_worker_overlap_detected": True,
                        "physics_enabled": True,
                        "ray_valid_hits": 120,
                        "goal_cell_transitions": 40,
                        "reverse_reference_count": 0,
                        "transform_sync_executed": True,
                        "transform_sync_mismatch_count": 0,
                        "orca_eta_p99": 0.10,
                        "orca_eta_max": 0.25,
                        "soft_eta_p95": 0.25,
                        "soft_eta_max": 0.50,
                        "sustained_penetration_count": 0,
                        "deadlock_count": 0,
                        "false_arrival_count": 0,
                        "unintended_dropout_count": 0,
                        "air_aperture_unpassed": 8,
                        "air_aperture_total": 450,
                        "ground_lru_misses": 5,
                        "ground_lru_requests": 100,
                        "surface_lru_misses": 5,
                        "surface_lru_requests": 100,
                        "memory_tier": "Tier3BandBBudget128MiB",
                        "memory_peak_bytes": {
                            "total": 128 * MIB - 1,
                            "shared": 72 * MIB - 1,
                            "ground": 22 * MIB,
                            "surface": 18 * MIB,
                            "air": 12 * MIB,
                            "shared_other": 6 * MIB,
                        },
                        "post_dispose_bytes": 0,
                        "borrow_accounting_valid": True,
                        "timing_intervals": [
                            {"start_ticks": 100, "end_ticks": 200},
                            {"start_ticks": 150, "end_ticks": 250},
                        ],
                        "outer_union_matches": True,
                        "w0_4a_rows": [
                            {
                                "shape": "thin_wall",
                                "thickness": 0.75,
                                "voxel_size": 0.75,
                                "phase": "center",
                                "gaps": 0,
                                "cross": 0,
                                "corner_pass_rate": 1.0,
                            }
                        ],
                    },
                    {
                        "case_id": "G4_T1_1000_8g_norm_off",
                        "seed": 41,
                        "expected_agents": 1000,
                        "actual_agents": 1000,
                        "multi_goal_baseline_case_id": "G4_T1_1000_4g_norm_off",
                        "total_p95_ms": 3.375,  # exactly 1.35x of 2.50 -> must PASS
                        "total_p95_limit_ms": 3.50,
                        "total_p95_op": "<",
                    },
                    {
                        "case_id": "G4_T1_1000_4g_norm_on",
                        "seed": 41,
                        "expected_agents": 1000,
                        "actual_agents": 1000,
                        "opt_in_baseline_case_id": "G4_T1_1000_4g_norm_off",
                        "total_p50_ms": 2.60,  # exactly 1.30x of 2.00 -> must PASS
                    },
                    {
                        "case_id": "G2_T1_1000_4g_dest8",
                        "seed": 41,
                        "expected_agents": 1000,
                        "actual_agents": 1000,
                        "expected_destruction_chunks": 8,
                        "actual_destruction_chunks": 8,
                        "expected_destruction_batches": [4, 4],
                        "actual_destruction_batches": [4, 4],
                        "old_path_entered_count": 0,
                        "destruction_reflection_completed": True,
                        "destruction_frame0_total_ms": 7.90,  # <= 7.90 -> PASS
                        "destruction_frame0_delta_ms": 4.40,  # <= 4.40 -> PASS
                        "destruction_followup_total_ms": 7.60,  # <= 7.60 -> PASS
                        "destruction_followup_delta_ms": 4.10,  # <= 4.10 -> PASS
                        "destruction_normal_portion_ms": 3.50,  # <= 3.50 -> PASS
                        "destruction_occupancy_ms": 0.30,
                        "destruction_sync_ms": 0.10,
                        "destruction_chamfer_ms": 1.45,
                        "destruction_ground_ms": 0.90,
                        "destruction_surface_ms": 0.95,
                        "destruction_air_ms": 0.70,
                        "destruction_16_reflection_ms": 499.9,
                        "destruction_16_reflection_steps": 29,
                    },
                ],
            }
        ],
    }


class TestCrowdGatesVerifier(unittest.TestCase):
    def test_positive_control_passes_all_stages(self) -> None:
        m = make_valid_manifest()
        for stage in ("candidate", "review", "land"):
            self.assertEqual(cg.verify_manifest(m, stage), [], f"stage={stage}")

    def test_strict_json_rejects_duplicate_keys_and_non_finite(self) -> None:
        with self.assertRaises(cg.StrictJsonError):
            cg.parse_strict_json('{"a": {"gaps": 0, "gaps": 1}}')
        for bad in ('{"x": NaN}', '{"x": Infinity}', '{"x": -Infinity}'):
            with self.assertRaises(cg.StrictJsonError):
                cg.parse_strict_json(bad)

    def test_strict_less_than_boundaries_reject_equality(self) -> None:
        # 3.50, 6.00, 8.00, 12.00, 1.80, total MiB, Tier3B shared 72 MiB, air aperture 9/450 (=2%)
        cases = [
            ("total_p95_ms", 3.50, 3.50, "<"),
            ("total_max_ms", 6.00, 6.00, "<"),
            ("total_p95_ms", 8.00, 8.00, "<"),
            ("total_max_ms", 12.00, 12.00, "<"),
            ("air_max_ms", 1.80, 1.80, "<"),
        ]
        for metric, val, lim, op in cases:
            m = make_valid_manifest()
            c = m["trials"][0]["cases"][0]
            c[metric] = val
            c[metric.replace("_ms", "_limit_ms")] = lim
            c[metric.replace("_ms", "_op")] = op
            v = cg.verify_manifest(m, "candidate")
            self.assertTrue(any("CPU_LIMIT_EXCEEDED" in x for x in v), f"{metric}={val} {op} {lim}: {v}")

        m = make_valid_manifest()
        m["trials"][0]["cases"][0]["memory_peak_bytes"]["total"] = 128 * MIB
        self.assertTrue(any("MEMORY_EXCEEDED" in x for x in cg.verify_manifest(m, "candidate")))

        m = make_valid_manifest()
        m["trials"][0]["cases"][0]["memory_peak_bytes"]["shared"] = 72 * MIB
        self.assertTrue(any("MEMORY_EXCEEDED" in x for x in cg.verify_manifest(m, "candidate")))

        m = make_valid_manifest()
        m["trials"][0]["cases"][0]["air_aperture_unpassed"] = 9  # 9/450 == 2% -> FAIL
        self.assertTrue(any("AIR_APERTURE_UNPASSED_RATE_EXCEEDED" in x for x in cg.verify_manifest(m, "candidate")))

    def test_percentile_exact_300_samples_and_raw_series_negatives(self) -> None:
        # 300 samples: p95 is 285th (1-based), p99 is 297th (1-based)
        series = list(range(1, 301))
        self.assertEqual(cg.percentile_exact(series, 95, 100), 285)
        self.assertEqual(cg.percentile_exact(series, 99, 100), 297)

        # Missing frame count detected
        m = make_valid_manifest()
        c = m["trials"][0]["cases"][0]
        c["tick_frequency"] = 1_000_000
        c["expected_steady_frames"] = 300
        c["raw_total_ticks"] = [2000] * 299
        self.assertTrue(any("MISSING_FRAMES" in x for x in cg.verify_manifest(m, "candidate")))

        # Single tail spike at 6.00 ms detected via raw_total_ticks
        m = make_valid_manifest()
        c = m["trials"][0]["cases"][0]
        c["tick_frequency"] = 1_000_000
        c["expected_steady_frames"] = 300
        c["raw_total_ticks"] = [2000] * 299 + [6000]  # 6.00 ms == limit 6.00 (<) -> FAIL
        self.assertTrue(any("RAW_MAX_EXCEEDED" in x for x in cg.verify_manifest(m, "candidate")))

    def test_ratio_and_seed_and_zero_denominator_negatives(self) -> None:
        m = make_valid_manifest()
        m["trials"][0]["cases"][1]["total_p95_ms"] = 3.376  # > 1.35x of 2.50
        self.assertTrue(any("MULTI_GOAL_RATIO_EXCEEDED" in x for x in cg.verify_manifest(m, "candidate")))

        m = make_valid_manifest()
        m["trials"][0]["cases"][2]["total_p50_ms"] = 2.601  # > 1.30x of 2.00
        self.assertTrue(any("OPT_IN_P50_RATIO_EXCEEDED" in x for x in cg.verify_manifest(m, "candidate")))

        m = make_valid_manifest()
        m["trials"][0]["cases"][2]["seed"] = 42  # mismatched seed pair
        self.assertTrue(any("BASELINE_SEED_MISMATCH" in x for x in cg.verify_manifest(m, "candidate")))

        m = make_valid_manifest()
        m["trials"][0]["cases"][0]["total_p50_ms"] = 0
        self.assertTrue(any("ZERO_OR_NEG_DENOMINATOR" in x for x in cg.verify_manifest(m, "candidate")))

    def test_ownership_clock_gc_and_real_behavior_negatives(self) -> None:
        mutations = [
            ("post_dispose_bytes", 64, "POST_DISPOSE_LEAK"),
            ("borrow_accounting_valid", False, "BORROW_ACCOUNTING_ERROR"),
            ("parallel_worker_overlap_detected", False, "FAKE_PARALLEL_NO_WORKER_OVERLAP"),
            ("outer_union_matches", False, "OUTER_INTERVAL_UNION_MISMATCH"),
            ("warmup_gc_alloc_bytes", 16, "GC_ALLOC_NONZERO"),
            ("apply_gc_alloc_bytes", 16, "GC_ALLOC_NONZERO"),
            ("post_drain_gc_alloc_bytes", 16, "GC_ALLOC_NONZERO"),
            ("worker_gc_alloc_bytes", 16, "GC_ALLOC_NONZERO"),
            ("gc_probe_valid", False, "GC_PROBE_INVALID"),
            ("physics_enabled", False, "PHYSICS_DISABLED"),
            ("ray_valid_hits", 0, "RAY_VALID_HITS_ZERO"),
            ("goal_cell_transitions", 0, "STATIC_GOALS_ZERO_TRANSITIONS"),
            ("reverse_reference_count", 1, "REVERSE_REFERENCE_DETECTED"),
            ("transform_sync_executed", False, "TRANSFORM_SYNC_MISSING"),
            ("transform_sync_mismatch_count", 1, "TRANSFORM_SYNC_MISMATCH"),
            ("false_arrival_count", 1, "FALSE_ARRIVAL_DETECTED"),
            ("deadlock_count", 1, "DEADLOCK_DETECTED"),
            ("sustained_penetration_count", 1, "SUSTAINED_PENETRATION_DETECTED"),
            ("orca_eta_p99", 0.2128, "ORCA_ETA_P99_EXCEEDED"),
            ("actual_agents", 1004, "AGENT_COUNT_MISMATCH"),
            ("actual_agents", 999, "AGENT_COUNT_MISMATCH"),
        ]
        for key, val, expected_code in mutations:
            m = make_valid_manifest()
            m["trials"][0]["cases"][0][key] = val
            v = cg.verify_manifest(m, "candidate")
            self.assertTrue(any(expected_code in x for x in v), f"{key}={val} -> {v}")

        # Reversed ticks
        m = make_valid_manifest()
        m["trials"][0]["cases"][0]["timing_intervals"].append({"start_ticks": 300, "end_ticks": 250})
        self.assertTrue(any("REVERSED_TICKS" in x for x in cg.verify_manifest(m, "candidate")))

        # Destruction batch sequence / 8 vs 12 / old path entered
        m = make_valid_manifest()
        m["trials"][0]["cases"][3]["actual_destruction_chunks"] = 12
        self.assertTrue(any("DESTRUCTION_CHUNK_MISMATCH" in x for x in cg.verify_manifest(m, "candidate")))

        m = make_valid_manifest()
        m["trials"][0]["cases"][3]["actual_destruction_batches"] = [2, 2, 2, 2]
        self.assertTrue(any("DESTRUCTION_BATCH_MISMATCH" in x for x in cg.verify_manifest(m, "candidate")))

        m = make_valid_manifest()
        m["trials"][0]["cases"][3]["old_path_entered_count"] = 1
        self.assertTrue(any("OLD_PATH_ENTERED" in x for x in cg.verify_manifest(m, "candidate")))

    def test_w0_4a_and_env_unspecified_and_evidence_completeness(self) -> None:
        m = make_valid_manifest()
        m["output_dir_env_specified"] = False
        self.assertTrue(any("OUTPUT_DIR_ENV_UNSPECIFIED" in x for x in cg.verify_manifest(m, "candidate")))

        m = make_valid_manifest()
        m["trials"][0]["cases"][0]["w0_4a_rows"].append(copy.deepcopy(m["trials"][0]["cases"][0]["w0_4a_rows"][0]))
        self.assertTrue(any("DUPLICATE_ROW_KEY" in x for x in cg.verify_manifest(m, "candidate")))

        m = make_valid_manifest()
        m["trials"][0]["executed_passed_test_names"] = ["TestA"]
        self.assertTrue(any("MISSING_TEST:TestB" in x for x in cg.verify_manifest(m, "candidate")))

        m = make_valid_manifest()
        m["actual_images"] = ["img_a.png"]
        self.assertTrue(any("MISSING_IMAGE:img_b.png" in x for x in cg.verify_manifest(m, "candidate")))

        m = make_valid_manifest()
        m["trials"][0]["run_id"] = "stale-run-000"
        self.assertTrue(any("STALE_OR_FOREIGN_RUN_ID" in x for x in cg.verify_manifest(m, "candidate")))

        m = make_valid_manifest()
        m["review"]["manifest_sha256"] = "tampered"
        self.assertTrue(any("REVIEW_MANIFEST_SHA256_MISMATCH" in x for x in cg.verify_manifest(m, "review")))

        m = make_valid_manifest()
        m["w0_7_conditional"]["triggered"] = True
        self.assertTrue(any("W0_7_UNJUSTIFIED_TRIGGER" in x for x in cg.verify_manifest(m, "candidate")))

    def test_multi_violation_reports_all_without_short_circuiting(self) -> None:
        m = make_valid_manifest()
        m["warnings_count"] = 2
        m["output_dir_env_specified"] = False
        m["protected_diff_count"] = 1
        m["trials"][0]["cases"][0]["actual_agents"] = 1004
        m["trials"][0]["cases"][0]["orca_eta_p99"] = 0.2128
        m["review"]["verdict"] = "FAIL"
        v = cg.verify_manifest(m, "land")
        for expected in (
            "WARNINGS_NONZERO",
            "OUTPUT_DIR_ENV_UNSPECIFIED",
            "PROTECTED_DIFF_NONZERO",
            "AGENT_COUNT_MISMATCH",
            "ORCA_ETA_P99_EXCEEDED",
            "REVIEW_NOT_PASS",
        ):
            self.assertTrue(any(expected in x for x in v), f"missing {expected} in {v}")

    def test_land_crowd_zero_git_invocations_on_checker_failure(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            tmp_path = Path(tmp)
            manifest_path = tmp_path / "bad_manifest.json"
            git_log = tmp_path / "git_calls.log"
            fake_git = tmp_path / "fake_git.sh"

            bad = make_valid_manifest()
            bad["trials"][0]["cases"][0]["orca_eta_p99"] = 0.2128
            manifest_path.write_text(json.dumps(bad), encoding="utf-8")

            fake_git.write_text(
                f"#!/usr/bin/env bash\necho \"$*\" >> {git_log}\nexit 0\n",
                encoding="utf-8",
            )
            fake_git.chmod(fake_git.stat().st_mode | stat.S_IEXEC)

            proc = subprocess.run(
                [
                    "bash",
                    str(LANDER_PATH),
                    "--manifest",
                    str(manifest_path),
                    "--main-worktree",
                    str(tmp_path),
                    "--candidate-sha",
                    bad["candidate_sha"],
                    "--candidate-tree",
                    bad["candidate_tree"],
                    "--base-main-sha",
                    bad["base_main_sha"],
                    "--git-bin",
                    str(fake_git),
                ],
                capture_output=True,
                text=True,
                check=False,
            )
            self.assertNotEqual(proc.returncode, 0, "land-crowd.sh must fail on invalid manifest")
            self.assertFalse(git_log.exists(), "git must NOT be invoked when gate checker fails")


if __name__ == "__main__":
    unittest.main()
