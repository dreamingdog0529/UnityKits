#!/usr/bin/env python3
"""独立判定器 tools/check-crowd-gates.py の単体テスト。"""

from __future__ import annotations

from fractions import Fraction
import importlib.util
from pathlib import Path
import unittest

MODULE_PATH = Path(__file__).resolve().parent.parent / "check-crowd-gates.py"
SPEC = importlib.util.spec_from_file_location("check_crowd_gates", MODULE_PATH)
assert SPEC is not None and SPEC.loader is not None
MOD = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(MOD)

CONFIG_PATH = Path(__file__).resolve().parent.parent / "crowd-gates-config.json"


class CheckCrowdGatesTests(unittest.TestCase):
    def setUp(self) -> None:
        self.config = MOD.load_strict_json(CONFIG_PATH)

    def test_duplicate_json_key_rejected(self) -> None:
        with self.assertRaises(MOD.StrictJsonError):
            MOD.parse_strict_json_text('{"a": 1, "a": 1}')

    def test_non_finite_rejected(self) -> None:
        with self.assertRaises(MOD.StrictJsonError):
            MOD.parse_strict_json_text('{"a": NaN}')

    def test_bool_as_int_rejected(self) -> None:
        with self.assertRaises(ValueError):
            MOD.require_int(True, "count")

    def test_clock_inversion_rejected(self) -> None:
        with self.assertRaises(ValueError):
            MOD.tick_delta_to_ms(200, 100, 1_000_000_000)

    def test_percentile_ceil_1indexed_exact(self) -> None:
        vals = [Fraction(i, 100) for i in range(1, 301)]
        self.assertEqual(MOD.percentile_ceil_1indexed(vals, 50, 100), Fraction(150, 100))
        self.assertEqual(MOD.percentile_ceil_1indexed(vals, 95, 100), Fraction(285, 100))
        self.assertEqual(MOD.percentile_ceil_1indexed(vals, 99, 100), Fraction(297, 100))

    def test_native_overlap_40_40_detected(self) -> None:
        limit = 64 * 1024 * 1024
        seq_events = [
            {"order": 1, "physical_id": 1, "owner": "Shared", "event": "alloc", "bytes": 40 * 1024 * 1024},
            {"order": 2, "physical_id": 1, "owner": "Shared", "event": "free", "bytes": 40 * 1024 * 1024},
            {"order": 3, "physical_id": 2, "owner": "Shared", "event": "alloc", "bytes": 40 * 1024 * 1024},
            {"order": 4, "physical_id": 2, "owner": "Shared", "event": "free", "bytes": 40 * 1024 * 1024},
        ]
        res_ok = MOD.evaluate_native_events(seq_events, limit_bytes=limit)
        self.assertTrue(res_ok["passed"])

        overlap_events = [
            {"order": 1, "physical_id": 1, "owner": "Shared", "event": "alloc", "bytes": 40 * 1024 * 1024},
            {"order": 2, "physical_id": 2, "owner": "Shared", "event": "alloc", "bytes": 40 * 1024 * 1024},
            {"order": 3, "physical_id": 1, "owner": "Shared", "event": "free", "bytes": 40 * 1024 * 1024},
            {"order": 4, "physical_id": 2, "owner": "Shared", "event": "free", "bytes": 40 * 1024 * 1024},
        ]
        res_ng = MOD.evaluate_native_events(overlap_events, limit_bytes=limit)
        self.assertFalse(res_ng["passed"])
        self.assertEqual(res_ng["total_peak_bytes"], 80 * 1024 * 1024)
        self.assertTrue(any(v["id"] == "NATIVE_PEAK" for v in res_ng["violations"]))

    def test_gc_bc_attribution_and_mismatch(self) -> None:
        c_frames = [{"frame": 10, "bytes": 64, "count": 1, "valid": True, "wrapped": False}]
        b_bg = [
            {
                "frame": 10,
                "bytes": 64,
                "attribution": "background_proven",
                "proven_external_parent": "UnityEngine.BackgroundWorker",
            }
        ]
        res_bg = MOD.evaluate_gc_bc(c_frames, b_bg, require_b=True)
        self.assertTrue(res_bg["passed"])

        b_target = [{"frame": 10, "bytes": 64, "attribution": "target_job"}]
        res_target = MOD.evaluate_gc_bc(c_frames, b_target, require_b=True)
        self.assertFalse(res_target["passed"])
        self.assertTrue(any(v["id"] == "GC_TARGET" for v in res_target["violations"]))

        b_missing = []
        res_inc = MOD.evaluate_gc_bc(c_frames, b_missing, require_b=True)
        self.assertFalse(res_inc["passed"])
        self.assertTrue(any(v["id"] == "GC_INCOMPLETE" for v in res_inc["violations"]))

        b_unproven_bg = [{"frame": 10, "bytes": 64, "attribution": "background_proven"}]
        res_unk = MOD.evaluate_gc_bc(c_frames, b_unproven_bg, require_b=True)
        self.assertFalse(res_unk["passed"])
        self.assertTrue(any(v["id"] == "GC_UNKNOWN" for v in res_unk["violations"]))

    def test_triple_overlap_rejects_reserved_only(self) -> None:
        spans = [
            {"step_id": 1, "category": "Ground", "begin_tick": 100, "end_tick": 200, "executed": True, "is_reserved_only": False},
            {"step_id": 1, "category": "Surface", "begin_tick": 120, "end_tick": 220, "executed": True, "is_reserved_only": True},
            {"step_id": 1, "category": "Air", "begin_tick": 130, "end_tick": 230, "executed": True, "is_reserved_only": False},
        ]
        res = MOD.check_triple_overlap(spans)
        self.assertEqual(res["overlap_steps"], 0)
        self.assertEqual(res["reserved_only_spans"], 1)


if __name__ == "__main__":
    unittest.main()
