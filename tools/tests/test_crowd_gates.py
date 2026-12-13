#!/usr/bin/env python3
"""独立判定器 tools/check-crowd-gates.py の単体テスト。"""

from __future__ import annotations

import copy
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

DUMMY_SHA = "4a40c0f7344845097c56317346e986cea719559c"
DUMMY_CFG_SHA = "b69409576a442bb4931441f0a2d526eb74c08e1c76ed6829572bcf5dd137380c"


def _make_identity(case_id: str) -> dict:
    return {
        "run_id": "test-run-1",
        "boot_id": "unity-1234-999",
        "candidate_sha": DUMMY_SHA,
        "config_sha256": DUMMY_CFG_SHA,
        "case_id": case_id,
        "trial": 1,
        "seed": 41,
        "actual_input_id": f"INPUT_{case_id}",
    }


def _make_env() -> dict:
    return {
        "unity_version": "6000.6.11f1",
        "burst_enabled": True,
        "safety_checks": True,
        "job_worker_count": 4,
        "cpu_model": "TestCPU",
        "cpu_logical_cores": 8,
        "os": "Linux",
    }


def _make_valid_calibration() -> tuple[dict, dict]:
    """全条件を満たす最小限の正常校正 (PlayMode生出力 + Path-B抽出結果) を構築する。"""
    sites = [
        ("Warmup", "Main Thread", False, "Main Thread > Crowd.Warmup > Crowd.InjectionProbe"),
        ("GroundStep", "Worker 1", True, "CrowdAllocationProbeJob > Crowd.InjectionProbe"),
        ("SurfaceStep", "Worker 2", True, "CrowdAllocationProbeJob > Crowd.InjectionProbe"),
        ("AirStep", "Worker 3", True, "CrowdAllocationProbeJob > Crowd.InjectionProbe"),
        ("PostDrainCollect", "Main Thread", False, "Main Thread > Crowd.PostDrainCollect > Crowd.InjectionProbe"),
        ("TransformSync", "Main Thread", False, "Main Thread > Crowd.TransformSync > Crowd.InjectionProbe"),
        ("DestructionApply", "Main Thread", False, "Main Thread > Crowd.DestructionApply > Crowd.InjectionProbe"),
    ]
    markers = []
    events = []
    path_c_samples = []
    zero_meta = []
    single_meta = []
    site_meta = []

    frame = 1
    span = 10
    # 5 zero-alloc loops
    for i in range(5):
        markers.append({"name": "Crowd.CalibrationSentinel", "frame": frame, "thread_name": "Main Thread", "span_id": span})
        path_c_samples.append({"sample_index": frame, "bytes": 0, "count": 0})
        zero_meta.append({"index": i, "unity_frame": frame + 10, "span_id": span, "thread_bytes": 0})
        frame += 1
        span += 1

    # 2 single-alloc probes (4096, 64)
    for req in (4096, 64):
        actual = req + 32
        markers.append({"name": "Crowd.SingleAllocProbe", "frame": frame, "thread_name": "Main Thread", "span_id": span})
        events.append(
            {
                "frame": frame,
                "thread_name": "Main Thread",
                "bytes": actual,
                "span_id": span,
                "active_marker": "Crowd.SingleAllocProbe",
                "parent_chain": "Main Thread > Crowd.SingleAllocProbe",
                "inside_injection_probe": False,
                "inside_delayed_control": False,
                "inside_final_drain_control": False,
            }
        )
        path_c_samples.append({"sample_index": frame, "bytes": actual, "count": 1})
        single_meta.append({"requested_bytes": req, "unity_frame": frame + 10, "span_id": span, "thread_bytes": actual})
        frame += 1
        span += 1

    # background_only control
    bg_frame = frame
    bg_span = span
    markers.append({"name": "Crowd.BackgroundProbe", "frame": bg_frame, "thread_name": "Main Thread", "span_id": bg_span})
    events.append(
        {
            "frame": bg_frame,
            "thread_name": "Main Thread",
            "bytes": 160,
            "span_id": bg_span,
            "active_marker": "Crowd.BackgroundProbe",
            "parent_chain": "Main Thread > Crowd.BackgroundProbe",
            "inside_injection_probe": False,
            "inside_delayed_control": False,
            "inside_final_drain_control": False,
        }
    )
    path_c_samples.append({"sample_index": bg_frame, "bytes": 160, "count": 1})
    frame += 1
    span += 1

    # delayed_job_before_harvest control
    del_frame = frame
    del_span = span
    markers.append({"name": "Crowd.DelayedControlProbe", "frame": del_frame, "thread_name": "Worker 1", "span_id": del_span})
    events.append(
        {
            "frame": del_frame,
            "thread_name": "Worker 1",
            "bytes": 96,
            "span_id": del_span,
            "active_marker": "Crowd.DelayedControlProbe",
            "parent_chain": "CrowdAllocationProbeJob > Crowd.DelayedControlProbe",
            "inside_injection_probe": False,
            "inside_delayed_control": True,
            "inside_final_drain_control": False,
        }
    )
    path_c_samples.append({"sample_index": del_frame, "bytes": 96, "count": 1})
    frame += 1
    span += 1

    # final_drain_only control
    drn_frame = frame
    drn_span = span
    markers.append({"name": "Crowd.FinalDrainControlProbe", "frame": drn_frame, "thread_name": "Main Thread", "span_id": drn_span})
    events.append(
        {
            "frame": drn_frame,
            "thread_name": "Main Thread",
            "bytes": 96,
            "span_id": drn_span,
            "active_marker": "Crowd.FinalDrainControlProbe",
            "parent_chain": "Main Thread > Crowd.PostDrainCollect > Crowd.FinalDrainControlProbe",
            "inside_injection_probe": False,
            "inside_delayed_control": False,
            "inside_final_drain_control": True,
        }
    )
    path_c_samples.append({"sample_index": drn_frame, "bytes": 96, "count": 1})
    frame += 1
    span += 1

    # 7-site injections
    for site, tname, on_worker, chain in sites:
        markers.append({"name": "Crowd.InjectionProbe", "frame": frame, "thread_name": tname, "span_id": span})
        events.append(
            {
                "frame": frame,
                "thread_name": tname,
                "bytes": 96,
                "span_id": span,
                "active_marker": "Crowd.InjectionProbe",
                "parent_chain": chain,
                "inside_injection_probe": True,
                "inside_delayed_control": False,
                "inside_final_drain_control": False,
            }
        )
        path_c_samples.append({"sample_index": frame, "bytes": 96, "count": 1})
        site_meta.append(
            {
                "site": site,
                "span_id": span,
                "payload_bytes": 64,
                "fired_count": 1,
                "unity_frame": frame + 10,
                "executed_on_worker": on_worker,
            }
        )
        frame += 1
        span += 1

    pm_raw = {
        "case_id": "M_CAL_SMALL_WORLD",
        "identity": _make_identity("M_CAL_SMALL_WORLD"),
        "environment": _make_env(),
        "hz": 1_000_000_000,
        "main_thread_id": 1,
        "path_c_wrapped": False,
        "zero_alloc_meta": zero_meta,
        "single_probe_meta": single_meta,
        "site_injection_meta": site_meta,
        "gc_controls_meta": {
            "background_only": {"unity_frame": bg_frame + 10, "span_id": bg_span, "payload_bytes": 128},
            "delayed_job_before_harvest": {
                "schedule_unity_frame": del_frame + 10,
                "harvest_unity_frame": del_frame + 11,
                "span_id": del_span,
                "payload_bytes": 64,
            },
            "final_drain_only": {"unity_frame": drn_frame + 10, "span_id": drn_span, "payload_bytes": 64},
        },
        "path_c_samples": path_c_samples,
        "clock_calibration": {
            "hz": 1_000_000_000,
            "main_thread_id": 1,
            "serial_a": {"begin_tick": 100, "end_tick": 200},
            "serial_b": {"begin_tick": 200, "end_tick": 300},
            "parallel_overlap_spans": [
                {"step_id": 1, "category": "Ground", "begin_tick": 1000, "end_tick": 2000, "thread_id": 2, "main_thread_id": 1, "executed": True, "is_actual_job": True, "is_reserved_only": False},
                {"step_id": 1, "category": "Surface", "begin_tick": 1100, "end_tick": 2100, "thread_id": 3, "main_thread_id": 1, "executed": True, "is_actual_job": True, "is_reserved_only": False},
                {"step_id": 1, "category": "Air", "begin_tick": 1200, "end_tick": 2200, "thread_id": 4, "main_thread_id": 1, "executed": True, "is_actual_job": True, "is_reserved_only": False},
            ],
        },
        "native_calibration_grow_1_to_2_mib": [
            {"order": 1, "event": "alloc", "owner": "Shared", "physical_id": 1, "bytes": 1 * 1024 * 1024},
            {"order": 2, "event": "alloc", "owner": "Shared", "physical_id": 2, "bytes": 2 * 1024 * 1024},
            {"order": 3, "event": "free", "owner": "Shared", "physical_id": 1, "bytes": 1 * 1024 * 1024},
            {"order": 4, "event": "free", "owner": "Shared", "physical_id": 2, "bytes": 2 * 1024 * 1024},
        ],
        "native_calibration_40_40_sequential": [
            {"order": 1, "event": "alloc", "owner": "Ground", "physical_id": 1, "bytes": 40 * 1024 * 1024},
            {"order": 2, "event": "free", "owner": "Ground", "physical_id": 1, "bytes": 40 * 1024 * 1024},
            {"order": 3, "event": "alloc", "owner": "Surface", "physical_id": 2, "bytes": 40 * 1024 * 1024},
            {"order": 4, "event": "free", "owner": "Surface", "physical_id": 2, "bytes": 40 * 1024 * 1024},
        ],
        "native_calibration_40_40_overlap_negative": [
            {"order": 1, "event": "alloc", "owner": "Ground", "physical_id": 1, "bytes": 40 * 1024 * 1024},
            {"order": 2, "event": "alloc", "owner": "Surface", "physical_id": 2, "bytes": 40 * 1024 * 1024},
            {"order": 3, "event": "free", "owner": "Ground", "physical_id": 1, "bytes": 40 * 1024 * 1024},
            {"order": 4, "event": "free", "owner": "Surface", "physical_id": 2, "bytes": 40 * 1024 * 1024},
        ],
    }
    pb_raw = {"first_frame": 1, "last_frame": frame - 1, "frame_count": frame - 1, "markers": markers, "events": events}
    return pm_raw, pb_raw


def _make_valid_h() -> tuple[dict, dict]:
    h_raw = {
        "case_id": "H_EDITMODE_BENCH",
        "identity": _make_identity("H_EDITMODE_BENCH"),
        "environment": _make_env(),
        "solve_returns": [{"iteration": i, "status": "Complete", "waypoint_count": 5} for i in range(20)],
        "channel_returns": [{"iteration": i, "found": True, "chunk_count": 4} for i in range(1000)],
    }
    pb_raw = {
        "first_frame": 1,
        "last_frame": 4,
        "frame_count": 4,
        "markers": [
            {"name": "HpaStar.EmptySolve", "frame": 1, "thread_name": "Main Thread", "span_id": 0},
            {"name": "HpaStar.Solve20", "frame": 2, "thread_name": "Main Thread", "span_id": 0},
            {"name": "HpaStar.EmptyChannel", "frame": 3, "thread_name": "Main Thread", "span_id": 0},
            {"name": "HpaStar.Channel1000", "frame": 4, "thread_name": "Main Thread", "span_id": 0},
        ],
        "events": [],
    }
    return h_raw, pb_raw


def _make_valid_b() -> dict:
    frames = []
    spans = []
    sync_facts = []
    for step in range(1, 65):
        base = step * 10_000_000
        frames.append(
            {
                "step_id": step,
                "unity_frame": step,
                "ground_active": 600,
                "surface_active": 250,
                "air_active": 150,
                "outer_begin_tick": base,
                "outer_end_tick": base + 1_000_000,
                "shared_begin_tick": base + 10_000,
                "shared_end_tick": base + 100_000,
                "internal_sync_begin_tick": base + 800_000,
                "internal_sync_end_tick": base + 810_000,
                "transform_sync_begin_tick": base + 820_000,
                "transform_sync_end_tick": base + 900_000,
                "ground_begin_tick": base + 200_000,
                "ground_end_tick": base + 700_000,
                "surface_begin_tick": base + 200_000,
                "surface_end_tick": base + 650_000,
                "air_begin_tick": base + 200_000,
                "air_end_tick": base + 400_000,
            }
        )
        spans.extend(
            [
                {"step_id": step, "category": "Ground", "begin_tick": base + 200_000, "end_tick": base + 700_000, "thread_id": 2, "main_thread_id": 1, "executed": True, "is_actual_job": True, "is_reserved_only": False},
                {"step_id": step, "category": "Surface", "begin_tick": base + 200_000, "end_tick": base + 650_000, "thread_id": 3, "main_thread_id": 1, "executed": True, "is_actual_job": True, "is_reserved_only": False},
                {"step_id": step, "category": "Air", "begin_tick": base + 200_000, "end_tick": base + 400_000, "thread_id": 4, "main_thread_id": 1, "executed": True, "is_actual_job": True, "is_reserved_only": False},
            ]
        )
        for mode, cnt in (("Ground", 600), ("Surface", 250), ("Air", 150)):
            sync_facts.append(
                {
                    "step_id": step,
                    "mode": mode,
                    "expected_agent_count": cnt,
                    "synced_agent_count": cnt,
                    "transform_array_length": cnt,
                    "target_id_mismatch_count": 0,
                    "begin_tick": base + 820_000,
                    "end_tick": base + 900_000,
                    "thread_id": 1,
                }
            )
    return {
        "case_id": "B_T1_STD_1000_G4_OFF_AUTO",
        "identity": _make_identity("B_T1_STD_1000_G4_OFF_AUTO"),
        "environment": _make_env(),
        "hz": 1_000_000_000,
        "main_thread_id": 1,
        "require_profiler_b": False,
        "expected_population": {"ground": 600, "surface": 250, "air": 150},
        "frames": frames,
        "mode_spans": spans,
        "sync_facts": sync_facts,
        "path_c_frames": [{"frame": i, "bytes": 0, "count": 0, "valid": True, "wrapped": False} for i in range(64)],
    }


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
        self.assertTrue(MOD.evaluate_native_events(seq_events, limit_bytes=limit)["passed"])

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

    def test_gc_bc_independent_classification(self) -> None:
        c_frames = [{"frame": 10, "bytes": 64, "count": 1, "valid": True, "wrapped": False}]
        b_bg = [
            {
                "frame": 10,
                "bytes": 64,
                "thread_name": "Main Thread",
                "parent_chain": "Main Thread > Application.Tick > Application.TickSceneTracker > TestJobRunner",
            }
        ]
        self.assertTrue(MOD.evaluate_gc_bc(c_frames, b_bg, require_b=True)["passed"])

        b_target = [
            {
                "frame": 10,
                "bytes": 64,
                "thread_name": "Worker 1",
                "parent_chain": "Crowd.StepGround > BurstJob",
            }
        ]
        res_target = MOD.evaluate_gc_bc(c_frames, b_target, require_b=True)
        self.assertFalse(res_target["passed"])
        self.assertTrue(any(v["id"] == "GC_TARGET" for v in res_target["violations"]))

        b_unknown = [{"frame": 10, "bytes": 64, "thread_name": "Main Thread", "parent_chain": "Main Thread"}]
        res_unk = MOD.evaluate_gc_bc(c_frames, b_unknown, require_b=True)
        self.assertFalse(res_unk["passed"])
        self.assertTrue(any(v["id"] == "GC_UNKNOWN" for v in res_unk["violations"]))

    def test_calibration_passes_valid_and_rejects_unknown_event(self) -> None:
        pm_raw, pb_raw = _make_valid_calibration()
        ok = MOD.evaluate_calibration(pm_raw, pb_raw, self.config)
        self.assertTrue(ok["passed"], f"Expected valid calibration to pass, got: {ok['violations']}")

        # 不明イベント混入 -> GC_UNKNOWN で不合格
        pm_bad, pb_bad = copy.deepcopy(pm_raw), copy.deepcopy(pb_raw)
        pb_bad["events"].append(
            {
                "frame": 1,
                "thread_name": "Main Thread",
                "bytes": 40,
                "span_id": 0,
                "active_marker": "",
                "parent_chain": "Main Thread",
                "inside_injection_probe": False,
                "inside_delayed_control": False,
                "inside_final_drain_control": False,
            }
        )
        pm_bad["path_c_samples"][0]["bytes"] += 40
        pm_bad["path_c_samples"][0]["count"] += 1
        res_bad = MOD.evaluate_calibration(pm_bad, pb_bad, self.config)
        self.assertFalse(res_bad["passed"])
        self.assertTrue(any(v["id"] == "GC_UNKNOWN" for v in res_bad["violations"]))

    def test_calibration_rejects_vacuous_delayed_and_final_drain_controls(self) -> None:
        pm_raw, pb_raw = _make_valid_calibration()

        # 空虚な遅延回収対照 (該当割当イベントなし) -> GC_INCOMPLETE で不合格
        pm_del, pb_del = copy.deepcopy(pm_raw), copy.deepcopy(pb_raw)
        del_span = pm_del["gc_controls_meta"]["delayed_job_before_harvest"]["span_id"]
        pb_del["events"] = [e for e in pb_del["events"] if e["span_id"] != del_span]
        for s in pm_del["path_c_samples"]:
            if s["sample_index"] == 9:
                s["bytes"] = 0
                s["count"] = 0
        res_del = MOD.evaluate_calibration(pm_del, pb_del, self.config)
        self.assertFalse(res_del["passed"])
        self.assertTrue(any(v["id"] == "GC_INCOMPLETE" and "delayed_job_before_harvest" in v["detail"] for v in res_del["violations"]))

        # 空虚な最終排出対照 (該当割当イベントなし) -> GC_INCOMPLETE で不合格
        pm_drn, pb_drn = copy.deepcopy(pm_raw), copy.deepcopy(pb_raw)
        drn_span = pm_drn["gc_controls_meta"]["final_drain_only"]["span_id"]
        pb_drn["events"] = [e for e in pb_drn["events"] if e["span_id"] != drn_span]
        for s in pm_drn["path_c_samples"]:
            if s["sample_index"] == 10:
                s["bytes"] = 0
                s["count"] = 0
        res_drn = MOD.evaluate_calibration(pm_drn, pb_drn, self.config)
        self.assertFalse(res_drn["passed"])
        self.assertTrue(any(v["id"] == "GC_INCOMPLETE" and "final_drain_only" in v["detail"] for v in res_drn["violations"]))

    def test_triple_overlap_rejects_same_thread_main_thread_and_reserved(self) -> None:
        # 同一workerスレッド3区間 -> 拒否
        same_thread_spans = [
            {"step_id": 1, "category": "Ground", "begin_tick": 100, "end_tick": 300, "thread_id": 2, "main_thread_id": 1, "executed": True, "is_actual_job": True, "is_reserved_only": False},
            {"step_id": 1, "category": "Surface", "begin_tick": 120, "end_tick": 320, "thread_id": 2, "main_thread_id": 1, "executed": True, "is_actual_job": True, "is_reserved_only": False},
            {"step_id": 1, "category": "Air", "begin_tick": 140, "end_tick": 340, "thread_id": 2, "main_thread_id": 1, "executed": True, "is_actual_job": True, "is_reserved_only": False},
        ]
        res_same = MOD.check_triple_overlap(same_thread_spans, main_thread_id=1)
        self.assertEqual(res_same["overlap_steps"], 0)
        self.assertEqual(res_same["same_thread_overlap_rejected"], 1)

        # メインスレッドを含む3区間 -> 拒否
        main_spans = [
            {"step_id": 1, "category": "Ground", "begin_tick": 100, "end_tick": 300, "thread_id": 1, "main_thread_id": 1, "executed": True, "is_actual_job": True, "is_reserved_only": False},
            {"step_id": 1, "category": "Surface", "begin_tick": 120, "end_tick": 320, "thread_id": 2, "main_thread_id": 1, "executed": True, "is_actual_job": True, "is_reserved_only": False},
            {"step_id": 1, "category": "Air", "begin_tick": 140, "end_tick": 340, "thread_id": 3, "main_thread_id": 1, "executed": True, "is_actual_job": True, "is_reserved_only": False},
        ]
        res_main = MOD.check_triple_overlap(main_spans, main_thread_id=1)
        self.assertEqual(res_main["overlap_steps"], 0)
        self.assertEqual(res_main["main_thread_spans"], 1)

        # 予約のみ区間 -> 拒否
        reserved_spans = [
            {"step_id": 1, "category": "Ground", "begin_tick": 100, "end_tick": 300, "thread_id": 2, "main_thread_id": 1, "executed": True, "is_actual_job": True, "is_reserved_only": False},
            {"step_id": 1, "category": "Surface", "begin_tick": 120, "end_tick": 320, "thread_id": 3, "main_thread_id": 1, "executed": True, "is_actual_job": True, "is_reserved_only": True},
            {"step_id": 1, "category": "Air", "begin_tick": 140, "end_tick": 340, "thread_id": 4, "main_thread_id": 1, "executed": True, "is_actual_job": True, "is_reserved_only": False},
        ]
        res_res = MOD.check_triple_overlap(reserved_spans, main_thread_id=1)
        self.assertEqual(res_res["overlap_steps"], 0)
        self.assertEqual(res_res["reserved_only_spans"], 1)

    def test_benchmark_rejects_missing_transform_sync_and_outer_exclusion(self) -> None:
        b_ok = _make_valid_b()
        res_ok = MOD.evaluate_benchmark_case(b_ok, self.config)
        self.assertTrue(res_ok["passed"], f"Expected valid B to pass, got: {res_ok['violations']}")

        # TransformSync 欠落 -> SYNC 違反
        b_no_ts = copy.deepcopy(b_ok)
        del b_no_ts["frames"][0]["transform_sync_begin_tick"]
        res_no_ts = MOD.evaluate_benchmark_case(b_no_ts, self.config)
        self.assertFalse(res_no_ts["passed"])
        self.assertTrue(any(v["id"] == "SYNC" for v in res_no_ts["violations"]))

        # outer が TransformSync 完了より前に終わる -> SYNC 違反
        b_outer_early = copy.deepcopy(b_ok)
        b_outer_early["frames"][0]["outer_end_tick"] = b_outer_early["frames"][0]["transform_sync_end_tick"] - 1
        res_early = MOD.evaluate_benchmark_case(b_outer_early, self.config)
        self.assertFalse(res_early["passed"])
        self.assertTrue(any(v["id"] == "SYNC" for v in res_early["violations"]))

        # sync_facts 対象不一致 -> SYNC 違反
        b_mismatch = copy.deepcopy(b_ok)
        b_mismatch["sync_facts"][0]["target_id_mismatch_count"] = 1
        res_mis = MOD.evaluate_benchmark_case(b_mismatch, self.config)
        self.assertFalse(res_mis["passed"])
        self.assertTrue(any(v["id"] == "SYNC" for v in res_mis["violations"]))

    def test_identity_missing_rejected(self) -> None:
        b_no_id = _make_valid_b()
        del b_no_id["identity"]["candidate_sha"]
        res = MOD.evaluate_benchmark_case(b_no_id, self.config)
        self.assertFalse(res["passed"])
        self.assertTrue(any(v["id"] == "EVIDENCE" and "candidate_sha" in v["detail"] for v in res["violations"]))

        b_no_env = _make_valid_b()
        del b_no_env["environment"]
        res_env = MOD.evaluate_benchmark_case(b_no_env, self.config)
        self.assertFalse(res_env["passed"])
        self.assertTrue(any(v["id"] == "EVIDENCE" and "environment" in v["detail"] for v in res_env["violations"]))

    def test_h_rejects_missing_marker_even_with_zero_events(self) -> None:
        h_raw, pb_raw = _make_valid_h()
        res_ok = MOD.evaluate_h_case(h_raw, pb_raw, self.config)
        self.assertTrue(res_ok["passed"], f"Expected valid H to pass, got: {res_ok['violations']}")

        # 必須マーカー1件欠落 (イベント0件のまま) -> GC_INCOMPLETE で不合格
        pb_missing = copy.deepcopy(pb_raw)
        pb_missing["markers"] = [m for m in pb_missing["markers"] if m["name"] != "HpaStar.Channel1000"]
        res_ng = MOD.evaluate_h_case(h_raw, pb_missing, self.config)
        self.assertFalse(res_ng["passed"])
        self.assertTrue(any(v["id"] == "GC_INCOMPLETE" and "HpaStar.Channel1000" in v["detail"] for v in res_ng["violations"]))

    def test_calibration_boundary_window_guards(self) -> None:
        pm, pb = _make_valid_calibration()
        # 2フレーム以上を境界として除外しようとする改ざん -> EVIDENCE で拒否
        pm_wide = copy.deepcopy(pm)
        pm_wide["measured_profiler_frame_first"] = 3
        pm_wide["measured_profiler_frame_last"] = 16
        res_wide = MOD.evaluate_calibration(pm_wide, pb, self.config)
        self.assertFalse(res_wide["passed"])
        self.assertTrue(any(v["id"] == "EVIDENCE" and "measured profiler frame window" in v["detail"] for v in res_wide["violations"]))

        # attach境界フレーム0に対象GCイベントが漏れた場合 -> GC_TARGET で拒否
        pm_b = copy.deepcopy(pm)
        pb_b = copy.deepcopy(pb)
        pm_b["measured_profiler_frame_first"] = 1
        pm_b["measured_profiler_frame_last"] = 17
        pb_b["events"].append(
            {
                "frame": 0,
                "thread_name": "Main Thread",
                "thread_id": 1,
                "sample_index": 999,
                "bytes": 64,
                "span_id": 0,
                "active_marker": "Crowd.Warmup",
                "parent_chain": "Main Thread > Crowd.Warmup",
                "inside_injection_probe": False,
                "inside_delayed_control": False,
                "inside_final_drain_control": False,
            }
        )
        res_leak = MOD.evaluate_calibration(pm_b, pb_b, self.config)
        self.assertFalse(res_leak["passed"])
        self.assertTrue(any(v["id"] == "GC_TARGET" and "boundary frame 0" in v["detail"] for v in res_leak["violations"]))


if __name__ == "__main__":
    unittest.main()
