#!/usr/bin/env python3
"""独立判定器 tools/check-crowd-gates.py の単体テスト (段1再是正 8必須負例込み)。"""

from __future__ import annotations

import copy
from fractions import Fraction
import importlib.util
import json
from pathlib import Path
import tempfile
import unittest

MODULE_PATH = Path(__file__).resolve().parent.parent / "check-crowd-gates.py"
SPEC = importlib.util.spec_from_file_location("check_crowd_gates", MODULE_PATH)
assert SPEC is not None and SPEC.loader is not None
MOD = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(MOD)

CONFIG_PATH = Path(__file__).resolve().parent.parent / "crowd-gates-config.json"

DUMMY_SHA = "4a40c0f7344845097c56317346e986cea719559c"
DUMMY_CFG_SHA = "b69409576a442bb4931441f0a2d526eb74c08e1c76ed6829572bcf5dd137380c"
DUMMY_RAW_SHA = "16dd618b7ba7b621a64f06f51100b93955b875c50957586f4442375a1353c2b2"


def _make_identity(case_id: str) -> dict:
    return {
        "run_id": "test-run-1",
        "boot_id": "boot-4eddb240e657f3aa-pid1234",
        "candidate_sha": DUMMY_SHA,
        "config_sha256": DUMMY_CFG_SHA,
        "comparison_set": "stage1-unit",
        "scheduled_count": 3,
        "case_id": case_id,
        "trial": 1,
        "seed": 41,
        "actual_input_id": f"INPUT_{case_id}_9f8e7d6c",
    }


def _make_env() -> dict:
    return {
        "unity_version": "6000.6.11f1",
        "burst_enabled": True,
        "burst_version": "2.0.0",
        "safety_checks": True,
        "job_worker_count": 3,
        "cpu_model": "TestCPU",
        "cpu_logical_cores": 4,
        "system_load": "0.50 0.40 0.30",
        "os": "Linux",
    }


def _make_native_ledger(entries: list[dict], snapshots: list[dict]) -> dict:
    return {"hz": 10_000_000, "entries": entries, "snapshots": snapshots}


def _make_valid_calibration() -> tuple[dict, dict]:
    """全条件を満たす最小限の正常校正 (PlayMode生出力 + Path-B抽出結果) を構築する。"""
    sites = [
        ("Warmup", "Main Thread", "Main Thread > Crowd.Warmup > Crowd.InjectionProbe"),
        ("GroundStep", "Worker 1", "CrowdAllocationProbeJob > Crowd.InjectionProbe"),
        ("SurfaceStep", "Worker 2", "CrowdAllocationProbeJob > Crowd.InjectionProbe"),
        ("AirStep", "Worker 3", "CrowdAllocationProbeJob > Crowd.InjectionProbe"),
        ("PostDrainCollect", "Main Thread", "Main Thread > Crowd.PostDrainCollect > Crowd.InjectionProbe"),
        ("TransformSync", "Main Thread", "Main Thread > Crowd.TransformSync > Crowd.InjectionProbe"),
        ("DestructionApply", "Main Thread", "Main Thread > Crowd.DestructionApply > Crowd.InjectionProbe"),
    ]
    markers = []
    events = []
    flow_events = []
    path_c_samples = []
    zero_meta = []
    single_meta = []
    site_meta = []

    frame = 0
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
                "start_ns": 1000 + frame * 1000,
                "span_id": span,
                "active_marker": "Crowd.SingleAllocProbe",
                "parent_chain": "Main Thread > Crowd.SingleAllocProbe",
                "flow_ids": [],
                "callstack": [],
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
            "start_ns": 1000 + bg_frame * 1000,
            "span_id": bg_span,
            "active_marker": "Crowd.BackgroundProbe",
            "parent_chain": "Main Thread > Crowd.BackgroundProbe",
            "flow_ids": [],
            "callstack": [],
        }
    )
    path_c_samples.append({"sample_index": bg_frame, "bytes": 160, "count": 1})
    frame += 1
    span += 1

    # delayed_job_before_harvest control: schedule on frame N, execute on frame N+1 with real flow 1001
    del_sched_frame = frame
    path_c_samples.append({"sample_index": del_sched_frame, "bytes": 0, "count": 0})
    flow_events.append({"flow_id": 1001, "flow_type": "Begin", "frame": del_sched_frame, "thread_name": "Main Thread"})
    frame += 1

    del_exec_frame = frame
    del_span = span
    markers.append({"name": "Crowd.DelayedControlProbe", "frame": del_exec_frame, "thread_name": "Worker 1", "span_id": del_span})
    flow_events.append({"flow_id": 1001, "flow_type": "Next", "frame": del_exec_frame, "thread_name": "Worker 1"})
    flow_events.append({"flow_id": 1001, "flow_type": "End", "frame": del_exec_frame, "thread_name": "Main Thread"})
    events.append(
        {
            "frame": del_exec_frame,
            "thread_name": "Worker 1",
            "bytes": 96,
            "start_ns": 1000 + del_exec_frame * 1000,
            "span_id": del_span,
            "active_marker": "Crowd.DelayedControlProbe",
            "parent_chain": "CrowdAllocationProbeJob > Crowd.DelayedControlProbe",
            "flow_ids": [1001],
            "callstack": [],
        }
    )
    path_c_samples.append({"sample_index": del_exec_frame, "bytes": 96, "count": 1})
    frame += 1
    span += 1

    # 7-site injections
    for site, tname, chain in sites:
        markers.append({"name": "Crowd.InjectionProbe", "frame": frame, "thread_name": tname, "span_id": span})
        events.append(
            {
                "frame": frame,
                "thread_name": tname,
                "bytes": 96,
                "start_ns": 1000 + frame * 1000,
                "span_id": span,
                "active_marker": "Crowd.InjectionProbe",
                "parent_chain": chain,
                "flow_ids": [],
                "callstack": [],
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
            }
        )
        frame += 1
        span += 1

    # final_drain_only at recording end (after all 7 sites)
    drn_frame = frame
    drn_span = span
    markers.append({"name": "Crowd.FinalDrainControlProbe", "frame": drn_frame, "thread_name": "Main Thread", "span_id": drn_span})
    events.append(
        {
            "frame": drn_frame,
            "thread_name": "Main Thread",
            "bytes": 96,
            "start_ns": 1000 + drn_frame * 1000,
            "span_id": drn_span,
            "active_marker": "Crowd.FinalDrainControlProbe",
            "parent_chain": "Main Thread > Crowd.PostDrainCollect > Crowd.FinalDrainControlProbe",
            "flow_ids": [1009],
            "callstack": [],
        }
    )
    path_c_samples.append({"sample_index": drn_frame, "bytes": 96, "count": 1})
    frame += 1

    # Real crowd job samples (3 distinct non-main workers overlapping Ground/Surface/Air)
    job_samples = [
        {"name": "BurstGroundCrowdAvoidanceJob (Burst)", "frame": 10, "thread_name": "Worker 0", "thread_id": 101, "start_ns": 1000, "end_ns": 2000},
        {"name": "BurstSurfaceOrcaAvoidanceJob (Burst)", "frame": 10, "thread_name": "Worker 1", "thread_id": 102, "start_ns": 1100, "end_ns": 2100},
        {"name": "BurstAirCrowdAvoidanceJob (Burst)", "frame": 10, "thread_name": "Worker 2", "thread_id": 103, "start_ns": 1200, "end_ns": 2200},
    ]

    pm_raw = {
        "case_id": "M_CAL_SMALL_WORLD",
        "identity": _make_identity("M_CAL_SMALL_WORLD"),
        "environment": _make_env(),
        "hz": 10_000_000,
        "main_thread_id": 1,
        "path_c_capacity": 512,
        "raw_profile_sha256": DUMMY_RAW_SHA,
        "zero_alloc_meta": zero_meta,
        "single_probe_meta": single_meta,
        "site_injection_meta": site_meta,
        "gc_controls_meta": {
            "background_only": {"unity_frame": bg_frame + 10, "span_id": bg_span, "payload_bytes": 128},
            "delayed_job_before_harvest": {
                "schedule_unity_frame": del_sched_frame + 10,
                "executed_unity_frame": del_exec_frame + 10,
                "harvest_unity_frame": del_exec_frame + 10,
                "span_id": del_span,
                "flow_id": 1001,
                "payload_bytes": 64,
            },
            "final_drain_only": {"unity_frame": drn_frame + 10, "span_id": drn_span, "flow_id": 1009, "payload_bytes": 64},
        },
        "path_c_samples": path_c_samples,
        "clock_calibration": {
            "hz": 10_000_000,
            "main_thread_id": 1,
            "serial_a": {"begin_tick": 100, "end_tick": 200},
            "serial_b": {"begin_tick": 200, "end_tick": 300},
            "clock_worker_control": [
                {"job_name": "CrowdTimedCalibrationJob", "worker_slot": 0, "begin_tick": 1000, "end_tick": 2000, "thread_id": 2, "main_thread_id": 1},
                {"job_name": "CrowdTimedCalibrationJob", "worker_slot": 1, "begin_tick": 1100, "end_tick": 2100, "thread_id": 3, "main_thread_id": 1},
                {"job_name": "CrowdTimedCalibrationJob", "worker_slot": 2, "begin_tick": 1200, "end_tick": 2200, "thread_id": 4, "main_thread_id": 1},
            ],
        },
        "native_calibration_grow_1_to_2_mib": _make_native_ledger(
            [
                {"order": 1, "tick": 100, "event": "alloc", "owner": "Shared", "physical_id": 1, "bytes": 1 * 1024 * 1024},
                {"order": 2, "tick": 200, "event": "alloc", "owner": "Shared", "physical_id": 2, "bytes": 2 * 1024 * 1024},
                {"order": 3, "tick": 300, "event": "free", "owner": "Shared", "physical_id": 1, "bytes": 1 * 1024 * 1024},
                {"order": 4, "tick": 400, "event": "free", "owner": "Shared", "physical_id": 2, "bytes": 2 * 1024 * 1024},
            ],
            [
                {"order": 2, "tick": 201, "total_bytes": 3 * 1024 * 1024, "active_block_count": 2, "active_alias_count": 0, "active_physical_ids": [1, 2]},
                {"order": 4, "tick": 401, "total_bytes": 0, "active_block_count": 0, "active_alias_count": 0, "active_physical_ids": []},
            ],
        ),
        "native_calibration_alias_control": _make_native_ledger(
            [
                {"order": 1, "tick": 500, "event": "alloc", "owner": "Shared", "physical_id": 1, "bytes": 16 * 1024 * 1024},
                {"order": 2, "tick": 510, "event": "alias_add", "owner": "ChildAlias", "physical_id": 1, "alias_id": 1, "bytes": 0},
                {"order": 3, "tick": 520, "event": "alias_remove", "owner": "ChildAlias", "physical_id": 1, "alias_id": 1, "bytes": 0},
                {"order": 4, "tick": 530, "event": "free", "owner": "Shared", "physical_id": 1, "bytes": 16 * 1024 * 1024},
            ],
            [
                {"order": 2, "tick": 511, "total_bytes": 16 * 1024 * 1024, "active_block_count": 1, "active_alias_count": 1, "active_physical_ids": [1]},
                {"order": 4, "tick": 531, "total_bytes": 0, "active_block_count": 0, "active_alias_count": 0, "active_physical_ids": []},
            ],
        ),
        "native_calibration_40_40_sequential": _make_native_ledger(
            [
                {"order": 1, "tick": 600, "event": "alloc", "owner": "Ground", "physical_id": 1, "bytes": 40 * 1024 * 1024},
                {"order": 2, "tick": 610, "event": "free", "owner": "Ground", "physical_id": 1, "bytes": 40 * 1024 * 1024},
                {"order": 3, "tick": 620, "event": "alloc", "owner": "Surface", "physical_id": 2, "bytes": 40 * 1024 * 1024},
                {"order": 4, "tick": 630, "event": "free", "owner": "Surface", "physical_id": 2, "bytes": 40 * 1024 * 1024},
            ],
            [{"order": 4, "tick": 631, "total_bytes": 0, "active_block_count": 0, "active_alias_count": 0, "active_physical_ids": []}],
        ),
        "native_calibration_40_40_overlap_negative": _make_native_ledger(
            [
                {"order": 1, "tick": 700, "event": "alloc", "owner": "Ground", "physical_id": 1, "bytes": 40 * 1024 * 1024},
                {"order": 2, "tick": 710, "event": "alloc", "owner": "Surface", "physical_id": 2, "bytes": 40 * 1024 * 1024},
                {"order": 3, "tick": 720, "event": "free", "owner": "Ground", "physical_id": 1, "bytes": 40 * 1024 * 1024},
                {"order": 4, "tick": 730, "event": "free", "owner": "Surface", "physical_id": 2, "bytes": 40 * 1024 * 1024},
            ],
            [{"order": 2, "tick": 711, "total_bytes": 80 * 1024 * 1024, "active_block_count": 2, "active_alias_count": 0, "active_physical_ids": [1, 2]}],
        ),
    }
    pb_raw = {
        "raw_profile_sha256": DUMMY_RAW_SHA,
        "first_frame": 0,
        "last_frame": frame - 1,
        "frame_count": frame,
        "markers": markers,
        "job_samples": job_samples,
        "flow_events": flow_events,
        "events": events,
    }
    return pm_raw, pb_raw


def _make_valid_h() -> tuple[dict, dict]:
    h_raw = {
        "case_id": "H_EDITMODE_BENCH",
        "identity": _make_identity("H_EDITMODE_BENCH"),
        "environment": _make_env(),
        "raw_profile_sha256": DUMMY_RAW_SHA,
        "path_c_samples": [
            {"sample_index": 0, "bytes": 0, "count": 0},
            {"sample_index": 1, "bytes": 0, "count": 0},
            {"sample_index": 2, "bytes": 0, "count": 0},
            {"sample_index": 3, "bytes": 0, "count": 0},
        ],
        "solve_returns": [{"iteration": i, "status": "Complete", "waypoint_count": 5} for i in range(20)],
        "channel_returns": [{"iteration": i, "found": True, "chunk_count": 4} for i in range(1000)],
    }
    pb_raw = {
        "raw_profile_sha256": DUMMY_RAW_SHA,
        "first_frame": 0,
        "last_frame": 3,
        "frame_count": 4,
        "markers": [
            {"name": "HpaStar.EmptySolve", "frame": 0, "thread_name": "Main Thread", "span_id": 0},
            {"name": "HpaStar.Solve20", "frame": 1, "thread_name": "Main Thread", "span_id": 0},
            {"name": "HpaStar.EmptyChannel", "frame": 2, "thread_name": "Main Thread", "span_id": 0},
            {"name": "HpaStar.Channel1000", "frame": 3, "thread_name": "Main Thread", "span_id": 0},
        ],
        "events": [],
    }
    return h_raw, pb_raw


def _make_valid_b() -> dict:
    """B Tier1 標準 1000体 (421フレーム + 個体単位同期 + 資源/消費 + 実Job三重重なり) の完全正常入力。"""
    expected_bindings = []
    mode_aids = {}
    mode_tids = {}
    for mode, cnt, base_id in (("Ground", 600, 1000), ("Surface", 250, 2000), ("Air", 150, 3000)):
        aids = [base_id + i for i in range(cnt)]
        tids = [50000 + base_id + i for i in range(cnt)]
        mode_aids[mode] = aids
        mode_tids[mode] = tids
        for i in range(cnt):
            expected_bindings.append(
                {"mode": mode, "agent_id": aids[i], "local_index": i, "expected_transform_id": tids[i]}
            )

    frames = []
    job_samples = []
    sync_facts = []
    for step in range(1, 422):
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
                "sync_window_begin_tick": base + 800_000,
                "sync_window_end_tick": base + 900_000,
                "ground_begin_tick": base + 200_000,
                "ground_end_tick": base + 700_000,
                "surface_begin_tick": base + 200_000,
                "surface_end_tick": base + 650_000,
                "air_begin_tick": base + 200_000,
                "air_end_tick": base + 400_000,
            }
        )
        if step == 61:
            job_samples.extend(
                [
                    {"name": "BurstGroundCrowdAvoidanceJob (Burst)", "frame": step, "thread_name": "Worker 0", "thread_id": 2, "start_ns": base + 200_000, "end_ns": base + 700_000},
                    {"name": "BurstSurfaceOrcaAvoidanceJob (Burst)", "frame": step, "thread_name": "Worker 1", "thread_id": 3, "start_ns": base + 200_000, "end_ns": base + 650_000},
                    {"name": "BurstAirCrowdAvoidanceJob (Burst)", "frame": step, "thread_name": "Worker 2", "thread_id": 4, "start_ns": base + 200_000, "end_ns": base + 400_000},
                ]
            )
        for mode in ("Ground", "Surface", "Air"):
            sync_facts.append(
                {
                    "step_id": step,
                    "mode": mode,
                    "agent_ids": list(mode_aids[mode]),
                    "actual_transform_ids": list(mode_tids[mode]),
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
        "path_c_capacity": 1024,
        "expected_sync_bindings": expected_bindings,
        "frames": frames,
        "job_samples": job_samples,
        "sync_facts": sync_facts,
        "resource_facts": [
            {
                "step_id": s,
                "shared_bytes": 1024,
                "ground_bytes": 2048,
                "surface_bytes": 2048,
                "air_bytes": 1024,
                "total_bytes": 6144,
                "peak_total_bytes": 6144,
                "ground_active_tiles": 16,
                "surface_active_chunks": 16,
                "ground_lru_evictions": 0,
                "surface_lru_evictions": 0,
            }
            for s in range(1, 422)
        ],
        "consumption_facts": [
            {
                "step_id": s,
                "active_goal_count": 4,
                "goal_ranks": [{"rank": g, "goal_id": g, "priority": 1.0} for g in range(1, 5)],
                "goal_consumptions": [
                    {
                        "agent_id": 0,
                        "mode": "Ground",
                        "requested_goal_id": g,
                        "assigned_slot": g - 1,
                        "effective_goal_id": g,
                        "goal_rank": g,
                        "consuming_agent_count": 150,
                        "world_version": 1,
                    }
                    for g in range(1, 5)
                ],
            }
            for s in range(1, 422)
        ],
        "path_c_frames": [{"frame": i, "bytes": 0, "count": 0} for i in range(422)],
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

    def test_valid_calibration_passes(self) -> None:
        pm, pb = _make_valid_calibration()
        res = MOD.evaluate_calibration(pm, pb, self.config)
        self.assertTrue(res["passed"], f"Expected valid calibration to pass, got {res['violations']}")

    def test_valid_h_passes(self) -> None:
        h_raw, pb_raw = _make_valid_h()
        res = MOD.evaluate_h_case(h_raw, pb_raw, self.config)
        self.assertTrue(res["passed"], f"Expected valid H to pass, got {res['violations']}")

    def test_valid_b_passes(self) -> None:
        b_raw = _make_valid_b()
        res = MOD.evaluate_benchmark_case(b_raw, self.config)
        self.assertTrue(res["passed"], f"Expected valid B to pass, got {res['violations']}")

    # === 必須負例 1: 境界フレームの不明イベントを拒否 ===
    def test_boundary_unknown_rejected(self) -> None:
        pm, pb = _make_valid_calibration()
        pb["events"].append(
            {
                "frame": 0,
                "thread_name": "Main Thread",
                "bytes": 40,
                "start_ns": 500,
                "span_id": 0,
                "active_marker": "",
                "parent_chain": "Main Thread",
                "flow_ids": [],
                "callstack": [],
            }
        )
        pm["path_c_samples"][0]["bytes"] += 40
        pm["path_c_samples"][0]["count"] += 1
        res = MOD.evaluate_calibration(pm, pb, self.config)
        self.assertFalse(res["passed"])
        self.assertTrue(any(v["id"] == "GC_UNKNOWN" for v in res["violations"]))

    # === 必須負例 2: 境界含む Path-B 欠落 (Path-C と不一致) を拒否 ===
    def test_pathb_missing_rejected(self) -> None:
        pm, pb = _make_valid_calibration()
        pm["path_c_samples"][0]["bytes"] += 527
        pm["path_c_samples"][0]["count"] += 11
        res = MOD.evaluate_calibration(pm, pb, self.config)
        self.assertFalse(res["passed"])
        self.assertTrue(any(v["id"] == "GC_INCOMPLETE" for v in res["violations"]))

    # === 必須負例 3: スピンJobの三区間を群衆三重実働として拒否 ===
    def test_spin_job_triple_overlap_rejected(self) -> None:
        pm, pb = _make_valid_calibration()
        pb["job_samples"] = [
            {"name": "CrowdTimedCalibrationJob", "category": "Ground", "frame": 10, "thread_name": "Worker 0", "thread_id": 101, "start_ns": 1000, "end_ns": 2000},
            {"name": "CrowdTimedCalibrationJob", "category": "Surface", "frame": 10, "thread_name": "Worker 1", "thread_id": 102, "start_ns": 1100, "end_ns": 2100},
            {"name": "CrowdTimedCalibrationJob", "category": "Air", "frame": 10, "thread_name": "Worker 2", "thread_id": 103, "start_ns": 1200, "end_ns": 2200},
        ]
        res = MOD.evaluate_calibration(pm, pb, self.config)
        self.assertFalse(res["passed"])
        self.assertTrue(any(v["id"] == "OVERLAP" for v in res["violations"]))

    # === 必須負例 4: 開始/終了プローブによるキュー待ち区間を拒否 ===
    def test_queue_wait_span_rejected(self) -> None:
        b_raw = _make_valid_b()
        b_raw["job_samples"] = [
            {"name": "CrowdJobStartProbeJob", "category": "Ground", "frame": 61, "thread_name": "Worker 0", "thread_id": 2, "start_ns": 1000, "end_ns": 5000},
            {"name": "CrowdJobEndProbeJob", "category": "Surface", "frame": 61, "thread_name": "Worker 1", "thread_id": 3, "start_ns": 1100, "end_ns": 5100},
            {"name": "CrowdJobEndProbeJob", "category": "Air", "frame": 61, "thread_name": "Worker 2", "thread_id": 4, "start_ns": 1200, "end_ns": 5200},
        ]
        res = MOD.evaluate_benchmark_case(b_raw, self.config)
        self.assertFalse(res["passed"])
        self.assertTrue(any(v["id"] == "OVERLAP" for v in res["violations"]))

    # === 必須負例 5: 同期の個体対応違い (自己申告 0 なしでも生ID不一致を検出) ===
    def test_sync_entity_id_mismatch_rejected(self) -> None:
        b_raw = _make_valid_b()
        # Step 1 Ground の先頭個体の書戻し先 Transform ID だけを別個体へ付け替える
        b_raw["sync_facts"][0]["actual_transform_ids"][0] = b_raw["sync_facts"][0]["actual_transform_ids"][1]
        res = MOD.evaluate_benchmark_case(b_raw, self.config)
        self.assertFalse(res["passed"])
        self.assertTrue(any(v["id"] == "SYNC" for v in res["violations"]))

    # === 必須負例 6: H の Path-C 欠落を拒否 ===
    def test_h_pathc_missing_rejected(self) -> None:
        h_raw, pb_raw = _make_valid_h()
        del h_raw["path_c_samples"]
        res = MOD.evaluate_h_case(h_raw, pb_raw, self.config)
        self.assertFalse(res["passed"])
        self.assertTrue(any(v["id"] == "GC_INCOMPLETE" for v in res["violations"]))

    # === 必須負例 7: 不完全な合成 B (421未満フレーム) を拒否 ===
    def test_incomplete_synthetic_b_rejected(self) -> None:
        b_raw = _make_valid_b()
        b_raw["frames"] = b_raw["frames"][:64]
        res = MOD.evaluate_benchmark_case(b_raw, self.config)
        self.assertFalse(res["passed"])
        self.assertTrue(any(v["id"] == "EVIDENCE" for v in res["violations"]))

    # === 必須負例 8: 同定欠落 (comparison_set / scheduled_count / raw_profile_sha256) を拒否 ===
    def test_identity_missing_rejected(self) -> None:
        pm, pb = _make_valid_calibration()
        del pm["identity"]["comparison_set"]
        del pm["raw_profile_sha256"]
        res = MOD.evaluate_calibration(pm, pb, self.config)
        self.assertFalse(res["passed"])
        self.assertTrue(any(v["id"] == "EVIDENCE" for v in res["violations"]))

    # === 追加検査: H マーカー重複・XML失敗・Native別名/snapshot ===
    def test_h_duplicate_marker_rejected(self) -> None:
        h_raw, pb_raw = _make_valid_h()
        pb_raw["markers"].append({"name": "HpaStar.Solve20", "frame": 1, "thread_name": "Main Thread", "span_id": 0})
        res = MOD.evaluate_h_case(h_raw, pb_raw, self.config)
        self.assertFalse(res["passed"])
        self.assertTrue(any(v["id"] == "GC_INCOMPLETE" for v in res["violations"]))

    def test_xml_failed_rejected_in_ticket(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            td = Path(tmp)
            xml_path = td / "results.xml"
            xml_path.write_text('<test-run total="1" passed="0" failed="1" skipped="0" inconclusive="0"></test-run>', encoding="utf-8")
            h_raw, pb_raw = _make_valid_h()
            (td / "h_raw.json").write_text(json.dumps(h_raw), encoding="utf-8")
            (td / "h_pb.json").write_text(json.dumps(pb_raw), encoding="utf-8")
            ticket = {
                "run_id": "test-run-1",
                "candidate_sha": DUMMY_SHA,
                "config_sha256": MOD.sha256_file(CONFIG_PATH),
                "comparison_set": "stage1-unit",
                "scheduled_count": 1,
                "trial": 1,
                "seed": 41,
                "environment": _make_env(),
                "cases": [
                    {
                        "case_id": "H_EDITMODE_BENCH",
                        "role": "h_causal_check",
                        "raw_path": "h_raw.json",
                        "pathb_extracted_path": "h_pb.json",
                        "unity_xml_path": "results.xml",
                    }
                ],
            }
            ticket_path = td / "ticket.json"
            ticket_path.write_text(json.dumps(ticket), encoding="utf-8")
            report = MOD.evaluate_ticket(ticket_path, CONFIG_PATH)
            self.assertTrue(any(v["id"] == "CASE_SET" for v in report["ticket_violations"]))


if __name__ == "__main__":
    unittest.main()
