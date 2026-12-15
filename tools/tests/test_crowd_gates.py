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


def _make_native_ledger(events: list[dict], snapshots: list[dict]) -> dict:
    return {"hz": 10_000_000, "events": events, "snapshots": snapshots}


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

    # Frame 0: 接続境界フレーム (群衆なし、プロファイラメタデータ収集のみ)
    path_c_samples.append({"sample_index": 0, "bytes": 192, "count": 1})
    events.append(
        {
            "frame": 0,
            "thread_name": "Main Thread",
            "bytes": 192,
            "start_ns": 500,
            "span_id": 0,
            "active_marker": "",
            "parent_chain": "Main Thread > Profiler.CollectMethodsMetadata",
            "flow_ids": [],
            "callstack": [
                "0x413271dc",
                "UnityKits.Pathfinding.Tests.PlayMode.dll!::<Stage1_Calibration>d__4.MoveNext()",
            ],
        }
    )

    frame = 1
    span = 10
    session_begin_span = span
    markers.append({"name": "Crowd.SessionBegin", "frame": frame, "thread_name": "Main Thread", "span_id": session_begin_span})
    span += 1

    # 5 zero-alloc loops (frames 1..5)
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
    span += 1
    session_end_span = span
    markers.append({"name": "Crowd.SessionEnd", "frame": drn_frame, "thread_name": "Main Thread", "span_id": session_end_span})
    frame += 1

    # 切断境界フレーム (群衆なし)
    path_c_samples.append({"sample_index": frame, "bytes": 0, "count": 0})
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
        "session_begin_span_id": session_begin_span,
        "session_end_span_id": session_end_span,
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
            {"sample_index": 4, "bytes": 0, "count": 0},
            {"sample_index": 5, "bytes": 0, "count": 0},
        ],
        "solve_returns": [{"iteration": i, "status": "Complete", "waypoint_count": 5} for i in range(20)],
        "channel_returns": [{"iteration": i, "found": True, "chunk_count": 4} for i in range(1000)],
    }
    pb_raw = {
        "raw_profile_sha256": DUMMY_RAW_SHA,
        "first_frame": 0,
        "last_frame": 5,
        "frame_count": 6,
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
                "shared_begin_tick": base,
                "shared_end_tick": base + 100_000,
                "destruction_begin_tick": base + 100_000,
                "destruction_end_tick": base + 120_000,
                "internal_sync_begin_tick": base + 800_000,
                "internal_sync_end_tick": base + 840_000,
                "sync_join_post_begin_tick": base + 800_000,
                "sync_join_post_end_tick": base + 820_000,
                "sync_memory_begin_tick": base + 820_000,
                "sync_memory_end_tick": base + 840_000,
                "sync_sink_record_begin_tick": base + 840_000,
                "sync_sink_record_end_tick": base + 860_000,
                "transform_sync_begin_tick": base + 860_000,
                "transform_sync_end_tick": base + 940_000,
                "sync_binding_record_begin_tick": base + 940_000,
                "sync_binding_record_end_tick": base + 1_000_000,
                "sync_window_begin_tick": base + 800_000,
                "sync_window_end_tick": base + 1_000_000,
                "ground_pre_begin_tick": base + 120_000,
                "ground_pre_end_tick": base + 200_000,
                "ground_begin_tick": base + 120_000,
                "ground_end_tick": base + 800_000,
                "surface_pre_begin_tick": base + 120_000,
                "surface_pre_end_tick": base + 180_000,
                "surface_begin_tick": base + 200_000,
                "surface_end_tick": base + 650_000,
                "surface_post_begin_tick": base + 780_000,
                "surface_post_end_tick": base + 800_000,
                "air_pre_begin_tick": base + 120_000,
                "air_pre_end_tick": base + 150_000,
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

    # === 新規正常例: 境界のB/C件数差だけ・境界の空チェーン割当だけ・段2前の三重重なり0だけでは段1締め判定が落ちない ===
    def test_stage1_closeout_allows_boundary_diff_and_pre_stage2_zero_overlap(self) -> None:
        pm, pb = _make_valid_calibration()
        # 境界フレーム0に B/C 差と空チェーン割当を追加 (群衆マーカー・対象コードなし)
        pm["path_c_samples"][0]["bytes"] += 527
        pm["path_c_samples"][0]["count"] += 11
        pb["events"].append(
            {
                "frame": 0,
                "thread_name": "Timer-Scheduler",
                "bytes": 64,
                "start_ns": 510,
                "span_id": 0,
                "active_marker": "",
                "parent_chain": "",
                "flow_ids": [],
                "callstack": ["0x40c6405f", "0x40c634fb"],
            }
        )
        # 切断境界フレームに B 側のみの背景割当
        last_fr = pb["last_frame"]
        pb["events"].append(
            {
                "frame": last_fr,
                "thread_name": "Main Thread",
                "bytes": 128,
                "start_ns": 999999,
                "span_id": 0,
                "active_marker": "",
                "parent_chain": "Main Thread > Profiler.FlushCounters",
                "flow_ids": [],
                "callstack": [],
            }
        )
        # 段2前の逐次本体: 実群衆Jobが時間的に重ならない (三重重なり0)
        pb["job_samples"] = [
            {"name": "BurstGroundCrowdAvoidanceJob (Burst)", "frame": 10, "thread_name": "Worker 0", "thread_id": 101, "start_ns": 1000, "end_ns": 2000},
            {"name": "BurstSurfaceOrcaAvoidanceJob (Burst)", "frame": 10, "thread_name": "Worker 1", "thread_id": 102, "start_ns": 2000, "end_ns": 3000},
            {"name": "BurstAirCrowdAvoidanceJob (Burst)", "frame": 10, "thread_name": "Worker 2", "thread_id": 103, "start_ns": 3000, "end_ns": 4000},
        ]
        # 段1互換モード (require_crowd_triple_overlap=False) では PARALLEL_MISSING は診断止まり
        res = MOD.evaluate_calibration(pm, pb, self.config, require_crowd_triple_overlap=False)
        self.assertTrue(res["passed"], f"Expected stage1 closeout to pass, got {res['violations']}")
        self.assertEqual(res["boundary_summary"]["connect"]["unproven_count"], 1)
        self.assertEqual(res["boundary_summary"]["connect"]["unproven_threads"], ["Timer-Scheduler"])
        self.assertTrue(any(d["id"] == "PARALLEL_MISSING" for d in res["diagnostics"]))

        # 明示的に require_crowd_triple_overlap=True を指定した場合は PARALLEL_MISSING で落ちること
        res_s2 = MOD.evaluate_calibration(pm, pb, self.config, require_crowd_triple_overlap=True)
        self.assertFalse(res_s2["passed"])
        self.assertTrue(any(v["id"] == "PARALLEL_MISSING" for v in res_s2["violations"]))

    # === 必須負例 1: 境界へかかる群衆区間 (マーカー・実群衆Job・Hマーカー) を拒否 ===
    def test_boundary_crowd_marker_and_job_rejected(self) -> None:
        pm, pb = _make_valid_calibration()
        pb["markers"].append({"name": "Crowd.Warmup", "frame": 0, "thread_name": "Main Thread", "span_id": 999})
        res = MOD.evaluate_calibration(pm, pb, self.config)
        self.assertFalse(res["passed"])
        self.assertTrue(any(v["id"] == "BOUNDARY_CONTAMINATION" for v in res["violations"]))

        pm2, pb2 = _make_valid_calibration()
        pb2["job_samples"].append(
            {"name": "BurstGroundCrowdAvoidanceJob (Burst)", "frame": 0, "thread_name": "Worker 0", "thread_id": 101, "start_ns": 100, "end_ns": 200}
        )
        res2 = MOD.evaluate_calibration(pm2, pb2, self.config)
        self.assertFalse(res2["passed"])
        self.assertTrue(any(v["id"] == "BOUNDARY_CONTAMINATION" for v in res2["violations"]))

        h_raw, h_pb = _make_valid_h()
        h_pb["markers"][0]["frame"] = 0
        res_h = MOD.evaluate_h_case(h_raw, h_pb, self.config)
        self.assertFalse(res_h["passed"])
        self.assertTrue(any(v["id"] == "BOUNDARY_CONTAMINATION" for v in res_h["violations"]))

    # === 必須負例 2: 境界の対象割当 (対象コード呼出列) を拒否 ===
    def test_boundary_target_allocation_rejected(self) -> None:
        pm, pb = _make_valid_calibration()
        pb["events"].append(
            {
                "frame": 0,
                "thread_name": "Main Thread",
                "bytes": 64,
                "start_ns": 550,
                "span_id": 0,
                "active_marker": "",
                "parent_chain": "Main Thread",
                "flow_ids": [],
                "callstack": ["UnityKits.Pathfinding.dll!UnityKits.Pathfinding.Crowd::CrowdNavigationWorld.Step()"],
            }
        )
        res = MOD.evaluate_calibration(pm, pb, self.config)
        self.assertFalse(res["passed"])
        self.assertTrue(any(v["id"] == "BOUNDARY_CONTAMINATION" for v in res["violations"]))

    # === 必須負例 3: 内側の Path-B / Path-C 不一致を拒否 (境界差分で救済しない) ===
    def test_interior_pathb_missing_rejected(self) -> None:
        pm, pb = _make_valid_calibration()
        pm["path_c_samples"][2]["bytes"] += 128
        pm["path_c_samples"][2]["count"] += 1
        res = MOD.evaluate_calibration(pm, pb, self.config)
        self.assertFalse(res["passed"])
        self.assertTrue(any(v["id"] == "GC_INCOMPLETE" for v in res["violations"]))

    # === 必須負例 4: 内側の空チェーン不明 (16進のみ呼出列) を証明済み背景にせず GC_UNKNOWN で拒否 ===
    def test_interior_empty_chain_hex_unknown_rejected(self) -> None:
        pm, pb = _make_valid_calibration()
        pb["events"].append(
            {
                "frame": 2,
                "thread_name": "Timer-Scheduler",
                "bytes": 40,
                "start_ns": 2500,
                "span_id": 0,
                "active_marker": "",
                "parent_chain": "",
                "flow_ids": [],
                "callstack": ["0x40c6405f", "0x40c634fb"],
            }
        )
        pm["path_c_samples"][2]["bytes"] += 40
        pm["path_c_samples"][2]["count"] += 1
        res = MOD.evaluate_calibration(pm, pb, self.config)
        self.assertFalse(res["passed"])
        self.assertTrue(any(v["id"] == "GC_UNKNOWN" for v in res["violations"]))

    # === 必須負例 5: 背景規則へ吸収されそうな対象割当 (Profiler/Finalizer/GI配下でも対象コード・マーカーなら対象として拒否) ===
    def test_target_alloc_not_absorbed_by_background_rules(self) -> None:
        for ev in (
            {
                "frame": 2,
                "thread_name": "Main Thread",
                "bytes": 64,
                "start_ns": 2600,
                "span_id": 0,
                "active_marker": "",
                "parent_chain": "Main Thread > Profiler.CollectMethodsMetadata",
                "flow_ids": [],
                "callstack": ["UnityKits.Pathfinding.dll!UnityKits.Pathfinding.Crowd::CrowdNavigationWorld.Step()"],
            },
            {
                "frame": 2,
                "thread_name": "Finalizer",
                "bytes": 64,
                "start_ns": 2600,
                "span_id": 0,
                "active_marker": "",
                "parent_chain": " > GC.Finalizer",
                "flow_ids": [],
                "callstack": ["UnityKits.Pathfinding.dll!UnityKits.Pathfinding.Crowd::CrowdTransformSyncUtility.Sync()"],
            },
            {
                "frame": 2,
                "thread_name": "Main Thread",
                "bytes": 64,
                "start_ns": 2600,
                "span_id": 0,
                "active_marker": "",
                "parent_chain": "Main Thread > GI.Tick > Crowd.GroundStep",
                "flow_ids": [],
                "callstack": ["UnityEditor.CoreModule.dll!UnityEditor::Lightmapping.ShouldBakeInteractively()"],
            },
        ):
            attr, _ = MOD.classify_pathb_event(ev)
            self.assertIn(attr, ("target_main", "target_job"), f"Target alloc wrongly classified as {attr}: {ev}")

        pm, pb = _make_valid_calibration()
        pb["events"].append(
            {
                "frame": 2,
                "thread_name": "Main Thread",
                "bytes": 64,
                "start_ns": 2600,
                "span_id": 0,
                "active_marker": "",
                "parent_chain": "Main Thread > Profiler.CollectMethodsMetadata",
                "flow_ids": [],
                "callstack": ["UnityKits.Pathfinding.dll!UnityKits.Pathfinding.Crowd::CrowdNavigationWorld.Step()"],
            }
        )
        pm["path_c_samples"][2]["bytes"] += 64
        pm["path_c_samples"][2]["count"] += 1
        res = MOD.evaluate_calibration(pm, pb, self.config)
        self.assertFalse(res["passed"])
        self.assertTrue(any(v["id"] == "GC_TARGET" for v in res["violations"]))

    # === 必須負例 6: Native のキー不一致 (entries のみで events 欠落) を拒否 ===
    def test_native_key_mismatch_rejected(self) -> None:
        bad_ledger = {
            "hz": 10_000_000,
            "entries": [
                {"order": 1, "tick": 100, "event": "alloc", "owner": "Shared", "physical_id": 1, "bytes": 1024},
                {"order": 2, "tick": 200, "event": "free", "owner": "Shared", "physical_id": 1, "bytes": 1024},
            ],
            "snapshots": [
                {"order": 2, "tick": 201, "total_bytes": 0, "active_block_count": 0, "active_alias_count": 0, "active_physical_ids": []},
            ],
        }
        res = MOD.evaluate_native_ledger(bad_ledger, require_snapshots=True)
        self.assertFalse(res["passed"])
        self.assertTrue(any(v["id"] == "EVIDENCE" for v in res["violations"]))

    # === 必須負例 7: Native の alias_id 欠落・重複を拒否 ===
    def test_native_missing_and_duplicate_alias_id_rejected(self) -> None:
        missing_alias = _make_native_ledger(
            [
                {"order": 1, "tick": 500, "event": "alloc", "owner": "Shared", "physical_id": 1, "bytes": 1024},
                {"order": 2, "tick": 510, "event": "alias_add", "owner": "ChildAlias", "physical_id": 1, "bytes": 0},
                {"order": 3, "tick": 520, "event": "alias_remove", "owner": "ChildAlias", "physical_id": 1, "bytes": 0},
                {"order": 4, "tick": 530, "event": "free", "owner": "Shared", "physical_id": 1, "bytes": 1024},
            ],
            [
                {"order": 4, "tick": 531, "total_bytes": 0, "active_block_count": 0, "active_alias_count": 0, "active_physical_ids": []},
            ],
        )
        res_m = MOD.evaluate_native_ledger(missing_alias, require_snapshots=True, require_alias_events=True)
        self.assertFalse(res_m["passed"])
        self.assertTrue(any(v["id"] == "EVIDENCE" for v in res_m["violations"]))

        dup_alias = _make_native_ledger(
            [
                {"order": 1, "tick": 500, "event": "alloc", "owner": "Shared", "physical_id": 1, "bytes": 1024},
                {"order": 2, "tick": 510, "event": "alias_add", "owner": "ChildAlias", "physical_id": 1, "alias_id": 1, "bytes": 0},
                {"order": 3, "tick": 515, "event": "alias_add", "owner": "ChildAlias", "physical_id": 1, "alias_id": 1, "bytes": 0},
                {"order": 4, "tick": 520, "event": "alias_remove", "owner": "ChildAlias", "physical_id": 1, "alias_id": 1, "bytes": 0},
                {"order": 5, "tick": 530, "event": "free", "owner": "Shared", "physical_id": 1, "bytes": 1024},
            ],
            [
                {"order": 5, "tick": 531, "total_bytes": 0, "active_block_count": 0, "active_alias_count": 0, "active_physical_ids": []},
            ],
        )
        res_d = MOD.evaluate_native_ledger(dup_alias, require_snapshots=True, require_alias_events=True)
        self.assertFalse(res_d["passed"])
        self.assertTrue(any(v["id"] == "EVIDENCE" for v in res_d["violations"]))

    # === 必須負例 8: Native の snapshot 欠落を拒否 ===
    def test_native_snapshot_missing_rejected(self) -> None:
        no_snap = _make_native_ledger(
            [
                {"order": 1, "tick": 100, "event": "alloc", "owner": "Shared", "physical_id": 1, "bytes": 1024},
                {"order": 2, "tick": 200, "event": "free", "owner": "Shared", "physical_id": 1, "bytes": 1024},
            ],
            [],
        )
        res = MOD.evaluate_native_ledger(no_snap, require_snapshots=True)
        self.assertFalse(res["passed"])
        self.assertTrue(any(v["id"] == "EVIDENCE" for v in res["violations"]))

    # === 必須負例 9: Native の同時実体ピーク超過 (実時刻重なり 80 MiB) を拒否 ===
    def test_native_simultaneous_peak_exceeded_rejected(self) -> None:
        overlap_ledger = _make_native_ledger(
            [
                {"order": 1, "tick": 700, "event": "alloc", "owner": "Ground", "physical_id": 1, "bytes": 40 * 1024 * 1024},
                {"order": 2, "tick": 710, "event": "alloc", "owner": "Surface", "physical_id": 2, "bytes": 40 * 1024 * 1024},
                {"order": 3, "tick": 720, "event": "free", "owner": "Ground", "physical_id": 1, "bytes": 40 * 1024 * 1024},
                {"order": 4, "tick": 730, "event": "free", "owner": "Surface", "physical_id": 2, "bytes": 40 * 1024 * 1024},
            ],
            [
                {"order": 2, "tick": 711, "total_bytes": 80 * 1024 * 1024, "active_block_count": 2, "active_alias_count": 0, "active_physical_ids": [1, 2]},
                {"order": 4, "tick": 731, "total_bytes": 0, "active_block_count": 0, "active_alias_count": 0, "active_physical_ids": []},
            ],
        )
        res = MOD.evaluate_native_ledger(overlap_ledger, limit_bytes=64 * 1024 * 1024, require_snapshots=True)
        self.assertFalse(res["passed"])
        self.assertEqual(res["total_peak_bytes"], 80 * 1024 * 1024)
        self.assertEqual(res["tick_peak_bytes"], 80 * 1024 * 1024)
        self.assertTrue(any(v["id"] == "NATIVE_PEAK" for v in res["violations"]))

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

    def test_narrow_editor_tick_progress_and_engine_mono_jit_rules(self) -> None:
        # Positive 1: Application.TickProgress (Unity Editor Progress subsystem)
        cat, _ = MOD.classify_pathb_event(
            {
                "parent_chain": "Main Thread > Application.Tick > Application.TickProgress > UnityEditor.CoreModule.dll!UnityEditor::Progress.OnOperationsStateChanged() [Invoke]",
                "thread_name": "Main Thread",
                "callstack": ["UnityEditor.CoreModule.dll!UnityEditor::Progress.OnOperationsStateChanged()", "0x411cef10"],
            }
        )
        self.assertEqual(cat, "background_proven")

        # Positive 2: Burst progress callback via EditorApplication.Internal_InvokeTickEvents
        cat, _ = MOD.classify_pathb_event(
            {
                "parent_chain": "Main Thread > Application.Tick > Application.TickGlobalCallbacks > UnityEditor.CoreModule.dll!UnityEditor::EditorApplication.Internal_InvokeTickEvents() [Invoke]",
                "thread_name": "Main Thread",
                "callstack": [
                    "UnityEditor.BurstModule.dll!::<>c__DisplayClass28_0.<OnProgress>b__0()",
                    "UnityEditor.CoreModule.dll!::<>c__DisplayClass129_0.<CallDelayed>b__0()",
                    "UnityEditor.CoreModule.dll!UnityEditor::EditorApplication.Internal_InvokeTickEvents()",
                ],
            }
        )
        self.assertEqual(cat, "background_proven")

        # Negative 2: Non-Unity user callback via EditorApplication.Internal_InvokeTickEvents stays unknown
        cat, _ = MOD.classify_pathb_event(
            {
                "parent_chain": "Main Thread > Application.Tick > Application.TickGlobalCallbacks > UnityEditor.CoreModule.dll!UnityEditor::EditorApplication.Internal_InvokeTickEvents() [Invoke]",
                "thread_name": "Main Thread",
                "callstack": [
                    "CustomGame.dll!Custom::HookedTick()",
                    "UnityEditor.CoreModule.dll!UnityEditor::EditorApplication.Internal_InvokeTickEvents()",
                ],
            }
        )
        self.assertEqual(cat, "unknown")

        # Positive 3: UnityEngine Physics method Mono.JIT
        cat, _ = MOD.classify_pathb_event(
            {
                "parent_chain": "Main Thread > Application.Tick > FixedUpdate.PhysicsFixedUpdate > UnityEngine.PhysicsModule.dll!UnityEngine::Physics.OnSceneContact() [Invoke] > Mono.JIT",
                "thread_name": "Main Thread",
                "callstack": ["0x55cf4e9aa4d9", "0x55cf4e983213"],
            }
        )
        self.assertEqual(cat, "background_proven")

        # Negative 3: Non-Unity method Mono.JIT stays unknown
        cat, _ = MOD.classify_pathb_event(
            {
                "parent_chain": "Main Thread > Application.Tick > CustomGame.dll!Custom::Tick() [Invoke] > Mono.JIT",
                "thread_name": "Main Thread",
                "callstack": ["0x55cf4e9aa4d9"],
            }
        )
        self.assertEqual(cat, "unknown")

    # === 段2再是正: 独立判定器 3欠陥の再発防止ユニットテスト ===
    def test_calibration_default_requires_crowd_triple_overlap(self) -> None:
        pm, pb = _make_valid_calibration()
        pb["job_samples"] = [
            {"name": "BurstGroundCrowdAvoidanceJob (Burst)", "frame": 10, "thread_name": "Worker 0", "thread_id": 101, "start_ns": 1000, "end_ns": 2000},
            {"name": "BurstSurfaceOrcaAvoidanceJob (Burst)", "frame": 10, "thread_name": "Worker 1", "thread_id": 102, "start_ns": 2000, "end_ns": 3000},
            {"name": "BurstAirCrowdAvoidanceJob (Burst)", "frame": 10, "thread_name": "Worker 2", "thread_id": 103, "start_ns": 3000, "end_ns": 4000},
        ]
        # デフォルト引数で PARALLEL_MISSING を強制
        res = MOD.evaluate_calibration(pm, pb, self.config)
        self.assertFalse(res["passed"])
        self.assertTrue(any(v["id"] == "PARALLEL_MISSING" for v in res["violations"]))

        # evaluate_ticket 経路でも同様に PARALLEL_MISSING で落ちること
        with tempfile.TemporaryDirectory() as tmp:
            td = Path(tmp)
            raw_prof = td / "cal.raw"
            raw_prof.write_bytes(b"dummy-raw-profile")
            raw_sha = MOD.sha256_file(raw_prof)
            pm["raw_profile_sha256"] = raw_sha
            pb["raw_profile_sha256"] = raw_sha
            (td / "pm.json").write_text(json.dumps(pm), encoding="utf-8")
            (td / "pb.json").write_text(json.dumps(pb), encoding="utf-8")
            xml_path = td / "results.xml"
            xml_path.write_text('<test-run total="1" passed="1" failed="0" skipped="0" inconclusive="0"></test-run>', encoding="utf-8")
            ticket = {
                "run_id": "test-cal-default",
                "candidate_sha": DUMMY_SHA,
                "config_sha256": MOD.sha256_file(CONFIG_PATH),
                "comparison_set": "stage2-unit",
                "scheduled_count": 1,
                "trial": 1,
                "seed": 41,
                "environment": _make_env(),
                "cases": [
                    {
                        "case_id": "M_CAL_SMALL_WORLD",
                        "role": "calibration",
                        "raw_path": "pm.json",
                        "pathb_extracted_path": "pb.json",
                        "raw_profile_path": "cal.raw",
                        "unity_xml_path": "results.xml",
                    }
                ],
            }
            ticket_path = td / "ticket.json"
            ticket_path.write_text(json.dumps(ticket), encoding="utf-8")
            report = MOD.evaluate_ticket(ticket_path, CONFIG_PATH)
            self.assertFalse(report["cases"][0]["passed"])
            self.assertTrue(any(v["id"] == "PARALLEL_MISSING" for v in report["cases"][0]["violations"]))

    def test_b_span_coverage_uncovered_pre_gap_rejected_and_pre_union_counted(self) -> None:
        # 1. shared_end -> ground_begin 間に 0.10ms の未説明ギャップがあれば SPAN_COVERAGE で落ちる
        b_gap = _make_valid_b()
        for fr in b_gap["frames"]:
            base = fr["step_id"] * 10_000_000
            for k in (
                "destruction_begin_tick",
                "destruction_end_tick",
                "ground_pre_begin_tick",
                "ground_pre_end_tick",
                "surface_pre_begin_tick",
                "surface_pre_end_tick",
                "air_pre_begin_tick",
                "air_pre_end_tick",
            ):
                del fr[k]
            fr["ground_begin_tick"] = base + 200_000
        res_gap = MOD.evaluate_benchmark_case(b_gap, self.config)
        self.assertFalse(res_gap["passed"])
        self.assertTrue(any(v["id"] == "SPAN_COVERAGE" for v in res_gap["violations"]))

        # 2. surface_pre_step (0.50ms) + surface_main (0.50ms) 非重複の和集合が 1.00ms > 0.95ms として検出される
        b_pre = _make_valid_b()
        for fr in b_pre["frames"]:
            base = fr["step_id"] * 10_000_000
            fr["surface_pre_begin_tick"] = base + 120_000
            fr["surface_pre_end_tick"] = base + 620_000
            fr["surface_begin_tick"] = base + 650_000
            fr["surface_end_tick"] = base + 1_150_000
            fr["outer_end_tick"] = base + 1_500_000
        res_pre = MOD.evaluate_benchmark_case(b_pre, self.config)
        self.assertFalse(res_pre["passed"])
        self.assertEqual(res_pre["recomputed_ms"]["surface"]["p95_ms"], "1.0000")
        self.assertTrue(any("surface" in v["detail"].lower() for v in res_pre["violations"]))

    def test_b_pathb_pathc_interior_mismatch_rejected_and_boundary_recorded(self) -> None:
        b_raw = _make_valid_b()
        b_raw["raw_profile_sha256"] = DUMMY_RAW_SHA
        b_raw["path_c_frames"] = [{"frame": i, "bytes": 0, "count": 0} for i in range(424)]
        # 境界フレーム0にだけ Path-C 側の背景差分がある場合は boundary_bc_diffs に記録され通る
        b_raw["path_c_frames"][0] = {"frame": 0, "bytes": 527, "count": 11}
        pb_ok = {
            "raw_profile_sha256": DUMMY_RAW_SHA,
            "first_frame": 0,
            "last_frame": 423,
            "frame_count": 424,
            "markers": [],
            "job_samples": b_raw["job_samples"],
            "events": [],
        }
        res_ok = MOD.evaluate_benchmark_case(b_raw, self.config, pb_raw=pb_ok)
        self.assertTrue(res_ok["passed"], f"Expected boundary-only B/C diff to pass, got {res_ok['violations']}")
        self.assertEqual(len(res_ok["gc"]["boundary_bc_diffs"]), 1)
        self.assertEqual(res_ok["gc"]["boundary_bc_diffs"][0]["frame"], 0)

        # 内側フレーム 50 に Path-B / Path-C 不一致があれば GC_INCOMPLETE で落ちる
        b_bad = copy.deepcopy(b_raw)
        b_bad["path_c_frames"][50] = {"frame": 50, "bytes": 128, "count": 1}
        res_bad = MOD.evaluate_benchmark_case(b_bad, self.config, pb_raw=pb_ok)
        self.assertFalse(res_bad["passed"])
        self.assertTrue(any(v["id"] == "GC_INCOMPLETE" for v in res_bad["violations"]))

    def test_ticket_case_id_mismatch_raw_sha_and_benchmark_exit_code(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            td = Path(tmp)
            xml_path = td / "results.xml"
            xml_path.write_text('<test-run total="1" passed="1" failed="0" skipped="0" inconclusive="0"></test-run>', encoding="utf-8")
            raw_prof = td / "b.raw"
            raw_prof.write_bytes(b"actual-raw-bytes")
            b_raw = _make_valid_b()
            b_raw["case_id"] = "WRONG_CASE_ID"
            b_raw["raw_profile_sha256"] = DUMMY_RAW_SHA  # deliberately wrong SHA
            b_pb = {
                "raw_profile_sha256": DUMMY_RAW_SHA,
                "first_frame": 0,
                "last_frame": 421,
                "frame_count": 422,
                "markers": [],
                "job_samples": b_raw["job_samples"],
                "events": [],
            }
            (td / "b_raw.json").write_text(json.dumps(b_raw), encoding="utf-8")
            (td / "b_pb.json").write_text(json.dumps(b_pb), encoding="utf-8")
            ticket = {
                "run_id": "test-ticket-strict",
                "candidate_sha": DUMMY_SHA,
                "config_sha256": MOD.sha256_file(CONFIG_PATH),
                "comparison_set": "stage2-unit",
                "scheduled_count": 1,
                "trial": 1,
                "seed": 41,
                "environment": _make_env(),
                "cases": [
                    {
                        "case_id": "B_T1_STD_1000_G4_OFF_AUTO",
                        "role": "benchmark",
                        "raw_path": "b_raw.json",
                        "pathb_extracted_path": "b_pb.json",
                        "raw_profile_path": "b.raw",
                        "unity_xml_path": "results.xml",
                    }
                ],
            }
            ticket_path = td / "ticket.json"
            ticket_path.write_text(json.dumps(ticket), encoding="utf-8")
            report = MOD.evaluate_ticket(ticket_path, CONFIG_PATH)
            details = [v["detail"] for v in report["ticket_violations"]]
            self.assertTrue(any("case_id" in d for d in details), f"Expected case_id violation, got {details}")
            self.assertTrue(any("sha256" in d.lower() for d in details), f"Expected sha256 violation, got {details}")

            # main() は benchmark ケースの失敗で必ず exit code 1 を返す
            out_path = td / "report.json"
            exit_code = MOD.main(["--config", str(CONFIG_PATH), "--ticket", str(ticket_path), "--out", str(out_path)])
            self.assertEqual(exit_code, 1)

    def test_b_outer_full_coverage_and_sync_breakdown_and_destruction(self) -> None:
        # 1. 完全被覆の正常入力では outer_uncovered=0.0000、destruction と sync_breakdown が独立再計算される
        b_ok = _make_valid_b()
        res_ok = MOD.evaluate_benchmark_case(b_ok, self.config)
        self.assertTrue(res_ok["passed"], f"Expected fully covered B to pass, got {res_ok['violations']}")
        self.assertEqual(res_ok["recomputed_ms"]["outer_uncovered"]["p50_ms"], "0.0000")
        self.assertEqual(res_ok["recomputed_ms"]["destruction"]["p50_ms"], "0.0200")
        bd = res_ok["recomputed_ms"]["sync_breakdown"]
        self.assertEqual(bd["join_post"]["p50_ms"], "0.0200")
        self.assertEqual(bd["memory_update"]["p50_ms"], "0.0200")
        self.assertEqual(bd["sink_record"]["p50_ms"], "0.0200")
        self.assertEqual(bd["transform_sync"]["p50_ms"], "0.0800")
        self.assertEqual(bd["binding_record"]["p50_ms"], "0.0600")

        # 2. sync 終了後に結合記録相当 0.13 ms が未被覆のまま残ると SPAN_COVERAGE で不合格
        b_tail_gap = copy.deepcopy(b_ok)
        for fr in b_tail_gap["frames"]:
            fr["sync_window_end_tick"] = fr["transform_sync_end_tick"]  # 0.06 ms 未被覆
            fr["outer_end_tick"] = fr["transform_sync_end_tick"] + 130_000  # 0.13 ms 未被覆
            fr["sync_binding_record_begin_tick"] = fr["transform_sync_end_tick"]
            fr["sync_binding_record_end_tick"] = fr["transform_sync_end_tick"]
        res_gap = MOD.evaluate_benchmark_case(b_tail_gap, self.config)
        self.assertFalse(res_gap["passed"])
        self.assertTrue(any(v["id"] == "SPAN_COVERAGE" for v in res_gap["violations"]))
        self.assertEqual(res_gap["recomputed_ms"]["outer_uncovered"]["p50_ms"], "0.1300")

        # 3. destruction・sync内訳4列を全削除し穴だけ閉じた入力は必須区間欠測 (SPAN_COVERAGE) で不合格
        b_missing_required = copy.deepcopy(b_ok)
        for fr in b_missing_required["frames"]:
            fr["shared_end_tick"] = fr["destruction_end_tick"]
            for k in (
                "destruction_begin_tick",
                "destruction_end_tick",
                "sync_join_post_begin_tick",
                "sync_join_post_end_tick",
                "sync_memory_begin_tick",
                "sync_memory_end_tick",
                "sync_sink_record_begin_tick",
                "sync_sink_record_end_tick",
                "sync_binding_record_begin_tick",
                "sync_binding_record_end_tick",
            ):
                del fr[k]
        res_miss = MOD.evaluate_benchmark_case(b_missing_required, self.config)
        self.assertFalse(res_miss["passed"])
        self.assertTrue(any(v["id"] == "SPAN_COVERAGE" for v in res_miss["violations"]))

        # 4. 定常14/300フレーム (p95未満) や冷間1フレーム・tail1フレームへの 5ms 未被覆でも全フレーム検査で SPAN_COVERAGE 検出
        for label, target_steps in (
            ("steady_14_of_300", set(range(61, 75))),
            ("cold_single_frame", {5}),
            ("tail_single_frame", {400}),
        ):
            b_spike = copy.deepcopy(b_ok)
            for fr in b_spike["frames"]:
                if fr["step_id"] in target_steps:
                    fr["outer_end_tick"] = fr["outer_end_tick"] + 5_000_000  # 5.0 ms 未被覆
            res_sp = MOD.evaluate_benchmark_case(b_spike, self.config)
            self.assertFalse(res_sp["passed"], f"{label} should fail")
            self.assertTrue(
                any(v["id"] == "SPAN_COVERAGE" for v in res_sp["violations"]),
                f"{label}: expected SPAN_COVERAGE, got {res_sp['violations']}",
            )

        # 5. join_post を sync 窓外に置いた入力は包含違反 (SPAN_COVERAGE) で不合格
        b_outside = copy.deepcopy(b_ok)
        b_outside["frames"][100]["sync_join_post_begin_tick"] = b_outside["frames"][100]["sync_window_begin_tick"] - 20_000
        b_outside["frames"][100]["sync_join_post_end_tick"] = b_outside["frames"][100]["sync_window_begin_tick"]
        res_out = MOD.evaluate_benchmark_case(b_outside, self.config)
        self.assertFalse(res_out["passed"])
        self.assertTrue(
            any(v["id"] == "SPAN_COVERAGE" and "outside sync_window" in v["detail"] for v in res_out["violations"]),
            f"Expected outside sync_window SPAN_COVERAGE, got {res_out['violations']}",
        )

        # 6. sync窓内側に未分類ギャップ (窓 - 内訳合計 > 0.15ms) があると sync_unclassified に明示され SPAN_COVERAGE で不合格
        b_unclass = copy.deepcopy(b_ok)
        fr_u = b_unclass["frames"][100]
        fr_u["sync_window_end_tick"] = fr_u["sync_window_end_tick"] + 200_000
        fr_u["outer_end_tick"] = fr_u["sync_window_end_tick"]
        res_u = MOD.evaluate_benchmark_case(b_unclass, self.config)
        self.assertFalse(res_u["passed"])
        self.assertEqual(res_u["recomputed_ms"]["sync_unclassified"]["steady_max_ms"], "0.2000")
        self.assertTrue(
            any(v["id"] == "SPAN_COVERAGE" and "Unclassified gap inside sync window" in v["detail"] for v in res_u["violations"]),
            f"Expected sync unclassified SPAN_COVERAGE, got {res_u['violations']}",
        )

        # 7. surface_post 欠測も必須区間欠測 (SPAN_COVERAGE) で不合格
        b_no_sp = copy.deepcopy(b_ok)
        del b_no_sp["frames"][0]["surface_post_begin_tick"]
        del b_no_sp["frames"][0]["surface_post_end_tick"]
        res_no_sp = MOD.evaluate_benchmark_case(b_no_sp, self.config)
        self.assertFalse(res_no_sp["passed"])
        self.assertTrue(any(v["id"] == "SPAN_COVERAGE" for v in res_no_sp["violations"]))

        # 8. sync_control 評価の正常通過と枠ごと合算・identity整合
        sc_raw = {
            "case_id": "SYNC_WRITEBACK_CONTROL_1000",
            "identity": _make_identity("SYNC_WRITEBACK_CONTROL_1000"),
            "environment": _make_env(),
            "hz": 10_000_000,
            "total_steps": 421,
            "steady_start_step": 61,
            "steady_end_step": 360,
            "modes": {
                m: {
                    "join_post_ticks": [200] * 421,
                    "memory_ticks": [30] * 421,
                    "sink_record_ticks": [400] * 421,
                    "writeback_ticks": [2000 if "world" in m else 900] * 421,
                    "binding_record_ticks": [1300] * 421,
                    "sync_window_ticks": [3950 if "world" in m else 2850] * 421,
                }
                for m in ("current_16root_world", "current_16root_local", "merged_16root_local_single_job")
            },
        }
        res_sc = MOD.evaluate_sync_control(sc_raw)
        self.assertTrue(res_sc["passed"], f"Expected sync_control pass, got {res_sc['violations']}")
        self.assertEqual(res_sc["modes"]["current_16root_world"]["sync_runtime"]["p95_ms"], "0.2230")
        self.assertEqual(res_sc["modes"]["current_16root_world"]["sync_unclassified"]["p50_ms"], "0.0020")

    def test_ticket_per_case_trial_and_sync_control_role(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            td = Path(tmp)
            xml_path = td / "results.xml"
            xml_path.write_text(
                '<test-run total="1" passed="1" failed="0" skipped="0" inconclusive="0"></test-run>',
                encoding="utf-8",
            )
            cfg_sha = MOD.sha256_file(CONFIG_PATH)
            sc_raw = {
                "case_id": "SYNC_WRITEBACK_CONTROL_1000",
                "identity": {
                    "run_id": "test-ticket-sync",
                    "boot_id": "boot-1",
                    "candidate_sha": DUMMY_SHA,
                    "config_sha256": cfg_sha,
                    "comparison_set": "stage2-closeout",
                    "scheduled_count": 1,
                    "case_id": "SYNC_WRITEBACK_CONTROL_1000",
                    "trial": 2,
                    "seed": 41,
                    "actual_input_id": "input-sync-1",
                },
                "environment": _make_env(),
                "hz": 10_000_000,
                "total_steps": 421,
                "steady_start_step": 61,
                "steady_end_step": 360,
                "modes": {
                    m: {
                        "join_post_ticks": [200] * 421,
                        "memory_ticks": [30] * 421,
                        "sink_record_ticks": [400] * 421,
                        "writeback_ticks": [2000 if "world" in m else 900] * 421,
                        "binding_record_ticks": [1300] * 421,
                        "sync_window_ticks": [3950 if "world" in m else 2850] * 421,
                    }
                    for m in ("current_16root_world", "current_16root_local", "merged_16root_local_single_job")
                },
            }
            (td / "sync.json").write_text(json.dumps(sc_raw), encoding="utf-8")
            ticket = {
                "run_id": "test-ticket-sync",
                "candidate_sha": DUMMY_SHA,
                "config_sha256": cfg_sha,
                "comparison_set": "stage2-closeout",
                "scheduled_count": 1,
                "trial": 1,
                "seed": 41,
                "environment": _make_env(),
                "cases": [
                    {
                        "case_id": "SYNC_WRITEBACK_CONTROL_1000",
                        "role": "sync_control",
                        "trial": 2,
                        "raw_path": "sync.json",
                        "unity_xml_path": "results.xml",
                    }
                ],
            }
            t_path = td / "ticket.json"
            t_path.write_text(json.dumps(ticket), encoding="utf-8")
            rep_ok = MOD.evaluate_ticket(t_path, CONFIG_PATH)
            self.assertEqual(rep_ok["ticket_violations"], [])
            self.assertTrue(rep_ok["cases"][0]["passed"], f"Expected sync_control ticket pass, got {rep_ok}")

            # 試行番号が ticket entry と不一致なら拒否
            ticket["cases"][0]["trial"] = 1
            t_path.write_text(json.dumps(ticket), encoding="utf-8")
            rep_bad = MOD.evaluate_ticket(t_path, CONFIG_PATH)
            self.assertFalse(rep_bad["cases"][0]["passed"])
            self.assertTrue(any("trial" in v["detail"] for v in rep_bad["cases"][0]["violations"]))

    def test_destruction_and_surface_post_outside_outer_rejected(self) -> None:
        b_ok = _make_valid_b()
        # destruction が outer 開始前に飛び出している場合、他スパンが outer を覆っていても SPAN_COVERAGE で拒否
        b_dest_out = copy.deepcopy(b_ok)
        b_dest_out["frames"][100]["destruction_begin_tick"] = b_dest_out["frames"][100]["outer_begin_tick"] - 10_000
        res_dest = MOD.evaluate_benchmark_case(b_dest_out, self.config)
        self.assertFalse(res_dest["passed"])
        self.assertTrue(
            any(v["id"] == "SPAN_COVERAGE" and "destruction" in v["detail"] and "outside outer" in v["detail"] for v in res_dest["violations"]),
            f"Expected destruction outside outer SPAN_COVERAGE, got {res_dest['violations']}",
        )

        # surface_post が outer 終了後に飛び出している場合も SPAN_COVERAGE で拒否
        b_sp_out = copy.deepcopy(b_ok)
        b_sp_out["frames"][100]["surface_post_end_tick"] = b_sp_out["frames"][100]["outer_end_tick"] + 10_000
        res_sp = MOD.evaluate_benchmark_case(b_sp_out, self.config)
        self.assertFalse(res_sp["passed"])
        self.assertTrue(
            any(v["id"] == "SPAN_COVERAGE" and "surface_post" in v["detail"] and "outside outer" in v["detail"] for v in res_sp["violations"]),
            f"Expected surface_post outside outer SPAN_COVERAGE, got {res_sp['violations']}",
        )

    def test_sync_control_ticket_case_id_mismatch_and_unclassified_limit(self) -> None:
        with tempfile.TemporaryDirectory() as tmp:
            td = Path(tmp)
            xml_path = td / "results.xml"
            xml_path.write_text(
                '<test-run total="1" passed="1" failed="0" skipped="0" inconclusive="0"></test-run>',
                encoding="utf-8",
            )
            cfg_sha = MOD.sha256_file(CONFIG_PATH)
            sc_raw = {
                "case_id": "WRONG_SYNC_CASE",
                "identity": {
                    "run_id": "test-ticket-sync-mismatch",
                    "boot_id": "boot-1",
                    "candidate_sha": DUMMY_SHA,
                    "config_sha256": cfg_sha,
                    "comparison_set": "stage2-closeout",
                    "scheduled_count": 1,
                    "case_id": "WRONG_SYNC_CASE",
                    "trial": 2,
                    "seed": 41,
                    "actual_input_id": "input-sync-1",
                },
                "environment": _make_env(),
                "hz": 10_000_000,
                "total_steps": 421,
                "steady_start_step": 61,
                "steady_end_step": 360,
                "modes": {
                    m: {
                        "join_post_ticks": [200] * 421,
                        "memory_ticks": [30] * 421,
                        "sink_record_ticks": [400] * 421,
                        "writeback_ticks": [2000 if "world" in m else 900] * 421,
                        "binding_record_ticks": [1300] * 421,
                        "sync_window_ticks": [3950 if "world" in m else 2850] * 421,
                    }
                    for m in ("current_16root_world", "current_16root_local", "merged_16root_local_single_job")
                },
            }
            (td / "sync.json").write_text(json.dumps(sc_raw), encoding="utf-8")
            ticket = {
                "run_id": "test-ticket-sync-mismatch",
                "candidate_sha": DUMMY_SHA,
                "config_sha256": cfg_sha,
                "comparison_set": "stage2-closeout",
                "scheduled_count": 1,
                "trial": 1,
                "seed": 41,
                "environment": _make_env(),
                "cases": [
                    {
                        "case_id": "SYNC_WRITEBACK_CONTROL_1000",
                        "role": "sync_control",
                        "trial": 2,
                        "raw_path": "sync.json",
                        "unity_xml_path": "results.xml",
                    }
                ],
            }
            t_path = td / "ticket.json"
            t_path.write_text(json.dumps(ticket), encoding="utf-8")
            rep_mis = MOD.evaluate_ticket(t_path, CONFIG_PATH)
            self.assertFalse(rep_mis["cases"][0]["passed"])
            self.assertTrue(
                any("case_id" in v["detail"] for v in rep_mis["cases"][0]["violations"]),
                f"Expected case_id mismatch violation, got {rep_mis['cases'][0]['violations']}",
            )

            # sync_unclassified が既存上限 (cold_max > 0.25ms) を超える場合は SPAN_COVERAGE で拒否
            sc_uncl = copy.deepcopy(sc_raw)
            sc_uncl["case_id"] = "SYNC_WRITEBACK_CONTROL_1000"
            sc_uncl["identity"]["case_id"] = "SYNC_WRITEBACK_CONTROL_1000"
            sc_uncl["modes"]["current_16root_world"]["sync_window_ticks"][0] = 3930 + 2823  # 0.2823 ms unclassified
            res_uncl = MOD.evaluate_sync_control(sc_uncl, expected_case_id="SYNC_WRITEBACK_CONTROL_1000")
            self.assertFalse(res_uncl["passed"])
            self.assertTrue(
                any(v["id"] == "SPAN_COVERAGE" and "unclassified gap inside sync window" in v["detail"] for v in res_uncl["violations"]),
                f"Expected sync_unclassified SPAN_COVERAGE, got {res_uncl['violations']}",
            )

    def test_three_window_max_steps_and_sync_control_window_validation(self) -> None:
        # 1. B主要6指標・sync内訳の三窓max/step/窓名と、門判定不変の確認
        b_raw = _make_valid_b()

        def _set_frame_profile(
            fr: dict,
            *,
            shared_t: int,
            ground_t: int,
            surface_t: int,
            air_t: int,
            jp_t: int,
            mem_t: int,
            sr_t: int,
            ts_t: int,
            br_t: int,
            uncl_t: int,
        ) -> None:
            base = fr["step_id"] * 10_000_000
            dest_t = 20_000
            fr["outer_begin_tick"] = base
            fr["shared_begin_tick"] = base
            fr["shared_end_tick"] = base + shared_t
            fr["destruction_begin_tick"] = base + shared_t
            fr["destruction_end_tick"] = base + shared_t + dest_t
            mode_start = base + shared_t + dest_t
            fr["ground_pre_begin_tick"] = mode_start
            fr["ground_pre_end_tick"] = mode_start + 20_000
            fr["ground_begin_tick"] = mode_start
            fr["ground_end_tick"] = mode_start + ground_t
            fr["surface_pre_begin_tick"] = mode_start
            fr["surface_pre_end_tick"] = mode_start + 20_000
            fr["surface_begin_tick"] = mode_start
            fr["surface_end_tick"] = mode_start + surface_t
            fr["surface_post_begin_tick"] = mode_start + surface_t - 20_000
            fr["surface_post_end_tick"] = mode_start + surface_t
            fr["air_pre_begin_tick"] = mode_start
            fr["air_pre_end_tick"] = mode_start + 20_000
            fr["air_begin_tick"] = mode_start
            fr["air_end_tick"] = mode_start + air_t
            sync_start = mode_start + max(ground_t, surface_t, air_t)
            t = sync_start
            fr["sync_window_begin_tick"] = sync_start
            fr["internal_sync_begin_tick"] = t
            fr["sync_join_post_begin_tick"] = t
            t += jp_t
            fr["sync_join_post_end_tick"] = t
            fr["sync_memory_begin_tick"] = t
            t += mem_t
            fr["sync_memory_end_tick"] = t
            fr["internal_sync_end_tick"] = t
            fr["sync_sink_record_begin_tick"] = t
            t += sr_t
            fr["sync_sink_record_end_tick"] = t
            fr["transform_sync_begin_tick"] = t
            t += ts_t
            fr["transform_sync_end_tick"] = t
            fr["sync_binding_record_begin_tick"] = t
            t += br_t
            fr["sync_binding_record_end_tick"] = t
            sync_end = t + uncl_t
            fr["sync_window_end_tick"] = sync_end
            fr["outer_end_tick"] = sync_end

        # 冷間(step 12)・定常(step 180)・tail(step 405)へそれぞれ既知spikeを配置 (全門通過範囲内)
        _set_frame_profile(
            b_raw["frames"][11],
            shared_t=250_000,
            ground_t=1_800_000,
            surface_t=1_100_000,
            air_t=700_000,
            jp_t=40_000,
            mem_t=30_000,
            sr_t=35_000,
            ts_t=110_000,
            br_t=65_000,
            uncl_t=10_000,
        )
        _set_frame_profile(
            b_raw["frames"][179],
            shared_t=300_000,
            ground_t=1_500_000,
            surface_t=900_000,
            air_t=450_000,
            jp_t=30_000,
            mem_t=45_000,
            sr_t=25_000,
            ts_t=100_000,
            br_t=75_000,
            uncl_t=5_000,
        )
        _set_frame_profile(
            b_raw["frames"][404],
            shared_t=220_000,
            ground_t=1_950_000,
            surface_t=1_250_000,
            air_t=850_000,
            jp_t=35_000,
            mem_t=25_000,
            sr_t=40_000,
            ts_t=120_000,
            br_t=68_000,
            uncl_t=12_000,
        )

        res = MOD.evaluate_benchmark_case(b_raw, self.config)
        self.assertTrue(res["passed"], f"Expected known-spike B within gates to pass, got {res['violations']}")
        rm = res["recomputed_ms"]

        expected_main = {
            "outer": ("2.3600", 12, "2.1000", 180, "2.4900", 405, "2.4900", 405),
            "shared": ("0.2500", 12, "0.3000", 180, "0.2200", 405, "0.3000", 180),
            "sync": ("0.2900", 12, "0.2800", 180, "0.3000", 405, "0.3000", 405),
            "ground": ("1.8000", 12, "1.5000", 180, "1.9500", 405, "1.9500", 405),
            "surface": ("1.1000", 12, "0.9000", 180, "1.2500", 405, "1.2500", 405),
            "air": ("0.7000", 12, "0.4500", 180, "0.8500", 405, "0.8500", 405),
        }
        for key, (cm, cs, sm, ss, tm, ts, am, a_s) in expected_main.items():
            entry = rm[key]
            self.assertEqual(entry["cold_window"], "1..60 (N=60)")
            self.assertEqual(entry["steady_window"], "61..360 (N=300)")
            self.assertEqual(entry["tail_window"], "361..421 (N=61)")
            self.assertEqual(entry["max_window"], "1..421 (N=421)")
            self.assertEqual(entry["cold_max_ms"], cm, f"{key} cold_max_ms")
            self.assertEqual(entry["cold_max_step"], cs, f"{key} cold_max_step")
            self.assertEqual(entry["steady_max_ms"], sm, f"{key} steady_max_ms")
            self.assertEqual(entry["steady_max_step"], ss, f"{key} steady_max_step")
            self.assertEqual(entry["tail_max_ms"], tm, f"{key} tail_max_ms")
            self.assertEqual(entry["tail_max_step"], ts, f"{key} tail_max_step")
            self.assertEqual(entry["max_ms"], am, f"{key} max_ms")
            self.assertEqual(entry["max_step"], a_s, f"{key} max_step")

        bd = rm["sync_breakdown"]
        expected_bd = {
            "join_post": ("0.0400", 12, "0.0300", 180, "0.0350", 405, "0.0400", 12),
            "memory_update": ("0.0300", 12, "0.0450", 180, "0.0250", 405, "0.0450", 180),
            "sink_record": ("0.0350", 12, "0.0250", 180, "0.0400", 405, "0.0400", 405),
            "transform_sync": ("0.1100", 12, "0.1000", 180, "0.1200", 405, "0.1200", 405),
            "binding_record": ("0.0650", 12, "0.0750", 180, "0.0680", 405, "0.0750", 180),
            "unclassified": ("0.0100", 12, "0.0050", 180, "0.0120", 405, "0.0120", 405),
        }
        for key, (cm, cs, sm, ss, tm, ts, am, a_s) in expected_bd.items():
            entry = bd[key]
            self.assertEqual(entry["cold_window"], "1..60 (N=60)")
            self.assertEqual(entry["steady_window"], "61..360 (N=300)")
            self.assertEqual(entry["tail_window"], "361..421 (N=61)")
            self.assertEqual(entry["max_window"], "1..421 (N=421)")
            self.assertEqual(entry["cold_max_ms"], cm, f"sync_breakdown.{key} cold_max_ms")
            self.assertEqual(entry["cold_max_step"], cs, f"sync_breakdown.{key} cold_max_step")
            self.assertEqual(entry["steady_max_ms"], sm, f"sync_breakdown.{key} steady_max_ms")
            self.assertEqual(entry["steady_max_step"], ss, f"sync_breakdown.{key} steady_max_step")
            self.assertEqual(entry["tail_max_ms"], tm, f"sync_breakdown.{key} tail_max_ms")
            self.assertEqual(entry["tail_max_step"], ts, f"sync_breakdown.{key} tail_max_step")
            self.assertEqual(entry["max_ms"], am, f"sync_breakdown.{key} max_ms")
            self.assertEqual(entry["max_step"], a_s, f"sync_breakdown.{key} max_step")

        # 門判定不変の確認: 冷間のみの shared > 0.50ms 超過でも全窓 max 門により従来通り CPU_LIMIT 不合格
        b_cold_fail = copy.deepcopy(b_raw)
        _set_frame_profile(
            b_cold_fail["frames"][11],
            shared_t=550_000,
            ground_t=1_800_000,
            surface_t=1_100_000,
            air_t=700_000,
            jp_t=40_000,
            mem_t=30_000,
            sr_t=35_000,
            ts_t=110_000,
            br_t=65_000,
            uncl_t=10_000,
        )
        res_cold_fail = MOD.evaluate_benchmark_case(b_cold_fail, self.config)
        self.assertFalse(res_cold_fail["passed"])
        self.assertTrue(
            any(v["id"] == "CPU_LIMIT" and "shared max" in v["detail"] for v in res_cold_fail["violations"]),
            f"Expected shared max CPU_LIMIT, got {res_cold_fail['violations']}",
        )
        self.assertEqual(res_cold_fail["recomputed_ms"]["shared"]["cold_max_ms"], "0.5500")
        self.assertEqual(res_cold_fail["recomputed_ms"]["shared"]["cold_max_step"], 12)
        self.assertEqual(res_cold_fail["recomputed_ms"]["shared"]["steady_max_ms"], "0.3000")
        self.assertEqual(res_cold_fail["recomputed_ms"]["shared"]["max_ms"], "0.5500")
        self.assertEqual(res_cold_fail["recomputed_ms"]["shared"]["max_step"], 12)

        # tail のみの ground > 2.40ms 超過でも全窓 max 門により従来通り CPU_LIMIT 不合格
        b_tail_fail = copy.deepcopy(b_raw)
        _set_frame_profile(
            b_tail_fail["frames"][404],
            shared_t=220_000,
            ground_t=2_550_000,
            surface_t=1_250_000,
            air_t=850_000,
            jp_t=35_000,
            mem_t=25_000,
            sr_t=40_000,
            ts_t=120_000,
            br_t=68_000,
            uncl_t=12_000,
        )
        res_tail_fail = MOD.evaluate_benchmark_case(b_tail_fail, self.config)
        self.assertFalse(res_tail_fail["passed"])
        self.assertTrue(
            any(v["id"] == "CPU_LIMIT" and "ground max" in v["detail"] for v in res_tail_fail["violations"]),
            f"Expected ground max CPU_LIMIT, got {res_tail_fail['violations']}",
        )
        self.assertEqual(res_tail_fail["recomputed_ms"]["ground"]["tail_max_ms"], "2.5500")
        self.assertEqual(res_tail_fail["recomputed_ms"]["ground"]["tail_max_step"], 405)
        self.assertEqual(res_tail_fail["recomputed_ms"]["ground"]["steady_max_ms"], "1.5000")
        self.assertEqual(res_tail_fail["recomputed_ms"]["ground"]["max_ms"], "2.5500")
        self.assertEqual(res_tail_fail["recomputed_ms"]["ground"]["max_step"], 405)

        # 2. sync対照の三窓max/step/窓名と、自己申告窓 (total_steps / steady_start_step / steady_end_step) の設定照合
        sc_raw = {
            "case_id": "SYNC_WRITEBACK_CONTROL_1000",
            "identity": _make_identity("SYNC_WRITEBACK_CONTROL_1000"),
            "environment": _make_env(),
            "hz": 10_000_000,
            "total_steps": 421,
            "steady_start_step": 61,
            "steady_end_step": 360,
            "modes": {
                m: {
                    "join_post_ticks": [200] * 421,
                    "memory_ticks": [30] * 421,
                    "sink_record_ticks": [400] * 421,
                    "writeback_ticks": [2000 if "world" in m else 900] * 421,
                    "binding_record_ticks": [1300] * 421,
                    "sync_window_ticks": [3950 if "world" in m else 2850] * 421,
                }
                for m in ("current_16root_world", "current_16root_local", "merged_16root_local_single_job")
            },
        }
        w_mode = sc_raw["modes"]["current_16root_world"]
        # cold step 7 (index 6), steady step 200 (index 199), tail step 410 (index 409)
        w_mode["writeback_ticks"][6] = 3500
        w_mode["sync_window_ticks"][6] = 200 + 30 + 400 + 3500 + 1300 + 40
        w_mode["writeback_ticks"][199] = 4200
        w_mode["sync_window_ticks"][199] = 200 + 30 + 400 + 4200 + 1300 + 50
        w_mode["writeback_ticks"][409] = 3800
        w_mode["sync_window_ticks"][409] = 200 + 30 + 400 + 3800 + 1300 + 60

        res_sc = MOD.evaluate_sync_control(sc_raw, config=self.config)
        self.assertTrue(res_sc["passed"], f"Expected sync_control with known spikes to pass, got {res_sc['violations']}")
        wb = res_sc["modes"]["current_16root_world"]["writeback"]
        self.assertEqual(wb["cold_window"], "1..60 (N=60)")
        self.assertEqual(wb["steady_window"], "61..360 (N=300)")
        self.assertEqual(wb["tail_window"], "361..421 (N=61)")
        self.assertEqual(wb["max_window"], "1..421 (N=421)")
        self.assertEqual(wb["cold_max_ms"], "0.3500")
        self.assertEqual(wb["cold_max_step"], 7)
        self.assertEqual(wb["steady_max_ms"], "0.4200")
        self.assertEqual(wb["steady_max_step"], 200)
        self.assertEqual(wb["tail_max_ms"], "0.3800")
        self.assertEqual(wb["tail_max_step"], 410)
        self.assertEqual(wb["all_max_ms"], "0.4200")
        self.assertEqual(wb["all_max_step"], 200)

        su = res_sc["modes"]["current_16root_world"]["sync_unclassified"]
        self.assertEqual(su["cold_max_ms"], "0.0040")
        self.assertEqual(su["cold_max_step"], 7)
        self.assertEqual(su["steady_max_ms"], "0.0050")
        self.assertEqual(su["steady_max_step"], 200)
        self.assertEqual(su["tail_max_ms"], "0.0060")
        self.assertEqual(su["tail_max_step"], 410)
        self.assertEqual(su["all_max_ms"], "0.0060")
        self.assertEqual(su["all_max_step"], 410)

        # 自己申告窓の改ざんは設定側と照合して EVIDENCE 違反で拒否される
        sc_bad_win = copy.deepcopy(sc_raw)
        sc_bad_win["steady_start_step"] = 2
        sc_bad_win["steady_end_step"] = 420
        res_bad_win = MOD.evaluate_sync_control(sc_bad_win, config=self.config)
        self.assertFalse(res_bad_win["passed"])
        self.assertTrue(
            any(v["id"] == "EVIDENCE" and "steady_start_step" in v["detail"] for v in res_bad_win["violations"]),
            f"Expected steady_start_step mismatch, got {res_bad_win['violations']}",
        )
        self.assertTrue(
            any(v["id"] == "EVIDENCE" and "steady_end_step" in v["detail"] for v in res_bad_win["violations"]),
            f"Expected steady_end_step mismatch, got {res_bad_win['violations']}",
        )

        sc_bad_total = copy.deepcopy(sc_raw)
        sc_bad_total["total_steps"] = 400
        res_bad_total = MOD.evaluate_sync_control(sc_bad_total, config=self.config)
        self.assertFalse(res_bad_total["passed"])
        self.assertTrue(
            any(v["id"] == "EVIDENCE" and "total_steps" in v["detail"] for v in res_bad_total["violations"]),
            f"Expected total_steps mismatch, got {res_bad_total['violations']}",
        )


if __name__ == "__main__":
    unittest.main()
