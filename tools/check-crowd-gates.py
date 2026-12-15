#!/usr/bin/env python3
"""Pathfinding群衆 軽量案 独立判定器 (段1締め・完全独立閉包版)。

生整数tick・バイト数・件数・個体ID対応・経路B全イベント(時刻/flow/callstack)・
経路C・境界2フレーム実マーカー導出と汚染検査・実Jobサンプル・Native台帳+独立snapshot・
Unity XMLから独立再計算し、自己申告の真偽値や硬書き窓に依存せず厳格判定する。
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
REAL_CROWD_JOB_PREFIXES = ("BurstGround", "BurstSurface", "BurstAir")
FORBIDDEN_SPAN_JOBS = (
    "CrowdTimedCalibrationJob",
    "CrowdJobStartProbeJob",
    "CrowdJobEndProbeJob",
    "CrowdAllocationProbeJob",
)

# 狭い根拠付き背景フレームワーク規則:
# 親チェーンと割当呼出列の両方に群衆/Pathfinding本体が含まれない場合のみ許可する。
# 16進だけの呼出列しかない空チェーン割当は絶対に証明済み背景へ入れない。
NARROW_ENGINE_BACKGROUND_PARENTS = (
    "Profiler.CollectMethodsMetadata",
    "Application.TickSceneTracker",
    "Application.TickProgress",
    "UpdatePostFrame",
    "RuntimeContentSystem",
    "EditorApplication.update: Unity.Entities.Content.RuntimeContentSystem.Update",
    "MonoCompiler.Tick",
    "UnityEditor.CoreModule.dll!UnityEditor.Scripting.ScriptCompilation::EditorCompilationInterface.TickCompilationPipeline",
    "Profiler.FlushCounters",
    "Profiler.CollectUIToolkitStats",
    "GI.Tick",
    "GISceneManager.Update",
    "UnityEditor.CoreModule.dll!UnityEditor::Lightmapping.ShouldBakeInteractively",
)
NARROW_TESTRUNNER_PARENT_PREFIXES = (
    "UnityEngine.TestRunner.dll!",
    "EditorApplication.update: UnityEditor.TestTools.TestRunner.",
)
NARROW_TESTRUNNER_MAIN_THREAD_CALLSTACK_MARKERS = (
    "UnityEngine.TestRunner.dll!UnityEngine.TestTools.Logging::LogScope.",
    "UnityEditor.TestRunner.dll!UnityEditor.TestTools.TestRunner::EditModePcHelper.",
    "UnityEditor.TestRunner.dll!UnityEditor.TestTools.TestRunner.TestRun::TestJobRunner.",
    "UnityEditor.TestRunner.dll!UnityEditor.TestTools.TestRunner.CommandLineTest::Executer.",
)
NARROW_TESTRUNNER_CALLSTACK_PREFIXES = (
    "UnityEngine.TestRunner.dll!",
    "UnityEditor.TestRunner.dll!",
    "UnityEditor.CoreModule.dll!",
    "UnityEditor.BurstModule.dll!",
    "UnityEngine.CoreModule.dll!",
    "UnityEngine.UIElementsModule.dll!UnityEngine.UIElements::ProfilerUIToolkit.",
    "Unity.Entities.dll!::StaticData.",
    "Unity.Entities.dll!Unity.Entities.Content::RuntimeContentManager.",
    "Unity.ResourceManager.dll!",
    "Unity.Collections.dll!",
    "mscorlib.dll!",
)
ALLOWED_NATIVE_OWNERS = ("Shared", "Ground", "Surface", "Air", "Calibration", "ChildAlias")
TARGET_CODE_CALLSTACK_TOKENS = (
    "UnityKits.Pathfinding.dll!",
    "UnityKits.Pathfinding.Crowd",
    "CrowdNavigationWorld",
    "CrowdTransformSyncUtility",
    "HpaAStarSolver",
    "PortalGraph",
)

REQUIRED_ENV_KEYS = (
    "unity_version",
    "burst_enabled",
    "burst_version",
    "safety_checks",
    "job_worker_count",
    "cpu_model",
    "cpu_logical_cores",
    "system_load",
    "os",
)
REQUIRED_IDENTITY_KEYS = (
    "run_id",
    "boot_id",
    "candidate_sha",
    "config_sha256",
    "comparison_set",
    "scheduled_count",
    "case_id",
    "trial",
    "seed",
    "actual_input_id",
)
PLACEHOLDER_TOKENS = ("unknown", "placeholder", "todo", "tbd", "hardcoded", "dummy")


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


def interval_union_ticks(intervals: list[tuple[int, int]]) -> int:
    """複数の閉区間 [b, e] の和集合長を厳密な整数 tick で返す。"""
    cleaned: list[tuple[int, int]] = []
    for b, e in intervals:
        if e < b:
            raise ValueError(f"CLOCK: end_tick ({e}) < begin_tick ({b})")
        if e > b:
            cleaned.append((b, e))
    if not cleaned:
        return 0
    cleaned.sort()
    total = 0
    cur_b, cur_e = cleaned[0]
    for b, e in cleaned[1:]:
        if b <= cur_e:
            if e > cur_e:
                cur_e = e
        else:
            total += cur_e - cur_b
            cur_b, cur_e = b, e
    total += cur_e - cur_b
    return total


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
            elif key == "burst_version" and (
                val.strip().lower() in PLACEHOLDER_TOKENS or val.strip().startswith("file:")
            ):
                violations.append(
                    {"id": "EVIDENCE", "detail": f"{prefix}.environment.burst_version invalid: {val!r}"}
                )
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

    for s_key in ("run_id", "boot_id", "comparison_set", "case_id", "actual_input_id"):
        val = identity[s_key]
        if not isinstance(val, str) or not val.strip():
            violations.append({"id": "EVIDENCE", "detail": f"{prefix}.identity.{s_key} must be non-empty string"})
        elif val.strip().lower() in PLACEHOLDER_TOKENS:
            violations.append({"id": "EVIDENCE", "detail": f"{prefix}.identity.{s_key} is placeholder: {val!r}"})

    cand = str(identity.get("candidate_sha", ""))
    if not SHA40_RE.match(cand):
        violations.append({"id": "EVIDENCE", "detail": f"{prefix}.identity.candidate_sha invalid SHA-1: {cand!r}"})

    cfg_sha = str(identity.get("config_sha256", ""))
    if not SHA64_RE.match(cfg_sha):
        violations.append({"id": "EVIDENCE", "detail": f"{prefix}.identity.config_sha256 invalid SHA-256: {cfg_sha!r}"})

    try:
        require_pos_int(identity["trial"], f"{prefix}.identity.trial")
        require_int(identity["seed"], f"{prefix}.identity.seed")
        require_pos_int(identity["scheduled_count"], f"{prefix}.identity.scheduled_count")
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
        for t_key in ("run_id", "candidate_sha", "config_sha256", "comparison_set", "scheduled_count", "trial", "seed"):
            if identity.get(t_key) != expected_ticket.get(t_key):
                violations.append(
                    {
                        "id": "EVIDENCE",
                        "detail": f"{prefix}.identity.{t_key}={identity.get(t_key)!r} != ticket {expected_ticket.get(t_key)!r}",
                    }
                )
    return violations


def _callstack_has_target_code(callstack: list[str]) -> bool:
    for frame in callstack:
        if any(tok in frame for tok in TARGET_CODE_CALLSTACK_TOKENS):
            return True
    return False


def _is_hex_only_callstack(callstack: list[str]) -> bool:
    return bool(callstack) and all(frame.startswith("0x") for frame in callstack)


def _callstack_matches_narrow_framework(callstack: list[str], *, allow_hex_only: bool = False) -> bool:
    if not callstack:
        return False
    # 先頭(割当直下)または最上位の有効シンボルが狭いフレームワーク接頭辞に一致し、群衆本体コードを含まないこと
    if _callstack_has_target_code(callstack):
        return False
    for frame in callstack[:8]:
        if frame.startswith("0x"):
            continue
        return any(frame.startswith(pfx) for pfx in NARROW_TESTRUNNER_CALLSTACK_PREFIXES)
    return allow_hex_only


def classify_pathb_event(ev: dict[str, Any]) -> tuple[str, str]:
    """Path-B生イベントを実親子関係・flow・区間・割当呼出列・実スレッドから狭い根拠付き規則で独立分類する。"""
    parent_chain = str(ev.get("parent_chain", "") or "")
    active_marker = str(ev.get("active_marker", "") or "")
    thread_name = str(ev.get("thread_name", "") or "")
    raw_cs = ev.get("callstack")
    callstack = [str(x) for x in raw_cs] if isinstance(raw_cs, list) else []

    segments = [s.strip() for s in parent_chain.split(">") if s.strip()]
    has_bg_probe = "Crowd.BackgroundProbe" in segments
    other_target_markers = [
        seg
        for seg in segments
        if any(seg.startswith(pfx) for pfx in TARGET_MARKER_PREFIXES) and seg != "Crowd.BackgroundProbe"
    ]

    # 最優先: 群衆/HpaStarマーカー内または対象コードの呼出列を持つ割当は絶対に背景へ吸収しない
    if (
        other_target_markers
        or (
            any(active_marker.startswith(pfx) for pfx in TARGET_MARKER_PREFIXES)
            and active_marker != "Crowd.BackgroundProbe"
        )
        or _callstack_has_target_code(callstack)
    ):
        marker_label = active_marker or (other_target_markers[-1] if other_target_markers else "Crowd.TargetCallstack")
        if thread_name == "Main Thread":
            return ("target_main", marker_label)
        return ("target_job", marker_label)

    if has_bg_probe:
        return ("background_proven", "Crowd.BackgroundProbe")

    # 16進だけの呼出列しかない空チェーン割当を証明済み背景と書かない
    if not segments:
        if _is_hex_only_callstack(callstack):
            return ("unknown", "empty_chain_hex_only")
        return ("unknown", "empty_chain")

    # 対象テストメソッド本体配下でのマーカー外割当は不明(unknown)として残す
    if any(seg.startswith("Stage1_") or seg.startswith("HpaStar_") for seg in segments):
        return ("unknown", "test_method_unmarked")

    # Finalizer スレッド上の GC.Finalizer (対象コード呼出列なしは上記で保証済み)
    if thread_name == "Finalizer" and any(seg == "GC.Finalizer" for seg in segments):
        if not callstack or _callstack_matches_narrow_framework(callstack, allow_hex_only=True):
            return ("background_proven", "GC.Finalizer")
        return ("unknown", "")

    # プロファイラのメタデータ収集: プロファイラを有効化したテストアセンブリが呼出列にあることだけで棄却しない
    if any(seg.startswith("Profiler.CollectMethodsMetadata") for seg in segments):
        return ("background_proven", "Profiler.CollectMethodsMetadata")

    # Unity TestRunner のコルーチン管理枠・コマンドライン完了確認枠(テスト本体へ入る前)
    if any(segments[-1].startswith(pfx) for pfx in NARROW_TESTRUNNER_PARENT_PREFIXES):
        if not callstack or _callstack_matches_narrow_framework(callstack, allow_hex_only=True):
            return ("background_proven", segments[-1])
        return ("unknown", "")

    # Main Thread 直下の狭い TestRunner 範囲 (LogScope / EditModePcHelper / TestJobRunner 等)
    if (
        segments == ["Main Thread"]
        and callstack
        and any(any(m in frame for m in NARROW_TESTRUNNER_MAIN_THREAD_CALLSTACK_MARKERS) for frame in callstack[:8])
        and _callstack_matches_narrow_framework(callstack, allow_hex_only=False)
    ):
        return ("background_proven", "TestRunner.MainThread")

    # 狭い根拠付きエンジン・エディタ背景親チェーン: 親チェーンが名前付きエディタ範囲に一致し対象コードを含まない場合
    for token in NARROW_ENGINE_BACKGROUND_PARENTS:
        if any(seg.startswith(token) for seg in segments):
            if not callstack or _callstack_matches_narrow_framework(callstack, allow_hex_only=True):
                return ("background_proven", token)
            return ("unknown", "")

    # Unity Editor の遅延Tickコールバック (Burst進捗更新など): 全管理フレームが狭いUnity/mscorlib枠に限定される場合のみ
    if (
        "UnityEditor.CoreModule.dll!UnityEditor::EditorApplication.Internal_InvokeTickEvents() [Invoke]" in segments
        and callstack
        and not _is_hex_only_callstack(callstack)
        and all(
            frame.startswith("0x") or frame.startswith(NARROW_TESTRUNNER_CALLSTACK_PREFIXES)
            for frame in callstack
        )
    ):
        return ("background_proven", "EditorApplication.Internal_InvokeTickEvents")

    # UnityEngine / UnityEditor エンジン内部メソッド初回呼出に伴う Mono.JIT 割当 (対象コードなしは冒頭で保証済み)
    if (
        len(segments) >= 2
        and segments[-1] == "Mono.JIT"
        and segments[-2].startswith(("UnityEngine.", "UnityEditor."))
        and (not callstack or _callstack_matches_narrow_framework(callstack, allow_hex_only=True))
    ):
        return ("background_proven", f"Mono.JIT({segments[-2]})")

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


def evaluate_native_ledger(
    ledger: Any,
    *,
    limit_bytes: int | None = None,
    require_snapshots: bool = True,
    require_alias_events: bool = False,
) -> dict[str, Any]:
    """実時刻付きNative確保/解放/別名イベント列(正本キー events)と独立snapshotから残高・同時実体ピークを独立再計算する。"""
    violations: list[dict[str, Any]] = []
    if not isinstance(ledger, dict):
        return {
            "passed": False,
            "total_peak_bytes": 0,
            "tick_peak_bytes": 0,
            "final_bytes": 0,
            "owner_peak_bytes": {},
            "snapshot_count": 0,
            "alias_add_count": 0,
            "leaked_ids": [],
            "violations": [{"id": "EVIDENCE", "detail": "Invalid native ledger (expected object with events/snapshots)"}],
        }

    if "events" not in ledger or not isinstance(ledger.get("events"), list):
        extra = " (found unsupported legacy key 'entries')" if "entries" in ledger else ""
        return {
            "passed": False,
            "total_peak_bytes": 0,
            "tick_peak_bytes": 0,
            "final_bytes": 0,
            "owner_peak_bytes": {},
            "snapshot_count": 0,
            "alias_add_count": 0,
            "leaked_ids": [],
            "violations": [{"id": "EVIDENCE", "detail": f"Native ledger missing canonical 'events' list{extra}"}],
        }

    events = ledger["events"]
    snapshots = ledger.get("snapshots", [])
    try:
        require_pos_int(ledger.get("hz", 0), "native_ledger.hz")
    except ValueError as exc:
        violations.append({"id": "EVIDENCE", "detail": str(exc)})

    if not events:
        violations.append({"id": "EVIDENCE", "detail": "Native ledger 'events' list is empty"})

    active_blocks: dict[int, tuple[str, int, int]] = {}  # physical_id -> (owner, size_bytes, alloc_tick)
    active_aliases: dict[int, int] = {}
    seen_alias_ids: set[int] = set()
    owner_current: dict[str, int] = {}
    owner_peak: dict[str, int] = {}
    total_current = 0
    order_peak = 0
    prev_order = -1
    prev_tick = -1
    alias_add_count = 0
    alias_remove_count = 0
    state_by_order: dict[int, tuple[int, int, int, list[int], dict[str, int]]] = {}
    event_tick_by_order: dict[int, int] = {}
    ordered_event_orders: list[int] = []
    block_intervals: list[tuple[int, int, int, int]] = []  # (alloc_tick, free_tick, size_bytes, physical_id)
    max_observed_tick = 0

    for idx, ev in enumerate(events):
        if not isinstance(ev, dict):
            violations.append({"id": "EVIDENCE", "detail": f"native.events[{idx}] must be object"})
            continue
        try:
            order = require_int(ev["order"], f"native.events[{idx}].order")
            tick = require_pos_int(ev["tick"], f"native.events[{idx}].tick")
            physical_id = require_pos_int(ev["physical_id"], f"native.events[{idx}].physical_id")
            size_bytes = require_int(ev["bytes"], f"native.events[{idx}].bytes")
            owner = require_non_empty_str(ev.get("owner"), f"native.events[{idx}].owner")
            event_kind = require_non_empty_str(ev.get("event"), f"native.events[{idx}].event")
        except (KeyError, ValueError) as exc:
            violations.append({"id": "EVIDENCE", "detail": str(exc)})
            continue

        if owner not in ALLOWED_NATIVE_OWNERS:
            violations.append({"id": "EVIDENCE", "detail": f"Unclassified native owner at events[{idx}]: {owner!r}"})

        if tick > max_observed_tick:
            max_observed_tick = tick
        if order <= prev_order:
            violations.append(
                {"id": "EVIDENCE", "detail": f"Native event order non-monotonic at {idx}: {order} <= {prev_order}"}
            )
        if tick < prev_tick:
            violations.append(
                {"id": "CLOCK", "detail": f"Native event tick inverted at {idx}: {tick} < {prev_tick}"}
            )
        prev_order = order
        prev_tick = tick
        event_tick_by_order[order] = tick
        ordered_event_orders.append(order)

        if event_kind == "alloc":
            if size_bytes <= 0:
                violations.append({"id": "EVIDENCE", "detail": f"alloc must have positive bytes (got {size_bytes})"})
                continue
            if physical_id in active_blocks:
                violations.append({"id": "NATIVE_PEAK", "detail": f"Duplicate active physical_id {physical_id}"})
                continue
            active_blocks[physical_id] = (owner, size_bytes, tick)
            owner_current[owner] = owner_current.get(owner, 0) + size_bytes
            if owner_current[owner] > owner_peak.get(owner, 0):
                owner_peak[owner] = owner_current[owner]
            total_current += size_bytes
            if total_current > order_peak:
                order_peak = total_current
        elif event_kind == "free":
            if physical_id not in active_blocks:
                violations.append(
                    {"id": "NATIVE_PEAK", "detail": f"Double or unknown free for physical_id {physical_id}"}
                )
                continue
            # 借用別名が残っている親の解放を拒否
            dangling = [aid for aid, pid in active_aliases.items() if pid == physical_id]
            if dangling:
                violations.append(
                    {"id": "BORROW", "detail": f"Freed physical_id {physical_id} while aliases {dangling} still active"}
                )
            prev_owner, prev_size, alloc_tick = active_blocks.pop(physical_id)
            if prev_owner != owner or prev_size != size_bytes:
                violations.append(
                    {
                        "id": "EVIDENCE",
                        "detail": f"Free mismatch for physical_id {physical_id}: alloc=({prev_owner},{prev_size}) free=({owner},{size_bytes})",
                    }
                )
            if tick < alloc_tick:
                violations.append(
                    {"id": "CLOCK", "detail": f"Free tick {tick} < alloc tick {alloc_tick} for physical_id {physical_id}"}
                )
            block_intervals.append((alloc_tick, tick, prev_size, physical_id))
            owner_current[prev_owner] = owner_current.get(prev_owner, 0) - prev_size
            total_current -= prev_size
            if total_current < 0 or owner_current[prev_owner] < 0:
                violations.append({"id": "EVIDENCE", "detail": f"Negative native balance at order {order}"})
        elif event_kind == "alias_add":
            try:
                alias_id = require_pos_int(ev.get("alias_id", 0), f"native.events[{idx}].alias_id")
            except ValueError as exc:
                violations.append({"id": "EVIDENCE", "detail": str(exc)})
                continue
            if alias_id in seen_alias_ids:
                violations.append({"id": "EVIDENCE", "detail": f"Duplicate alias_id {alias_id} at order {order}"})
                continue
            if physical_id not in active_blocks:
                violations.append({"id": "BORROW", "detail": f"alias_add for inactive physical_id {physical_id}"})
                continue
            if size_bytes != 0:
                violations.append({"id": "NATIVE_PEAK", "detail": f"alias_add must carry 0 physical bytes (got {size_bytes})"})
            seen_alias_ids.add(alias_id)
            active_aliases[alias_id] = physical_id
            alias_add_count += 1
        elif event_kind == "alias_remove":
            try:
                alias_id = require_pos_int(ev.get("alias_id", 0), f"native.events[{idx}].alias_id")
            except ValueError as exc:
                violations.append({"id": "EVIDENCE", "detail": str(exc)})
                continue
            if alias_id not in active_aliases or active_aliases[alias_id] != physical_id:
                violations.append({"id": "BORROW", "detail": f"alias_remove mismatch for alias {alias_id} / pid {physical_id}"})
                continue
            del active_aliases[alias_id]
            alias_remove_count += 1
        else:
            violations.append({"id": "EVIDENCE", "detail": f"Unknown native event kind: {event_kind!r}"})

        state_by_order[order] = (
            total_current,
            len(active_blocks),
            len(active_aliases),
            sorted(active_blocks.keys()),
            dict(owner_current),
        )

    # 未解放ブロックも実時刻ピーク計算へ含める (短命・未解放の同時実体を除外しない)
    leaked_ids = sorted(active_blocks.keys())
    for pid, (_, sz, alloc_tick) in active_blocks.items():
        block_intervals.append((alloc_tick, max_observed_tick + 1, sz, pid))

    # 実時刻 (tick) スイープラインによる同時実体ピーク再計算 (同一tickのallocをfreeより先に処理し保守判定)
    sweep_pts: list[tuple[int, int, int]] = []
    for a_tick, f_tick, sz, _ in block_intervals:
        sweep_pts.append((a_tick, 0, sz))
        sweep_pts.append((f_tick, 1, -sz))
    sweep_pts.sort()
    tick_cur = 0
    tick_peak = 0
    for _, _, delta in sweep_pts:
        tick_cur += delta
        if tick_cur > tick_peak:
            tick_peak = tick_cur

    total_peak = max(order_peak, tick_peak)

    if leaked_ids:
        violations.append({"id": "NATIVE_PEAK", "detail": f"Leaked physical blocks at end: {leaked_ids}"})
    if active_aliases:
        violations.append({"id": "BORROW", "detail": f"Leaked aliases at end: {sorted(active_aliases.keys())}"})
    if require_alias_events and (alias_add_count == 0 or alias_remove_count == 0):
        violations.append({"id": "EVIDENCE", "detail": "Alias control ledger missing alias_add/alias_remove events"})

    next_order_map: dict[int, int] = {}
    for i in range(len(ordered_event_orders) - 1):
        next_order_map[ordered_event_orders[i]] = ordered_event_orders[i + 1]

    if require_snapshots:
        if not isinstance(snapshots, list) or not snapshots:
            violations.append({"id": "EVIDENCE", "detail": "Native ledger missing independent safepoint snapshots"})
        else:
            for s_idx, snap in enumerate(snapshots):
                if not isinstance(snap, dict):
                    violations.append({"id": "EVIDENCE", "detail": f"snapshots[{s_idx}] must be object"})
                    continue
                try:
                    s_order = require_int(snap["order"], f"snapshots[{s_idx}].order")
                    s_tick = require_pos_int(snap["tick"], f"snapshots[{s_idx}].tick")
                    s_total = require_int(snap["total_bytes"], f"snapshots[{s_idx}].total_bytes")
                    s_blk = require_int(snap["active_block_count"], f"snapshots[{s_idx}].active_block_count")
                    s_al = require_int(snap["active_alias_count"], f"snapshots[{s_idx}].active_alias_count")
                    s_pids = sorted(int(x) for x in snap.get("active_physical_ids", []))
                except (KeyError, ValueError) as exc:
                    violations.append({"id": "EVIDENCE", "detail": str(exc)})
                    continue
                if s_order not in state_by_order:
                    violations.append({"id": "EVIDENCE", "detail": f"Snapshot order {s_order} not found in ledger"})
                    continue
                ev_tick = event_tick_by_order[s_order]
                if s_tick < ev_tick:
                    violations.append(
                        {"id": "CLOCK", "detail": f"Snapshot tick {s_tick} precedes event order {s_order} tick {ev_tick}"}
                    )
                if s_order in next_order_map:
                    next_tick = event_tick_by_order[next_order_map[s_order]]
                    if s_tick > next_tick:
                        violations.append(
                            {
                                "id": "CLOCK",
                                "detail": f"Snapshot tick {s_tick} exceeds next event tick {next_tick} (after order {s_order})",
                            }
                        )
                exp_total, exp_blk, exp_al, exp_pids, exp_owners = state_by_order[s_order]
                if (s_total, s_blk, s_al, s_pids) != (exp_total, exp_blk, exp_al, exp_pids):
                    violations.append(
                        {
                            "id": "NATIVE_PEAK",
                            "detail": (
                                f"Independent snapshot mismatch at order {s_order}: "
                                f"snap=({s_total},{s_blk},{s_al},{s_pids}) vs ledger=({exp_total},{exp_blk},{exp_al},{exp_pids})"
                            ),
                        }
                    )
                for field_name, owner_key in (
                    ("shared_bytes", "Shared"),
                    ("ground_bytes", "Ground"),
                    ("surface_bytes", "Surface"),
                    ("air_bytes", "Air"),
                    ("calibration_bytes", "Calibration"),
                ):
                    if field_name in snap:
                        s_ow = require_int(snap[field_name], f"snapshots[{s_idx}].{field_name}")
                        exp_ow = exp_owners.get(owner_key, 0)
                        if s_ow != exp_ow:
                            violations.append(
                                {
                                    "id": "NATIVE_PEAK",
                                    "detail": f"Snapshot owner {field_name}={s_ow} != ledger {exp_ow} at order {s_order}",
                                }
                            )

    if limit_bytes is not None and total_peak >= limit_bytes:
        violations.append(
            {
                "id": "NATIVE_PEAK",
                "detail": f"Simultaneous native peak {total_peak} B (order={order_peak}, tick={tick_peak}) >= limit {limit_bytes} B",
            }
        )

    return {
        "passed": len(violations) == 0,
        "total_peak_bytes": total_peak,
        "order_peak_bytes": order_peak,
        "tick_peak_bytes": tick_peak,
        "final_bytes": total_current,
        "owner_peak_bytes": owner_peak,
        "snapshot_count": len(snapshots) if isinstance(snapshots, list) else 0,
        "alias_add_count": alias_add_count,
        "leaked_ids": leaked_ids,
        "violations": violations,
    }


def evaluate_gc_bc(
    c_frames: list[dict[str, Any]],
    b_events: list[dict[str, Any]] | None,
    *,
    require_b: bool,
    allow_target_gc: bool = False,
    c_capacity: int | None = None,
) -> dict[str, Any]:
    """経路C(確定フレームGC)と経路B(全スレッド生GC.Alloc)を突合し、自己申告真偽値に頼らず独立帰属判定する。"""
    violations: list[dict[str, Any]] = []
    if not isinstance(c_frames, list) or not c_frames:
        violations.append({"id": "GC_INCOMPLETE", "detail": "No Path-C frame samples recorded"})
        return {"passed": False, "violations": violations}

    if c_capacity is not None and len(c_frames) >= c_capacity:
        violations.append(
            {"id": "GC_INCOMPLETE", "detail": f"Path-C sample count {len(c_frames)} reached capacity {c_capacity}"}
        )

    c_by_frame: dict[int, tuple[int, int]] = {}
    c_total_bytes = 0
    c_total_count = 0
    for idx, row in enumerate(c_frames):
        try:
            frame_key = "frame" if "frame" in row else "sample_index"
            frame = require_int(row[frame_key], f"c_frames[{idx}].{frame_key}")
            b_val = require_int(row["bytes"], f"c_frames[{idx}].bytes")
            c_val = require_int(row["count"], f"c_frames[{idx}].count")
        except (KeyError, ValueError) as exc:
            violations.append({"id": "GC_INCOMPLETE", "detail": str(exc)})
            continue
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


def _classify_real_crowd_job_mode(job_name: str) -> str | None:
    if any(bad in job_name for bad in FORBIDDEN_SPAN_JOBS):
        return None
    if job_name.startswith("BurstGround"):
        return "Ground"
    if job_name.startswith("BurstSurface"):
        return "Surface"
    if job_name.startswith("BurstAir"):
        return "Air"
    return None


def check_real_job_triple_overlap(
    job_samples: list[dict[str, Any]],
    *,
    main_thread_id: int | None = None,
) -> dict[str, Any]:
    """実群衆Job(BurstGround*/BurstSurface*/BurstAir*)のみを対象に3つの異なる非メインworker上の実重なりを独立判定する。

    スピンJob(CrowdTimedCalibrationJob)・開始/終了プローブJob(キュー待ち区間)・予約span・メインスレッドはすべて拒否する。
    """
    forbidden_job_count = 0
    queue_wait_probe_count = 0
    main_thread_count = 0
    invalid_job_name_count = 0

    by_frame_modes: dict[int, dict[str, list[tuple[int, int, str]]]] = {}
    by_frame_all_workers: dict[int, list[tuple[int, int, str, str]]] = {}

    for idx, js in enumerate(job_samples):
        name = str(js.get("name", js.get("job_name", "")) or "")
        if "CrowdJobStartProbeJob" in name or "CrowdJobEndProbeJob" in name or js.get("span_kind") == "queue_wait_probe":
            queue_wait_probe_count += 1
            continue
        if any(bad in name for bad in FORBIDDEN_SPAN_JOBS):
            forbidden_job_count += 1
            continue
        mode = _classify_real_crowd_job_mode(name)
        if mode is None:
            # TransformSync 等の非3形態実Jobは対象外としてスキップ。ただし Ground/Surface/Air を名乗る未知Jobは拒否
            cat = str(js.get("category", ""))
            if cat in ("Ground", "Surface", "Air"):
                invalid_job_name_count += 1
            continue

        tname = str(js.get("thread_name", ""))
        tid = js.get("thread_id")
        if tname == "Main Thread" or (main_thread_id is not None and tid == main_thread_id):
            main_thread_count += 1
            continue

        frame = require_int(js.get("frame", js.get("step_id", 0)), f"job_samples[{idx}].frame")
        b = require_int(js.get("start_ns", js.get("begin_tick", 0)), f"job_samples[{idx}].start")
        e = require_int(js.get("end_ns", js.get("end_tick", 0)), f"job_samples[{idx}].end")
        if e < b:
            raise ValueError(f"CLOCK: job_samples[{idx}] end ({e}) < start ({b})")
        worker_key = tname if tname else f"tid:{tid}"
        by_frame_modes.setdefault(frame, {}).setdefault(mode, []).append((b, e, worker_key))
        by_frame_all_workers.setdefault(frame, []).append((b, e, worker_key, mode))

    cross_mode_triple_frames = 0
    max_simultaneous_workers = 0

    for frame, intervals in by_frame_all_workers.items():
        pts: list[tuple[int, int, str]] = []
        for b, e, wk, _ in intervals:
            if e > b:
                pts.append((b, 1, wk))
                pts.append((e, -1, wk))
        pts.sort()
        active: dict[str, int] = {}
        for _, d, wk in pts:
            active[wk] = active.get(wk, 0) + d
            if active[wk] <= 0:
                del active[wk]
            if len(active) > max_simultaneous_workers:
                max_simultaneous_workers = len(active)

    for frame, cats in by_frame_modes.items():
        if not ("Ground" in cats and "Surface" in cats and "Air" in cats):
            continue
        found = False
        for gb, ge, gt in cats["Ground"]:
            for sb, se, st in cats["Surface"]:
                lo2 = max(gb, sb)
                hi2 = min(ge, se)
                if hi2 <= lo2:
                    continue
                for ab, ae, at in cats["Air"]:
                    if min(hi2, ae) > max(lo2, ab) and len({gt, st, at}) == 3:
                        found = True
                        break
                if found:
                    break
            if found:
                break
        if found:
            cross_mode_triple_frames += 1

    return {
        "real_crowd_job_frames": len(by_frame_all_workers),
        "cross_mode_triple_overlap_frames": cross_mode_triple_frames,
        "max_simultaneous_distinct_workers": max_simultaneous_workers,
        "forbidden_spin_job_spans": forbidden_job_count,
        "queue_wait_probe_spans": queue_wait_probe_count,
        "invalid_job_name_spans": invalid_job_name_count,
        "main_thread_job_samples": main_thread_count,
    }


def _build_boundary_frame_record(
    frame: int,
    c_by_frame: dict[int, tuple[int, int]],
    classified_events: list[tuple[dict[str, Any], str, str]],
) -> dict[str, Any]:
    """境界1フレームのPath-B/Path-C件数・バイト数・差分・未証明空チェーン差分を集計する。"""
    cb, cc = c_by_frame.get(frame, (0, 0))
    bb = 0
    bc = 0
    bg_b = 0
    bg_c = 0
    unproven_b = 0
    unproven_c = 0
    unproven_threads: set[str] = set()
    target_b = 0
    target_c = 0

    for ev, attr, _ in classified_events:
        if int(ev["frame"]) != frame:
            continue
        ev_b = int(ev["bytes"])
        bb += ev_b
        bc += 1
        if attr == "background_proven":
            bg_b += ev_b
            bg_c += 1
        elif attr in ("target_main", "target_job"):
            target_b += ev_b
            target_c += 1
        else:
            unproven_b += ev_b
            unproven_c += 1
            tname = str(ev.get("thread_name", "") or "unknown")
            unproven_threads.add(tname)

    return {
        "frame": frame,
        "path_c_count": cc,
        "path_c_bytes": cb,
        "path_b_count": bc,
        "path_b_bytes": bb,
        "diff_count": cc - bc,
        "diff_bytes": cb - bb,
        "background_proven_count": bg_c,
        "background_proven_bytes": bg_b,
        "target_count": target_c,
        "target_bytes": target_b,
        "unproven_count": unproven_c,
        "unproven_bytes": unproven_b,
        "unproven_threads": sorted(unproven_threads),
    }


def evaluate_calibration(
    pm_raw: dict[str, Any],
    pb_raw: dict[str, Any],
    config: dict[str, Any],
    *,
    expected_ticket: dict[str, Any] | None = None,
    require_crowd_triple_overlap: bool = True,
) -> dict[str, Any]:
    """PlayMode生出力とPath-B全抽出イベント・マーカー・Job・flowから校正を完全独立判定する。"""
    violations: list[dict[str, Any]] = []
    diagnostics: list[dict[str, Any]] = []
    violations.extend(
        validate_identity(
            pm_raw.get("identity"),
            "calibration",
            expected_ticket=expected_ticket,
            expected_case_id=str(pm_raw.get("case_id", "M_CAL_SMALL_WORLD")),
        )
    )
    violations.extend(validate_environment(pm_raw.get("environment"), "calibration"))

    # 生トレース SHA-256 照合
    pm_raw_sha = str(pm_raw.get("raw_profile_sha256", ""))
    pb_raw_sha = str(pb_raw.get("raw_profile_sha256", ""))
    if not SHA64_RE.match(pm_raw_sha) or not SHA64_RE.match(pb_raw_sha) or pm_raw_sha != pb_raw_sha:
        violations.append(
            {
                "id": "EVIDENCE",
                "detail": f"Calibration raw_profile_sha256 invalid or mismatch: pm={pm_raw_sha!r} vs pb={pb_raw_sha!r}",
            }
        )

    cal_cfg = config["calibration"]
    required_sites = list(cal_cfg["required_injection_sites"])
    payload_bytes = int(cal_cfg["injection_payload_bytes"])

    events: list[dict[str, Any]] = pb_raw.get("events", [])
    markers: list[dict[str, Any]] = pb_raw.get("markers", [])
    job_samples: list[dict[str, Any]] = pb_raw.get("job_samples", [])
    flow_events: list[dict[str, Any]] = pb_raw.get("flow_events", [])
    path_c_samples: list[dict[str, Any]] = pm_raw.get("path_c_samples", [])
    path_c_cap = int(pm_raw.get("path_c_capacity", 0) or 0)

    if not path_c_samples:
        violations.append({"id": "GC_INCOMPLETE", "detail": "Calibration missing path_c_samples"})
    elif path_c_cap > 0 and len(path_c_samples) >= path_c_cap:
        violations.append(
            {"id": "GC_INCOMPLETE", "detail": f"Path-C sample count {len(path_c_samples)} reached capacity {path_c_cap}"}
        )

    # 1. 全Path-Bイベントの時刻・flow存在確認 + 狭い規則での独立分類
    classified_events: list[tuple[dict[str, Any], str, str]] = []
    b_by_frame: dict[int, list[int]] = {}
    events_by_span: dict[int, list[tuple[dict[str, Any], str, str]]] = {}
    missing_ts_or_flow = 0

    for idx, ev in enumerate(events):
        try:
            fr = require_int(ev["frame"], f"pathb.events[{idx}].frame")
            by = require_int(ev["bytes"], f"pathb.events[{idx}].bytes")
            sp = require_int(ev.get("span_id", 0), f"pathb.events[{idx}].span_id")
        except (KeyError, ValueError) as exc:
            violations.append({"id": "GC_INCOMPLETE", "detail": str(exc)})
            continue
        if "start_ns" not in ev or not isinstance(ev.get("start_ns"), int) or isinstance(ev.get("start_ns"), bool):
            missing_ts_or_flow += 1
        if "flow_ids" not in ev or not isinstance(ev.get("flow_ids"), list):
            missing_ts_or_flow += 1

        attr, reason = classify_pathb_event(ev)
        classified_events.append((ev, attr, reason))
        b_by_frame.setdefault(fr, [0, 0])
        b_by_frame[fr][0] += by
        b_by_frame[fr][1] += 1
        if sp != 0:
            events_by_span.setdefault(sp, []).append((ev, attr, reason))

    if missing_ts_or_flow > 0:
        violations.append(
            {
                "id": "EVIDENCE",
                "detail": f"Calibration Path-B has {missing_ts_or_flow} events missing start_ns or flow_ids",
            }
        )

    # マーカー・flow索引
    markers_by_span: dict[int, list[dict[str, Any]]] = {}
    for mk in markers:
        sp = int(mk.get("span_id", 0))
        if sp != 0:
            markers_by_span.setdefault(sp, []).append(mk)

    flows_by_id: dict[int, list[dict[str, Any]]] = {}
    for fe in flow_events:
        fid = int(fe.get("flow_id", 0))
        if fid > 0:
            flows_by_id.setdefault(fid, []).append(fe)

    # 接続と切断の境界2フレームを実マーカーと実記録から導出 (フレーム番号を硬書きしない)
    c_by_pframe: dict[int, tuple[int, int]] = {}
    for s in path_c_samples:
        pidx = require_int(s["sample_index"], "path_c_samples.sample_index")
        cb = require_int(s["bytes"], "path_c_samples.bytes")
        cc = require_int(s["count"], "path_c_samples.count")
        c_by_pframe[pidx] = (cb, cc)

    marker_frames_all = [require_int(m.get("frame", 0), "markers.frame") for m in markers]
    job_frames_all = [require_int(j.get("frame", 0), "job_samples.frame") for j in job_samples]
    all_pframes = sorted(set(c_by_pframe.keys()) | set(b_by_frame.keys()) | set(marker_frames_all) | set(job_frames_all))
    min_pf = all_pframes[0] if all_pframes else 0
    max_pf = all_pframes[-1] if all_pframes else 0
    boundary_set: set[int] = set()
    if len(all_pframes) < 3:
        violations.append(
            {
                "id": "GC_INCOMPLETE",
                "detail": f"Calibration requires >= 3 recorded frames (connect + interior + disconnect), got {len(all_pframes)}",
            }
        )
    else:
        boundary_set = {min_pf, max_pf}

    # SessionBegin / SessionEnd マーカーの実在と内側配置を検証
    sess_begin_sp = pm_raw.get("session_begin_span_id")
    sess_end_sp = pm_raw.get("session_end_span_id")
    if isinstance(sess_begin_sp, int) and sess_begin_sp > 0:
        sb_mks = [m for m in markers_by_span.get(sess_begin_sp, []) if m.get("name") == "Crowd.SessionBegin"]
        if len(sb_mks) != 1:
            violations.append(
                {"id": "GC_INCOMPLETE", "detail": f"Expected 1 Crowd.SessionBegin marker for span {sess_begin_sp}, got {len(sb_mks)}"}
            )
        elif int(sb_mks[0]["frame"]) in boundary_set:
            violations.append(
                {"id": "BOUNDARY_CONTAMINATION", "detail": f"Crowd.SessionBegin falls on boundary frame {sb_mks[0]['frame']}"}
            )
    if isinstance(sess_end_sp, int) and sess_end_sp > 0:
        se_mks = [m for m in markers_by_span.get(sess_end_sp, []) if m.get("name") == "Crowd.SessionEnd"]
        if len(se_mks) != 1:
            violations.append(
                {"id": "GC_INCOMPLETE", "detail": f"Expected 1 Crowd.SessionEnd marker for span {sess_end_sp}, got {len(se_mks)}"}
            )
        elif int(se_mks[0]["frame"]) in boundary_set:
            violations.append(
                {"id": "BOUNDARY_CONTAMINATION", "detail": f"Crowd.SessionEnd falls on boundary frame {se_mks[0]['frame']}"}
            )

    # 境界フレームへの群衆マーカー・実群衆Job・対象割当/対象呼出列・注入の侵入を拒否
    boundary_crowd_markers = [
        m
        for m in markers
        if int(m.get("frame", -1)) in boundary_set
        and any(str(m.get("name", "")).startswith(pfx) for pfx in TARGET_MARKER_PREFIXES)
    ]
    if boundary_crowd_markers:
        sample_m = boundary_crowd_markers[0]
        violations.append(
            {
                "id": "BOUNDARY_CONTAMINATION",
                "detail": f"Crowd/HpaStar marker {sample_m.get('name')!r} overlapped boundary frame {sample_m.get('frame')} (count={len(boundary_crowd_markers)})",
            }
        )

    boundary_real_jobs = [
        j
        for j in job_samples
        if int(j.get("frame", -1)) in boundary_set
        and _classify_real_crowd_job_mode(str(j.get("name", j.get("job_name", "")) or "")) is not None
    ]
    if boundary_real_jobs:
        sample_j = boundary_real_jobs[0]
        violations.append(
            {
                "id": "BOUNDARY_CONTAMINATION",
                "detail": f"Real crowd job {sample_j.get('name')!r} overlapped boundary frame {sample_j.get('frame')} (count={len(boundary_real_jobs)})",
            }
        )

    interior_unknown_count = 0
    interior_unknown_bytes = 0
    boundary_unproven_count = 0
    boundary_unproven_bytes = 0
    bg_count = 0
    target_count = 0
    boundary_target_count = 0
    boundary_target_bytes = 0

    for ev, attr, _ in classified_events:
        fr = int(ev["frame"])
        by = int(ev["bytes"])
        if fr in boundary_set:
            if attr in ("target_main", "target_job"):
                boundary_target_count += 1
                boundary_target_bytes += by
                target_count += 1
            elif attr == "background_proven":
                bg_count += 1
            else:
                boundary_unproven_count += 1
                boundary_unproven_bytes += by
        else:
            if attr == "unknown":
                interior_unknown_count += 1
                interior_unknown_bytes += by
            elif attr == "background_proven":
                bg_count += 1
            else:
                target_count += 1

    if boundary_target_count > 0:
        sample_bt = next(
            (
                f"frame={e.get('frame')} bytes={e.get('bytes')} pc={e.get('parent_chain', '')!r}"
                for e, a, _ in classified_events
                if int(e["frame"]) in boundary_set and a in ("target_main", "target_job")
            ),
            "",
        )
        violations.append(
            {
                "id": "BOUNDARY_CONTAMINATION",
                "detail": f"Calibration boundary frames contain {boundary_target_count} target allocations ({boundary_target_bytes} B); sample={sample_bt}",
            }
        )

    # 内側フレームでは unknown=0 を厳格要求 (空チェーン含む)
    if interior_unknown_count > 0:
        sample_unknown = next(
            (
                f"frame={e.get('frame')} bytes={e.get('bytes')} pc={e.get('parent_chain', '')!r}"
                for e, a, _ in classified_events
                if int(e["frame"]) not in boundary_set and a == "unknown"
            ),
            "",
        )
        violations.append(
            {
                "id": "GC_UNKNOWN",
                "detail": f"Calibration Path-B has {interior_unknown_count} unknown events ({interior_unknown_bytes} B) on interior frames; sample={sample_unknown}",
            }
        )

    # 内側フレームの Path-C vs Path-B 完全一致 (境界2フレームの差分は記録のみ行い、内側の欠落救済に使わない)
    interior_bc_mismatch_frames = 0
    interior_bc_mismatch_details: list[str] = []
    for pf in all_pframes:
        if pf in boundary_set:
            continue
        cb, cc = c_by_pframe.get(pf, (0, 0))
        bb, bc = b_by_frame.get(pf, [0, 0])
        if cb != bb or cc != bc:
            interior_bc_mismatch_frames += 1
            msg = f"frame {pf}: C=({cb}B,{cc}) vs B=({bb}B,{bc})"
            interior_bc_mismatch_details.append(msg)
            if interior_bc_mismatch_frames <= 5:
                violations.append({"id": "GC_INCOMPLETE", "detail": f"Calibration interior Path-B/C mismatch at {msg}"})

    boundary_summary: dict[str, Any] | None = None
    if boundary_set:
        boundary_summary = {
            "connect": _build_boundary_frame_record(min_pf, c_by_pframe, classified_events),
            "disconnect": _build_boundary_frame_record(max_pf, c_by_pframe, classified_events),
            "boundary_crowd_markers": len(boundary_crowd_markers),
            "boundary_real_jobs": len(boundary_real_jobs),
            "boundary_target_events": boundary_target_count,
            "boundary_target_bytes": boundary_target_bytes,
        }

    # 2. 無割当5回 (マーカー実在 + 割当0 + 同一フレームの観測器対象GC 0)
    zero_meta = pm_raw.get("zero_alloc_meta", [])
    if len(zero_meta) < int(cal_cfg["zero_alloc_control_loops"]):
        violations.append(
            {
                "id": "GC_INCOMPLETE",
                "detail": f"Expected >= {cal_cfg['zero_alloc_control_loops']} zero_alloc_meta, got {len(zero_meta)}",
            }
        )
    zero_pframes: set[int] = set()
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
            continue
        zero_pframes.add(int(sentinels[0]["frame"]))
        z_evs = events_by_span.get(sp, [])
        if z_evs:
            zb = sum(int(e["bytes"]) for e, _, _ in z_evs)
            violations.append(
                {"id": "GC_TARGET", "detail": f"Zero-alloc loop {idx} allocated {zb} B ({len(z_evs)} allocs)"}
            )
    # 無割当フレームでの観測器対象GCが0であることを独立検査
    for zpf in sorted(zero_pframes):
        z_target = sum(
            int(e["bytes"])
            for (e, a, _) in classified_events
            if int(e["frame"]) == zpf and a in ("target_main", "target_job")
        )
        if z_target != 0:
            violations.append(
                {"id": "GC_TARGET", "detail": f"Unexpected target/observer GC {z_target} B on zero-alloc frame {zpf}"}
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

    # 4. 7箇所注入 (自己申告 inside_injection_probe / executed_on_worker を使わず parent_chain・thread_name・span_id から独立導出)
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
    max_site_pframe = -1
    site_details: list[dict[str, Any]] = []
    for idx, inj in enumerate(site_meta):
        site = str(inj.get("site", ""))
        seen_sites[site] = seen_sites.get(site, 0) + 1
        sp = require_pos_int(inj["span_id"], f"site_injection_meta[{idx}].span_id")
        inj_evs = [
            (e, a, r)
            for (e, a, r) in events_by_span.get(sp, [])
            if "Crowd.InjectionProbe" in str(e.get("parent_chain", ""))
        ]
        if len(inj_evs) != 1:
            violations.append(
                {
                    "id": "PROBE_SITE",
                    "detail": f"Site {site} captured_events={len(inj_evs)} (expected 1) for span {sp}",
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
            and "Crowd.InjectionProbe" not in str(e.get("parent_chain", ""))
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
        if ev_pf > max_site_pframe:
            max_site_pframe = ev_pf
        site_details.append(
            {
                "site": site,
                "span_id": sp,
                "profiler_frame": ev_pf,
                "bytes": ev_b,
                "thread_name": ev_thread,
                "executed_on_non_main_worker": ev_thread != "Main Thread",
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

    # 5. 非空虚な3対照 (background_only, delayed_job_before_harvest + 実flow辺, final_drain_only 末尾配置)
    controls = pm_raw.get("gc_controls_meta", {})

    bg_ctrl = controls.get("background_only")
    if not isinstance(bg_ctrl, dict):
        violations.append({"id": "GC_INCOMPLETE", "detail": "Missing gc_controls_meta.background_only"})
    else:
        bg_sp = require_pos_int(bg_ctrl.get("span_id", 0), "gc_controls_meta.background_only.span_id")
        bg_req = require_pos_int(bg_ctrl.get("payload_bytes", 0), "gc_controls_meta.background_only.payload_bytes")
        bg_evs = events_by_span.get(bg_sp, [])
        if len(bg_evs) != 1 or int(bg_evs[0][0]["bytes"]) < bg_req or bg_evs[0][1] != "background_proven":
            violations.append(
                {"id": "GC_INCOMPLETE", "detail": f"background_only control failed: events={len(bg_evs)}, req={bg_req}"}
            )

    del_ctrl = controls.get("delayed_job_before_harvest")
    if not isinstance(del_ctrl, dict):
        violations.append({"id": "GC_INCOMPLETE", "detail": "Missing gc_controls_meta.delayed_job_before_harvest"})
    else:
        del_sp = require_int(del_ctrl.get("span_id", 0), "delayed_job_before_harvest.span_id")
        del_fid = require_int(del_ctrl.get("flow_id", 0), "delayed_job_before_harvest.flow_id")
        del_req = require_int(del_ctrl.get("payload_bytes", 0), "delayed_job_before_harvest.payload_bytes")
        sched_f = require_int(del_ctrl.get("schedule_unity_frame", 0), "delayed_job_before_harvest.schedule_unity_frame")
        exec_f = require_int(del_ctrl.get("executed_unity_frame", 0), "delayed_job_before_harvest.executed_unity_frame")
        harv_f = require_int(del_ctrl.get("harvest_unity_frame", 0), "delayed_job_before_harvest.harvest_unity_frame")
        del_evs = [
            (e, a, r)
            for (e, a, r) in events_by_span.get(del_sp, [])
            if "Crowd.DelayedControlProbe" in str(e.get("parent_chain", ""))
        ]
        if del_sp <= 0 or del_fid <= 0 or del_req < payload_bytes or exec_f <= sched_f or harv_f <= sched_f or len(del_evs) != 1:
            violations.append(
                {
                    "id": "GC_INCOMPLETE",
                    "detail": (
                        f"delayed_job_before_harvest invalid: span={del_sp}, flow={del_fid}, "
                        f"sched={sched_f}, exec={exec_f}, harvest={harv_f}, matched={len(del_evs)}"
                    ),
                }
            )
        else:
            del_ev = del_evs[0][0]
            if int(del_ev["bytes"]) < del_req:
                violations.append(
                    {"id": "GC_INCOMPLETE", "detail": f"delayed_job_before_harvest bytes {del_ev['bytes']} < {del_req}"}
                )
            ev_fids = [int(x) for x in del_ev.get("flow_ids", [])]
            if del_fid not in ev_fids:
                violations.append(
                    {"id": "GC_INCOMPLETE", "detail": f"delayed_job_before_harvest event missing flow_id {del_fid} (got {ev_fids})"}
                )
            f_edges = flows_by_id.get(del_fid, [])
            begin_frames = [int(x["frame"]) for x in f_edges if x.get("flow_type") == "Begin"]
            next_or_end_frames = [int(x["frame"]) for x in f_edges if x.get("flow_type") in ("Next", "End")]
            if not begin_frames or not next_or_end_frames or max(next_or_end_frames) <= min(begin_frames):
                violations.append(
                    {
                        "id": "GC_INCOMPLETE",
                        "detail": f"delayed_job_before_harvest flow_id {del_fid} lacks cross-frame Begin->Next/End edge: begin={begin_frames}, next_end={next_or_end_frames}",
                    }
                )

    drn_ctrl = controls.get("final_drain_only")
    if not isinstance(drn_ctrl, dict):
        violations.append({"id": "GC_INCOMPLETE", "detail": "Missing gc_controls_meta.final_drain_only"})
    else:
        drn_sp = require_int(drn_ctrl.get("span_id", 0), "final_drain_only.span_id")
        drn_req = require_int(drn_ctrl.get("payload_bytes", 0), "final_drain_only.payload_bytes")
        drn_evs = [
            (e, a, r)
            for (e, a, r) in events_by_span.get(drn_sp, [])
            if "Crowd.PostDrainCollect" in str(e.get("parent_chain", ""))
            and "Crowd.FinalDrainControlProbe" in str(e.get("parent_chain", ""))
        ]
        if drn_sp <= 0 or drn_req < payload_bytes or len(drn_evs) != 1:
            violations.append(
                {
                    "id": "GC_INCOMPLETE",
                    "detail": f"final_drain_only vacuous or invalid: span={drn_sp}, req={drn_req}, matched={len(drn_evs)}",
                }
            )
        else:
            drn_ev = drn_evs[0][0]
            if int(drn_ev["bytes"]) < drn_req:
                violations.append(
                    {"id": "GC_INCOMPLETE", "detail": f"final_drain_only bytes {drn_ev['bytes']} < {drn_req}"}
                )
            if max_site_pframe >= 0 and int(drn_ev["frame"]) <= max_site_pframe:
                violations.append(
                    {
                        "id": "GC_INCOMPLETE",
                        "detail": f"final_drain_only frame {drn_ev['frame']} is not at recording end (after sites max frame {max_site_pframe})",
                    }
                )

    # 6. 時計対照 (直列 + clock_worker_control 3worker) と 実群衆Job三重重なり(spin Jobを許さない)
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

    # 旧 parallel_overlap_spans にスピンJobへ Ground/Surface/Air を付けた偽装があれば即拒否
    legacy_par_spans = clock_cal.get("parallel_overlap_spans", [])
    if isinstance(legacy_par_spans, list) and legacy_par_spans:
        legacy_check = check_real_job_triple_overlap(legacy_par_spans, main_thread_id=cal_main_tid)
        if (
            legacy_check["forbidden_spin_job_spans"] > 0
            or legacy_check["queue_wait_probe_spans"] > 0
            or legacy_check["invalid_job_name_spans"] > 0
        ):
            violations.append(
                {
                    "id": "OVERLAP",
                    "detail": f"Spin/probe/non-real job disguised as crowd triple-overlap rejected: {legacy_check}",
                }
            )

    # 純粋な時計/worker対照 (clock_worker_control: 形態名なしの CrowdTimedCalibrationJob 3worker)
    cw_ctrl = clock_cal.get("clock_worker_control", [])
    cw_distinct_workers: set[int] = set()
    cw_triple_overlap = False
    if isinstance(cw_ctrl, list) and len(cw_ctrl) == 3:
        intervals_cw = []
        for idx, row in enumerate(cw_ctrl):
            b = require_int(row["begin_tick"], f"clock_worker_control[{idx}].begin_tick")
            e = require_int(row["end_tick"], f"clock_worker_control[{idx}].end_tick")
            tid = require_pos_int(row["thread_id"], f"clock_worker_control[{idx}].thread_id")
            if e < b:
                violations.append({"id": "CLOCK", "detail": f"clock_worker_control[{idx}] inverted ticks"})
            if cal_main_tid is None or tid != int(cal_main_tid):
                cw_distinct_workers.add(tid)
            intervals_cw.append((b, e, tid))
        lo = max(x[0] for x in intervals_cw)
        hi = min(x[1] for x in intervals_cw)
        if hi > lo and len(cw_distinct_workers) == 3:
            cw_triple_overlap = True
    if not cw_triple_overlap:
        violations.append(
            {
                "id": "CLOCK",
                "detail": f"clock_worker_control failed 3-distinct-worker clock proof (workers={sorted(cw_distinct_workers)})",
            }
        )

    # 実群衆Job (Path-B job_samples) の三重実働判定:
    # スピンJob・キュー待ちプローブ・偽装Jobは常に違反(OVERLAP)。
    # 段2前の逐次本体での実群衆Job三重重なり0は、段1締め時は PARALLEL_MISSING 診断として段2へ渡す。
    real_job_overlap = check_real_job_triple_overlap(job_samples, main_thread_id=cal_main_tid)
    if (
        real_job_overlap["forbidden_spin_job_spans"] > 0
        or real_job_overlap["queue_wait_probe_spans"] > 0
        or real_job_overlap["invalid_job_name_spans"] > 0
    ):
        violations.append({"id": "OVERLAP", "detail": f"Forbidden spin/probe/non-real job in job_samples: {real_job_overlap}"})
    if real_job_overlap["cross_mode_triple_overlap_frames"] < 1:
        parallel_entry = {
            "id": "PARALLEL_MISSING",
            "detail": (
                f"Real crowd jobs had 0 cross-mode 3-worker overlap frames "
                f"(max_simultaneous_distinct_workers={real_job_overlap['max_simultaneous_distinct_workers']}, "
                f"real_crowd_job_frames={real_job_overlap['real_crowd_job_frames']})"
            ),
        }
        if require_crowd_triple_overlap:
            violations.append(parallel_entry)
        else:
            diagnostics.append(parallel_entry)

    # 7. Native校正 (実時刻 + 別名対照 + 独立snapshot)
    nat_grow = evaluate_native_ledger(pm_raw.get("native_calibration_grow_1_to_2_mib"), require_snapshots=True)
    if not nat_grow["passed"] or nat_grow["total_peak_bytes"] < 3 * 1024 * 1024:
        violations.append({"id": "NATIVE_PEAK", "detail": f"Native 1->2 MiB growth calibration failed: {nat_grow}"})

    nat_alias = evaluate_native_ledger(
        pm_raw.get("native_calibration_alias_control"),
        require_snapshots=True,
        require_alias_events=True,
    )
    if not nat_alias["passed"] or nat_alias["total_peak_bytes"] != 16 * 1024 * 1024:
        violations.append({"id": "NATIVE_PEAK", "detail": f"Native alias control failed: {nat_alias}"})

    nat_limit = int(config["native_gates_bytes"]["calibration_overlap_limit"]["num"])
    nat_overlap_pos = evaluate_native_ledger(
        pm_raw.get("native_calibration_40_40_sequential"),
        limit_bytes=nat_limit,
        require_snapshots=True,
    )
    if not nat_overlap_pos["passed"] or nat_overlap_pos["total_peak_bytes"] >= nat_limit:
        violations.append({"id": "NATIVE_PEAK", "detail": f"Native 40->40 sequential failed: {nat_overlap_pos}"})

    nat_overlap_neg = evaluate_native_ledger(
        pm_raw.get("native_calibration_40_40_overlap_negative"),
        limit_bytes=nat_limit,
        require_snapshots=True,
    )
    if nat_overlap_neg["passed"] or nat_overlap_neg["total_peak_bytes"] < 80 * 1024 * 1024:
        violations.append(
            {"id": "NATIVE_PEAK", "detail": f"Native 40+40 overlap negative was not rejected: {nat_overlap_neg}"}
        )

    return {
        "case_id": pm_raw.get("case_id", "M_CAL_SMALL_WORLD"),
        "passed": len(violations) == 0,
        "capture_rate": f"{matched_sites}/{len(required_sites)}",
        "recorded_window": [min_pf, max_pf],
        "boundary_frames": [min_pf, max_pf] if boundary_set else [],
        "interior_window": [min_pf + 1, max_pf - 1] if boundary_set else [],
        "total_pathb_events": len(events),
        "interior_unknown_events": interior_unknown_count,
        "interior_unknown_bytes": interior_unknown_bytes,
        "boundary_unproven_events": boundary_unproven_count,
        "boundary_unproven_bytes": boundary_unproven_bytes,
        "background_proven_events": bg_count,
        "target_events": target_count,
        "interior_bc_mismatch_frames": interior_bc_mismatch_frames,
        "interior_bc_mismatch_details": interior_bc_mismatch_details[:10],
        "boundary_summary": boundary_summary,
        "site_details": site_details,
        "clock_worker_control_3workers": cw_triple_overlap,
        "real_crowd_job_overlap": real_job_overlap,
        "native_grow_peak_bytes": nat_grow["total_peak_bytes"],
        "native_alias_peak_bytes": nat_alias["total_peak_bytes"],
        "native_seq_peak_bytes": nat_overlap_pos["total_peak_bytes"],
        "native_overlap_neg_peak_bytes": nat_overlap_neg["total_peak_bytes"],
        "diagnostics": diagnostics,
        "violations": violations,
    }


def _lookup_case_config(config: dict[str, Any], case_id: str) -> dict[str, Any] | None:
    for c in config.get("stage1_cases", []):
        if str(c.get("case_id", "")) == case_id:
            return c
    return None


def _max_with_step(samples: list[tuple[int, Fraction]]) -> tuple[Fraction, int | None]:
    if not samples:
        return Fraction(0), None
    best_step, best_val = samples[0]
    for st, val in samples[1:]:
        if val > best_val:
            best_step, best_val = st, val
    return best_val, best_step


def _window_labels(
    steady_start: int,
    steady_end: int,
    expected_total_frames: int,
    cold_n: int,
    steady_n: int,
    tail_n: int,
    all_n: int,
) -> dict[str, str]:
    return {
        "cold_window": f"1..{steady_start - 1} (N={cold_n})" if steady_start > 1 else f"none (N={cold_n})",
        "steady_window": f"{steady_start}..{steady_end} (N={steady_n})",
        "tail_window": f"{steady_end + 1}..{expected_total_frames} (N={tail_n})"
        if expected_total_frames > steady_end
        else f"none (N={tail_n})",
        "max_window": f"1..{all_n} (N={all_n})",
    }


def evaluate_benchmark_case(
    raw: dict[str, Any],
    config: dict[str, Any],
    *,
    expected_ticket: dict[str, Any] | None = None,
    pb_raw: dict[str, Any] | None = None,
) -> dict[str, Any]:
    violations: list[dict[str, Any]] = []
    case_id = str(raw.get("case_id", "UNKNOWN"))
    violations.extend(
        validate_identity(
            raw.get("identity"),
            case_id,
            expected_ticket=expected_ticket,
            expected_case_id=case_id,
        )
    )
    violations.extend(validate_environment(raw.get("environment"), case_id))

    hz = require_pos_int(raw.get("hz", 0), "hz")
    frames = raw.get("frames", [])
    if not isinstance(frames, list) or not frames:
        violations.append({"id": "EVIDENCE", "detail": "No frame rows recorded"})
        return {"case_id": case_id, "passed": False, "violations": violations}

    # 規則設定から期待母集団とフレーム窓を独立導出 (自己申告 expected_population を信用しない)
    case_cfg = _lookup_case_config(config, case_id)
    if case_cfg is None or "ground_agents" not in case_cfg:
        violations.append({"id": "EVIDENCE", "detail": f"Case {case_id} missing population specification in config"})
        return {"case_id": case_id, "passed": False, "violations": violations}

    exp_g = require_int(case_cfg["ground_agents"], "config.ground_agents")
    exp_s = require_int(case_cfg["surface_agents"], "config.surface_agents")
    exp_a = require_int(case_cfg["air_agents"], "config.air_agents")
    exp_goals = require_pos_int(case_cfg.get("goal_count", 4), "config.goal_count")

    win_name = str(case_cfg.get("window", "standard_or_mutation"))
    win = config["windows"][win_name]
    expected_warmup = int(win["warmup_steps"])
    expected_steady = int(win["steady_steps"])
    expected_tail = int(win["tail_steps"])
    expected_total_frames = expected_warmup + expected_steady + expected_tail
    steady_start = expected_warmup + 1
    steady_end = expected_warmup + expected_steady

    if len(frames) != expected_total_frames:
        violations.append(
            {
                "id": "EVIDENCE",
                "detail": f"Incomplete frame count: got {len(frames)}, expected {expected_total_frames}",
            }
        )

    metrics_keys = ("outer", "shared", "sync", "ground", "surface", "air")
    steady_series: dict[str, list[Fraction]] = {k: [] for k in metrics_keys}
    all_series: dict[str, list[Fraction]] = {k: [] for k in metrics_keys}
    cold_step_series: dict[str, list[tuple[int, Fraction]]] = {k: [] for k in metrics_keys}
    steady_step_series: dict[str, list[tuple[int, Fraction]]] = {k: [] for k in metrics_keys}
    tail_step_series: dict[str, list[tuple[int, Fraction]]] = {k: [] for k in metrics_keys}
    all_step_series: dict[str, list[tuple[int, Fraction]]] = {k: [] for k in metrics_keys}
    transform_sync_steady_series: list[Fraction] = []
    transform_sync_all_series: list[Fraction] = []
    destruction_steady_series: list[Fraction] = []
    destruction_all_series: list[Fraction] = []
    pre_uncovered_steady_series: list[Fraction] = []
    pre_uncovered_all_series: list[Fraction] = []
    outer_uncovered_steady_series: list[Fraction] = []
    outer_uncovered_cold_series: list[Fraction] = []
    outer_uncovered_tail_series: list[Fraction] = []
    outer_uncovered_all_series: list[Fraction] = []
    pre_uncovered_cold_series: list[Fraction] = []
    pre_uncovered_tail_series: list[Fraction] = []
    sync_breakdown_keys = ("join_post", "memory_update", "sink_record", "transform_sync", "binding_record")
    sync_bd_steady: dict[str, list[Fraction]] = {k: [] for k in sync_breakdown_keys}
    sync_bd_all: dict[str, list[Fraction]] = {k: [] for k in sync_breakdown_keys}
    sync_bd_cold_steps: dict[str, list[tuple[int, Fraction]]] = {k: [] for k in sync_breakdown_keys}
    sync_bd_steady_steps: dict[str, list[tuple[int, Fraction]]] = {k: [] for k in sync_breakdown_keys}
    sync_bd_tail_steps: dict[str, list[tuple[int, Fraction]]] = {k: [] for k in sync_breakdown_keys}
    sync_bd_all_steps: dict[str, list[tuple[int, Fraction]]] = {k: [] for k in sync_breakdown_keys}
    sync_unclassified_cold_series: list[Fraction] = []
    sync_unclassified_steady_series: list[Fraction] = []
    sync_unclassified_tail_series: list[Fraction] = []
    sync_unclassified_all_series: list[Fraction] = []
    sync_unclassified_cold_steps: list[tuple[int, Fraction]] = []
    sync_unclassified_steady_steps: list[tuple[int, Fraction]] = []
    sync_unclassified_tail_steps: list[tuple[int, Fraction]] = []
    sync_unclassified_all_steps: list[tuple[int, Fraction]] = []
    surface_post_steady_series: list[Fraction] = []
    surface_post_all_series: list[Fraction] = []
    step_ids_seen: list[int] = []
    step_ids_set: set[int] = set()

    for idx, fr in enumerate(frames):
        step_id = require_int(fr.get("step_id", 0), f"frames[{idx}].step_id")
        if step_id in step_ids_set:
            violations.append({"id": "EVIDENCE", "detail": f"Duplicate step_id {step_id} at frames[{idx}]"})
        step_ids_set.add(step_id)
        step_ids_seen.append(step_id)

        g_cnt = require_int(fr.get("ground_active", 0), f"frames[{idx}].ground_active")
        s_cnt = require_int(fr.get("surface_active", 0), f"frames[{idx}].surface_active")
        a_cnt = require_int(fr.get("air_active", 0), f"frames[{idx}].air_active")
        if g_cnt != exp_g or s_cnt != exp_s or a_cnt != exp_a:
            violations.append(
                {
                    "id": "POPULATION",
                    "detail": f"Step {step_id} active counts ({g_cnt},{s_cnt},{a_cnt}) != config ({exp_g},{exp_s},{exp_a})",
                }
            )
            break

        # 連続同期窓および必須区間 (destruction, surface_post, sync内訳5区間をすべて必須化; 設計3.5 必須区間の欠測は失敗)
        required_span_keys = (
            "outer_begin_tick",
            "outer_end_tick",
            "shared_begin_tick",
            "shared_end_tick",
            "destruction_begin_tick",
            "destruction_end_tick",
            "internal_sync_begin_tick",
            "internal_sync_end_tick",
            "sync_join_post_begin_tick",
            "sync_join_post_end_tick",
            "sync_memory_begin_tick",
            "sync_memory_end_tick",
            "sync_sink_record_begin_tick",
            "sync_sink_record_end_tick",
            "transform_sync_begin_tick",
            "transform_sync_end_tick",
            "sync_binding_record_begin_tick",
            "sync_binding_record_end_tick",
            "sync_window_begin_tick",
            "sync_window_end_tick",
            "ground_begin_tick",
            "ground_end_tick",
            "surface_begin_tick",
            "surface_end_tick",
            "surface_post_begin_tick",
            "surface_post_end_tick",
            "air_begin_tick",
            "air_end_tick",
        )
        missing_tk = next((tk for tk in required_span_keys if tk not in fr), None)
        if missing_tk is not None:
            is_cov_key = (
                missing_tk.startswith("destruction_")
                or missing_tk.startswith("sync_join_post_")
                or missing_tk.startswith("sync_memory_")
                or missing_tk.startswith("sync_sink_record_")
                or missing_tk.startswith("sync_binding_record_")
                or missing_tk.startswith("surface_post_")
            )
            vid = "SPAN_COVERAGE" if is_cov_key else ("SYNC" if "sync" in missing_tk else "CLOCK")
            violations.append({"id": vid, "detail": f"Step {step_id}: missing required span field {missing_tk}"})
            continue
        else:
            outer_b = require_int(fr["outer_begin_tick"], f"frames[{idx}].outer_begin_tick")
            outer_e = require_int(fr["outer_end_tick"], f"frames[{idx}].outer_end_tick")
            is_b = require_int(fr["internal_sync_begin_tick"], f"frames[{idx}].internal_sync_begin_tick")
            ts_b = require_int(fr["transform_sync_begin_tick"], f"frames[{idx}].transform_sync_begin_tick")
            ts_e = require_int(fr["transform_sync_end_tick"], f"frames[{idx}].transform_sync_end_tick")
            sw_b = require_int(fr["sync_window_begin_tick"], f"frames[{idx}].sync_window_begin_tick")
            sw_e = require_int(fr["sync_window_end_tick"], f"frames[{idx}].sync_window_end_tick")

            if sw_b > is_b or sw_e < ts_e or outer_e < sw_e:
                violations.append(
                    {
                        "id": "SYNC",
                        "detail": f"Step {step_id}: continuous sync window [{sw_b},{sw_e}] does not span internal_sync({is_b})..transform_sync({ts_e}) inside outer_end({outer_e})",
                    }
                )
                continue

            try:
                outer_ms = tick_delta_to_ms(outer_b, outer_e, hz)
                sh_b = require_int(fr["shared_begin_tick"], f"frames[{idx}].shared_begin_tick", allow_negative=False)
                sh_e = require_int(fr["shared_end_tick"], f"frames[{idx}].shared_end_tick", allow_negative=False)
                shared_ms = tick_delta_to_ms(sh_b, sh_e, hz)
                sync_ms = tick_delta_to_ms(sw_b, sw_e, hz)
                ts_ms = tick_delta_to_ms(ts_b, ts_e, hz)

                g_b = require_int(fr["ground_begin_tick"], f"frames[{idx}].ground_begin_tick", allow_negative=False)
                g_e = require_int(fr["ground_end_tick"], f"frames[{idx}].ground_end_tick", allow_negative=False)
                s_b = require_int(fr["surface_begin_tick"], f"frames[{idx}].surface_begin_tick", allow_negative=False)
                s_e = require_int(fr["surface_end_tick"], f"frames[{idx}].surface_end_tick", allow_negative=False)
                sp_b = require_int(fr["surface_post_begin_tick"], f"frames[{idx}].surface_post_begin_tick", allow_negative=False)
                sp_e = require_int(fr["surface_post_end_tick"], f"frames[{idx}].surface_post_end_tick", allow_negative=False)
                if sp_e < sp_b:
                    raise ValueError(f"CLOCK: surface_post end_tick ({sp_e}) < begin_tick ({sp_b})")
                if sp_b < outer_b or sp_e > outer_e:
                    violations.append(
                        {
                            "id": "SPAN_COVERAGE",
                            "detail": f"Step {step_id}: surface_post [{sp_b},{sp_e}] outside outer [{outer_b},{outer_e}]",
                        }
                    )
                surface_post_ms = Fraction((sp_e - sp_b) * 1000, hz)
                a_b = require_int(fr["air_begin_tick"], f"frames[{idx}].air_begin_tick", allow_negative=False)
                a_e = require_int(fr["air_end_tick"], f"frames[{idx}].air_end_tick", allow_negative=False)

                g_intervals: list[tuple[int, int]] = [(g_b, g_e)]
                s_intervals: list[tuple[int, int]] = [(s_b, s_e), (sp_b, sp_e)]
                a_intervals: list[tuple[int, int]] = [(a_b, a_e)]
                if "ground_pre_begin_tick" in fr and "ground_pre_end_tick" in fr:
                    g_intervals.append(
                        (
                            require_int(fr["ground_pre_begin_tick"], f"frames[{idx}].ground_pre_begin_tick", allow_negative=False),
                            require_int(fr["ground_pre_end_tick"], f"frames[{idx}].ground_pre_end_tick", allow_negative=False),
                        )
                    )
                if "surface_pre_begin_tick" in fr and "surface_pre_end_tick" in fr:
                    s_intervals.append(
                        (
                            require_int(fr["surface_pre_begin_tick"], f"frames[{idx}].surface_pre_begin_tick", allow_negative=False),
                            require_int(fr["surface_pre_end_tick"], f"frames[{idx}].surface_pre_end_tick", allow_negative=False),
                        )
                    )
                if "air_pre_begin_tick" in fr and "air_pre_end_tick" in fr:
                    a_intervals.append(
                        (
                            require_int(fr["air_pre_begin_tick"], f"frames[{idx}].air_pre_begin_tick", allow_negative=False),
                            require_int(fr["air_pre_end_tick"], f"frames[{idx}].air_pre_end_tick", allow_negative=False),
                        )
                    )

                ground_ms = Fraction(interval_union_ticks(g_intervals) * 1000, hz)
                surface_ms = Fraction(interval_union_ticks(s_intervals) * 1000, hz)
                air_ms = Fraction(interval_union_ticks(a_intervals) * 1000, hz)

                # 前段スパン被覆欠け検査: shared_end / destruction_end から最速形態開始までの未被覆ギャップ
                d_b = require_int(fr["destruction_begin_tick"], f"frames[{idx}].destruction_begin_tick", allow_negative=False)
                d_e = require_int(fr["destruction_end_tick"], f"frames[{idx}].destruction_end_tick", allow_negative=False)
                if d_e < d_b:
                    raise ValueError(f"CLOCK: destruction end_tick ({d_e}) < begin_tick ({d_b})")
                if d_b < outer_b or d_e > outer_e:
                    violations.append(
                        {
                            "id": "SPAN_COVERAGE",
                            "detail": f"Step {step_id}: destruction [{d_b},{d_e}] outside outer [{outer_b},{outer_e}]",
                        }
                    )
                d_interval = (d_b, d_e)
                dest_ms = Fraction((d_e - d_b) * 1000, hz)
                pre_anchor = max(sh_e, d_e)
                earliest_mode_b = min(
                    min(b for b, _ in g_intervals),
                    min(b for b, _ in s_intervals),
                    min(b for b, _ in a_intervals),
                )
                pre_uncovered_ticks = max(0, earliest_mode_b - pre_anchor)
                pre_uncovered_ms = Fraction(pre_uncovered_ticks * 1000, hz)

                # outer内完全被覆検査: outer [outer_b, outer_e] に対する全構成スパン和集合の未被覆区間
                all_component_intervals: list[tuple[int, int]] = [(sh_b, sh_e), d_interval, (sw_b, sw_e)]
                all_component_intervals.extend(g_intervals)
                all_component_intervals.extend(s_intervals)
                all_component_intervals.extend(a_intervals)
                clipped_components: list[tuple[int, int]] = []
                for cb, ce in all_component_intervals:
                    cl_b = max(outer_b, cb)
                    cl_e = min(outer_e, ce)
                    if cl_e > cl_b:
                        clipped_components.append((cl_b, cl_e))
                covered_outer_ticks = interval_union_ticks(clipped_components)
                outer_uncovered_ticks = max(0, (outer_e - outer_b) - covered_outer_ticks)
                outer_uncovered_ms = Fraction(outer_uncovered_ticks * 1000, hz)

                # sync窓内訳5区間の必須包含検査・重複禁止・窓 - 内訳合計 = 未分類 の明示計算
                frame_sync_bd: dict[str, Fraction] = {"transform_sync": ts_ms}
                sync_bd_intervals: list[tuple[int, int]] = [(ts_b, ts_e)]
                sync_bd_sum_ticks = ts_e - ts_b
                if ts_b < sw_b or ts_e > sw_e:
                    violations.append(
                        {
                            "id": "SPAN_COVERAGE",
                            "detail": f"Step {step_id}: sync breakdown transform_sync [{ts_b},{ts_e}] outside sync_window [{sw_b},{sw_e}]",
                        }
                    )
                for bd_key, b_field, e_field in (
                    ("join_post", "sync_join_post_begin_tick", "sync_join_post_end_tick"),
                    ("memory_update", "sync_memory_begin_tick", "sync_memory_end_tick"),
                    ("sink_record", "sync_sink_record_begin_tick", "sync_sink_record_end_tick"),
                    ("binding_record", "sync_binding_record_begin_tick", "sync_binding_record_end_tick"),
                ):
                    bd_b = require_int(fr[b_field], f"frames[{idx}].{b_field}", allow_negative=False)
                    bd_e = require_int(fr[e_field], f"frames[{idx}].{e_field}", allow_negative=False)
                    if bd_e < bd_b:
                        raise ValueError(f"CLOCK: {bd_key} end_tick ({bd_e}) < begin_tick ({bd_b})")
                    if bd_b < sw_b or bd_e > sw_e:
                        violations.append(
                            {
                                "id": "SPAN_COVERAGE",
                                "detail": f"Step {step_id}: sync breakdown {bd_key} [{bd_b},{bd_e}] outside sync_window [{sw_b},{sw_e}]",
                            }
                        )
                    frame_sync_bd[bd_key] = Fraction((bd_e - bd_b) * 1000, hz)
                    sync_bd_intervals.append((bd_b, bd_e))
                    sync_bd_sum_ticks += bd_e - bd_b

                sync_bd_union_ticks = interval_union_ticks(sync_bd_intervals)
                if sync_bd_sum_ticks > sync_bd_union_ticks:
                    violations.append(
                        {
                            "id": "SPAN_COVERAGE",
                            "detail": f"Step {step_id}: sync breakdown intervals overlap (sum={sync_bd_sum_ticks} ticks > union={sync_bd_union_ticks} ticks)",
                        }
                    )
                sync_win_ticks = sw_e - sw_b
                sync_unclassified_ticks = sync_win_ticks - sync_bd_sum_ticks
                if sync_unclassified_ticks < 0:
                    violations.append(
                        {
                            "id": "SPAN_COVERAGE",
                            "detail": f"Step {step_id}: sync breakdown sum ({sync_bd_sum_ticks}) exceeds sync_window ({sync_win_ticks})",
                        }
                    )
                    sync_unclassified_ms = Fraction(0)
                else:
                    sync_unclassified_ms = Fraction(sync_unclassified_ticks * 1000, hz)
            except (KeyError, ValueError) as exc:
                violations.append({"id": "CLOCK", "detail": f"Step {step_id}: {exc}"})
                continue

            transform_sync_all_series.append(ts_ms)
            surface_post_all_series.append(surface_post_ms)
            pre_uncovered_all_series.append(pre_uncovered_ms)
            outer_uncovered_all_series.append(outer_uncovered_ms)
            destruction_all_series.append(dest_ms)
            sync_unclassified_all_series.append(sync_unclassified_ms)
            sync_unclassified_all_steps.append((step_id, sync_unclassified_ms))
            for bd_k, bd_v in frame_sync_bd.items():
                sync_bd_all[bd_k].append(bd_v)
                sync_bd_all_steps[bd_k].append((step_id, bd_v))
            if step_id < steady_start:
                pre_uncovered_cold_series.append(pre_uncovered_ms)
                outer_uncovered_cold_series.append(outer_uncovered_ms)
                sync_unclassified_cold_series.append(sync_unclassified_ms)
                sync_unclassified_cold_steps.append((step_id, sync_unclassified_ms))
                for bd_k, bd_v in frame_sync_bd.items():
                    sync_bd_cold_steps[bd_k].append((step_id, bd_v))
            elif steady_start <= step_id <= steady_end:
                transform_sync_steady_series.append(ts_ms)
                surface_post_steady_series.append(surface_post_ms)
                pre_uncovered_steady_series.append(pre_uncovered_ms)
                outer_uncovered_steady_series.append(outer_uncovered_ms)
                destruction_steady_series.append(dest_ms)
                sync_unclassified_steady_series.append(sync_unclassified_ms)
                sync_unclassified_steady_steps.append((step_id, sync_unclassified_ms))
                for bd_k, bd_v in frame_sync_bd.items():
                    sync_bd_steady[bd_k].append(bd_v)
                    sync_bd_steady_steps[bd_k].append((step_id, bd_v))
            else:
                pre_uncovered_tail_series.append(pre_uncovered_ms)
                outer_uncovered_tail_series.append(outer_uncovered_ms)
                sync_unclassified_tail_series.append(sync_unclassified_ms)
                sync_unclassified_tail_steps.append((step_id, sync_unclassified_ms))
                for bd_k, bd_v in frame_sync_bd.items():
                    sync_bd_tail_steps[bd_k].append((step_id, bd_v))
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
                all_step_series[k].append((step_id, val_ms))
                if step_id < steady_start:
                    cold_step_series[k].append((step_id, val_ms))
                elif steady_start <= step_id <= steady_end:
                    steady_series[k].append(val_ms)
                    steady_step_series[k].append((step_id, val_ms))
                else:
                    tail_step_series[k].append((step_id, val_ms))

    expected_steps = list(range(1, expected_total_frames + 1))
    if step_ids_seen != expected_steps:
        violations.append(
            {
                "id": "EVIDENCE",
                "detail": f"Step sequence invalid: len={len(step_ids_seen)}, unique={len(step_ids_set)}, expected 1..{expected_total_frames}",
            }
        )
    if len(steady_series["outer"]) != expected_steady:
        violations.append(
            {
                "id": "EVIDENCE",
                "detail": f"Steady frame count {len(steady_series['outer'])} != expected {expected_steady}",
            }
        )

    # 個体単位の同期対応検証 (自己申告 target_id_mismatch_count を使わず agent_id <-> expected_transform_id を全件照合)
    expected_bindings = raw.get("expected_sync_bindings")
    expected_map: dict[tuple[str, int], int] = {}
    expected_mode_counts = {"Ground": exp_g, "Surface": exp_s, "Air": exp_a}
    if not isinstance(expected_bindings, list) or not expected_bindings:
        violations.append({"id": "SYNC", "detail": "Missing expected_sync_bindings for per-entity sync verification"})
    else:
        seen_per_mode: dict[str, int] = {"Ground": 0, "Surface": 0, "Air": 0}
        for b_idx, row in enumerate(expected_bindings):
            mode = str(row.get("mode", ""))
            aid = require_int(row.get("agent_id", -1), f"expected_sync_bindings[{b_idx}].agent_id")
            etid = require_int(row.get("expected_transform_id", 0), f"expected_sync_bindings[{b_idx}].expected_transform_id", allow_negative=True)
            key = (mode, aid)
            if key in expected_map:
                violations.append({"id": "SYNC", "detail": f"Duplicate expected_sync_binding for {key}"})
                break
            expected_map[key] = etid
            if mode in seen_per_mode:
                seen_per_mode[mode] += 1
        if seen_per_mode != expected_mode_counts:
            violations.append(
                {"id": "SYNC", "detail": f"expected_sync_bindings counts {seen_per_mode} != config {expected_mode_counts}"}
            )

    sync_facts = raw.get("sync_facts")
    if not isinstance(sync_facts, list) or not sync_facts:
        violations.append({"id": "SYNC", "detail": "Missing sync_facts"})
    else:
        modes_by_step: dict[int, set[str]] = {}
        sync_mismatch_found = False
        for idx, sf in enumerate(sync_facts):
            st_id = require_int(sf.get("step_id", 0), f"sync_facts[{idx}].step_id")
            mode = str(sf.get("mode", ""))
            modes_by_step.setdefault(st_id, set()).add(mode)
            aids = sf.get("agent_ids")
            tids = sf.get("actual_transform_ids")
            exp_cnt = expected_mode_counts.get(mode, -1)
            if not isinstance(aids, list) or not isinstance(tids, list):
                violations.append({"id": "SYNC", "detail": f"Step {st_id} mode {mode}: missing agent_ids or actual_transform_ids arrays"})
                sync_mismatch_found = True
                break
            if len(aids) != exp_cnt or len(tids) != exp_cnt:
                violations.append(
                    {"id": "SYNC", "detail": f"Step {st_id} mode {mode}: synced arrays len=({len(aids)},{len(tids)}) != expected {exp_cnt}"}
                )
                sync_mismatch_found = True
                break
            if expected_map:
                seen_aids_step: set[int] = set()
                for j in range(exp_cnt):
                    aid = require_int(aids[j], f"sync_facts[{idx}].agent_ids[{j}]")
                    tid = require_int(tids[j], f"sync_facts[{idx}].actual_transform_ids[{j}]", allow_negative=True)
                    if aid in seen_aids_step:
                        violations.append({"id": "SYNC", "detail": f"Step {st_id} mode {mode}: duplicate agent_id {aid}"})
                        sync_mismatch_found = True
                        break
                    seen_aids_step.add(aid)
                    exp_tid = expected_map.get((mode, aid))
                    if exp_tid is None or tid != exp_tid:
                        violations.append(
                            {
                                "id": "SYNC",
                                "detail": f"Step {st_id} mode {mode} agent {aid}: actual_transform_id={tid} != expected={exp_tid}",
                            }
                        )
                        sync_mismatch_found = True
                        break
            if sync_mismatch_found:
                break

        if not sync_mismatch_found:
            for st_id in sorted(step_ids_set):
                if modes_by_step.get(st_id, set()) != {"Ground", "Surface", "Air"}:
                    violations.append(
                        {
                            "id": "SYNC",
                            "detail": f"Step {st_id}: incomplete TransformSync modes {sorted(modes_by_step.get(st_id, set()))}",
                        }
                    )
                    break

    # 資源 (resource_facts: per-step list) と 目標順位・実消費 (consumption_facts: per-step list with goal_ranks / goal_consumptions) の独立検証
    res_facts = raw.get("resource_facts")
    if not isinstance(res_facts, list) or len(res_facts) != expected_total_frames:
        violations.append(
            {
                "id": "EVIDENCE",
                "detail": f"resource_facts must be a list of {expected_total_frames} step records (got {len(res_facts) if isinstance(res_facts, list) else type(res_facts).__name__})",
            }
        )
    else:
        for r_idx, rf in enumerate(res_facts):
            try:
                require_pos_int(rf.get("step_id", 0), f"resource_facts[{r_idx}].step_id")
                for rk in (
                    "shared_bytes",
                    "ground_bytes",
                    "surface_bytes",
                    "air_bytes",
                    "total_bytes",
                    "peak_total_bytes",
                    "ground_active_tiles",
                    "surface_active_chunks",
                    "ground_lru_evictions",
                    "surface_lru_evictions",
                ):
                    require_int(rf.get(rk, -1), f"resource_facts[{r_idx}].{rk}")
            except ValueError as exc:
                violations.append({"id": "EVIDENCE", "detail": str(exc)})
                break

    cons_facts = raw.get("consumption_facts")
    if not isinstance(cons_facts, list) or len(cons_facts) != expected_total_frames:
        violations.append(
            {
                "id": "EVIDENCE",
                "detail": f"consumption_facts must be a list of {expected_total_frames} step records (got {len(cons_facts) if isinstance(cons_facts, list) else type(cons_facts).__name__})",
            }
        )
    else:
        seen_goal_ids: set[int] = set()
        ranks_5_to_16_consumed: dict[int, int] = {}
        cons_err = False
        for c_idx, cf in enumerate(cons_facts):
            try:
                require_pos_int(cf.get("step_id", 0), f"consumption_facts[{c_idx}].step_id")
                require_int(cf.get("active_goal_count", -1), f"consumption_facts[{c_idx}].active_goal_count")
                gr_list = cf.get("goal_ranks")
                gc_list = cf.get("goal_consumptions")
                if not isinstance(gr_list, list) or not isinstance(gc_list, list):
                    violations.append({"id": "GOAL_CONSUMPTION", "detail": f"consumption_facts[{c_idx}] missing goal_ranks or goal_consumptions"})
                    cons_err = True
                    break
                for g_idx, gr in enumerate(gr_list):
                    gid = require_pos_int(gr.get("goal_id", 0), f"consumption_facts[{c_idx}].goal_ranks[{g_idx}].goal_id")
                    rk = require_pos_int(gr.get("rank", 0), f"consumption_facts[{c_idx}].goal_ranks[{g_idx}].rank")
                    if rk > 16:
                        violations.append({"id": "GOAL_CONSUMPTION", "detail": f"Step {c_idx+1} goal_rank {rk} > 16"})
                        cons_err = True
                        break
                    seen_goal_ids.add(gid)
                for gc_i, gcr in enumerate(gc_list):
                    egid = require_pos_int(gcr.get("effective_goal_id", 0), f"consumption_facts[{c_idx}].goal_consumptions[{gc_i}].effective_goal_id")
                    rk = require_pos_int(gcr.get("goal_rank", 0), f"consumption_facts[{c_idx}].goal_consumptions[{gc_i}].goal_rank")
                    cnt = require_int(gcr.get("consuming_agent_count", -1), f"consumption_facts[{c_idx}].goal_consumptions[{gc_i}].consuming_agent_count")
                    if rk > 16:
                        violations.append({"id": "GOAL_CONSUMPTION", "detail": f"Step {c_idx+1} consumption rank {rk} > 16"})
                        cons_err = True
                        break
                    if 5 <= rk <= 16:
                        ranks_5_to_16_consumed[rk] = ranks_5_to_16_consumed.get(rk, 0) + cnt
                    seen_goal_ids.add(egid)
            except ValueError as exc:
                violations.append({"id": "GOAL_CONSUMPTION", "detail": str(exc)})
                cons_err = True
            if cons_err:
                break
        if not cons_err and len(seen_goal_ids) < exp_goals:
            violations.append(
                {
                    "id": "GOAL_CONSUMPTION",
                    "detail": f"Observed distinct goal_ids {len(seen_goal_ids)} < config goal_count {exp_goals}",
                }
            )

    # 要約との独立再計算照合 (steady 300 p50/p95 vs all 421 max を明示分離し、三窓maxとstepを併記)
    reported = raw.get("reported_summary_ticks")
    recomputed: dict[str, dict[str, Any]] = {}
    scale_key = "scale_3000" if (exp_g + exp_s + exp_a) >= 3000 else "scale_1000"
    gates = config["cpu_gates_ms"][scale_key]

    for k in metrics_keys:
        if not steady_series[k] or not all_series[k]:
            violations.append({"id": "EVIDENCE", "detail": f"Missing steady or all series for {k}"})
            continue
        p50 = percentile_ceil_1indexed(steady_series[k], 50, 100)
        p95 = percentile_ceil_1indexed(steady_series[k], 95, 100)
        cold_mx, cold_mx_step = _max_with_step(cold_step_series[k])
        steady_mx, steady_mx_step = _max_with_step(steady_step_series[k])
        tail_mx, tail_mx_step = _max_with_step(tail_step_series[k])
        mx, mx_step = _max_with_step(all_step_series[k])
        win_labels = _window_labels(
            steady_start,
            steady_end,
            expected_total_frames,
            len(cold_step_series[k]),
            len(steady_step_series[k]),
            len(tail_step_series[k]),
            len(all_step_series[k]),
        )
        recomputed[k] = {
            **win_labels,
            "p50_ms": fraction_to_float_str(p50, 4),
            "p95_ms": fraction_to_float_str(p95, 4),
            "cold_max_ms": fraction_to_float_str(cold_mx, 4),
            "cold_max_step": cold_mx_step,
            "steady_max_ms": fraction_to_float_str(steady_mx, 4),
            "steady_max_step": steady_mx_step,
            "tail_max_ms": fraction_to_float_str(tail_mx, 4),
            "tail_max_step": tail_mx_step,
            "max_ms": fraction_to_float_str(mx, 4),
            "max_step": mx_step,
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

    if transform_sync_steady_series and transform_sync_all_series:
        recomputed["transform_sync"] = {
            "steady_window": f"{steady_start}..{steady_end} (N={len(transform_sync_steady_series)})",
            "max_window": f"1..{len(transform_sync_all_series)} (N={len(transform_sync_all_series)})",
            "p50_ms": fraction_to_float_str(percentile_ceil_1indexed(transform_sync_steady_series, 50, 100), 4),
            "p95_ms": fraction_to_float_str(percentile_ceil_1indexed(transform_sync_steady_series, 95, 100), 4),
            "max_ms": fraction_to_float_str(max(transform_sync_all_series), 4),
        }

    if destruction_steady_series and destruction_all_series:
        recomputed["destruction"] = {
            "steady_window": f"{steady_start}..{steady_end} (N={len(destruction_steady_series)})",
            "max_window": f"1..{len(destruction_all_series)} (N={len(destruction_all_series)})",
            "p50_ms": fraction_to_float_str(percentile_ceil_1indexed(destruction_steady_series, 50, 100), 4),
            "p95_ms": fraction_to_float_str(percentile_ceil_1indexed(destruction_steady_series, 95, 100), 4),
            "max_ms": fraction_to_float_str(max(destruction_all_series), 4),
        }

    if surface_post_steady_series and surface_post_all_series:
        recomputed["surface_post"] = {
            "steady_window": f"{steady_start}..{steady_end} (N={len(surface_post_steady_series)})",
            "max_window": f"1..{len(surface_post_all_series)} (N={len(surface_post_all_series)})",
            "p50_ms": fraction_to_float_str(percentile_ceil_1indexed(surface_post_steady_series, 50, 100), 4),
            "p95_ms": fraction_to_float_str(percentile_ceil_1indexed(surface_post_steady_series, 95, 100), 4),
            "max_ms": fraction_to_float_str(max(surface_post_all_series), 4),
        }

    sync_bd_report: dict[str, Any] = {}
    for bd_k in sync_breakdown_keys:
        if sync_bd_steady[bd_k] and sync_bd_all[bd_k]:
            bd_cold_mx, bd_cold_step = _max_with_step(sync_bd_cold_steps[bd_k])
            bd_steady_mx, bd_steady_step = _max_with_step(sync_bd_steady_steps[bd_k])
            bd_tail_mx, bd_tail_step = _max_with_step(sync_bd_tail_steps[bd_k])
            bd_all_mx, bd_all_step = _max_with_step(sync_bd_all_steps[bd_k])
            bd_win_labels = _window_labels(
                steady_start,
                steady_end,
                expected_total_frames,
                len(sync_bd_cold_steps[bd_k]),
                len(sync_bd_steady_steps[bd_k]),
                len(sync_bd_tail_steps[bd_k]),
                len(sync_bd_all_steps[bd_k]),
            )
            sync_bd_report[bd_k] = {
                **bd_win_labels,
                "p50_ms": fraction_to_float_str(percentile_ceil_1indexed(sync_bd_steady[bd_k], 50, 100), 4),
                "p95_ms": fraction_to_float_str(percentile_ceil_1indexed(sync_bd_steady[bd_k], 95, 100), 4),
                "cold_max_ms": fraction_to_float_str(bd_cold_mx, 4),
                "cold_max_step": bd_cold_step,
                "steady_max_ms": fraction_to_float_str(bd_steady_mx, 4),
                "steady_max_step": bd_steady_step,
                "tail_max_ms": fraction_to_float_str(bd_tail_mx, 4),
                "tail_max_step": bd_tail_step,
                "max_ms": fraction_to_float_str(bd_all_mx, 4),
                "max_step": bd_all_step,
            }
    if sync_unclassified_steady_series and sync_unclassified_all_series:
        su_p50 = percentile_ceil_1indexed(sync_unclassified_steady_series, 50, 100)
        su_p95 = percentile_ceil_1indexed(sync_unclassified_steady_series, 95, 100)
        su_cold_max, su_cold_step = _max_with_step(sync_unclassified_cold_steps)
        su_steady_max, su_steady_step = _max_with_step(sync_unclassified_steady_steps)
        su_tail_max, su_tail_step = _max_with_step(sync_unclassified_tail_steps)
        su_max, su_max_step = _max_with_step(sync_unclassified_all_steps)
        su_win_labels = _window_labels(
            steady_start,
            steady_end,
            expected_total_frames,
            len(sync_unclassified_cold_steps),
            len(sync_unclassified_steady_steps),
            len(sync_unclassified_tail_steps),
            len(sync_unclassified_all_steps),
        )
        su_obj = {
            "definition": "sync_window_ticks - sum(join_post, memory_update, sink_record, transform_sync, binding_record)",
            **su_win_labels,
            "p50_ms": fraction_to_float_str(su_p50, 4),
            "p95_ms": fraction_to_float_str(su_p95, 4),
            "cold_max_ms": fraction_to_float_str(su_cold_max, 4),
            "cold_max_step": su_cold_step,
            "steady_max_ms": fraction_to_float_str(su_steady_max, 4),
            "steady_max_step": su_steady_step,
            "tail_max_ms": fraction_to_float_str(su_tail_max, 4),
            "tail_max_step": su_tail_step,
            "max_ms": fraction_to_float_str(su_max, 4),
            "max_step": su_max_step,
        }
        sync_bd_report["unclassified"] = su_obj
        recomputed["sync_unclassified"] = su_obj
        # sync窓内側の未分類 (窓 - 内訳合計) を全フレーム (冷間/定常/tail) で判定
        if (
            su_p50 > Fraction(2, 100)
            or su_p95 > Fraction(5, 100)
            or su_cold_max > Fraction(25, 100)
            or su_steady_max > Fraction(15, 100)
            or su_tail_max > Fraction(15, 100)
        ):
            violations.append(
                {
                    "id": "SPAN_COVERAGE",
                    "detail": (
                        f"Unclassified gap inside sync window (window - breakdown_sum): "
                        f"p50={float(su_p50):.4f} ms, p95={float(su_p95):.4f} ms, "
                        f"cold_max={float(su_cold_max):.4f} ms, steady_max={float(su_steady_max):.4f} ms, "
                        f"tail_max={float(su_tail_max):.4f} ms"
                    ),
                }
            )
    if sync_bd_report:
        recomputed["sync_breakdown"] = sync_bd_report

    if pre_uncovered_steady_series and pre_uncovered_all_series:
        pre_unc_p50 = percentile_ceil_1indexed(pre_uncovered_steady_series, 50, 100)
        pre_unc_p95 = percentile_ceil_1indexed(pre_uncovered_steady_series, 95, 100)
        pre_unc_cold_max = max(pre_uncovered_cold_series) if pre_uncovered_cold_series else Fraction(0)
        pre_unc_steady_max = max(pre_uncovered_steady_series)
        pre_unc_tail_max = max(pre_uncovered_tail_series) if pre_uncovered_tail_series else Fraction(0)
        pre_unc_max = max(pre_uncovered_all_series)
        recomputed["pre_uncovered"] = {
            "steady_window": f"{steady_start}..{steady_end} (N={len(pre_uncovered_steady_series)})",
            "p50_ms": fraction_to_float_str(pre_unc_p50, 4),
            "p95_ms": fraction_to_float_str(pre_unc_p95, 4),
            "cold_max_ms": fraction_to_float_str(pre_unc_cold_max, 4),
            "steady_max_ms": fraction_to_float_str(pre_unc_steady_max, 4),
            "tail_max_ms": fraction_to_float_str(pre_unc_tail_max, 4),
            "max_ms": fraction_to_float_str(pre_unc_max, 4),
        }
        # 前段スパン被覆欠け検査: 全フレーム (冷間/定常/tail) で未被覆ギャップを判定
        if (
            pre_unc_p50 > Fraction(2, 100)
            or pre_unc_p95 > Fraction(5, 100)
            or pre_unc_cold_max > Fraction(25, 100)
            or pre_unc_steady_max > Fraction(15, 100)
            or pre_unc_tail_max > Fraction(15, 100)
        ):
            violations.append(
                {
                    "id": "SPAN_COVERAGE",
                    "detail": (
                        f"Uncovered pre-step gap between shared/destruction and mode spans: "
                        f"p50={float(pre_unc_p50):.4f} ms, p95={float(pre_unc_p95):.4f} ms, "
                        f"cold_max={float(pre_unc_cold_max):.4f} ms, steady_max={float(pre_unc_steady_max):.4f} ms, "
                        f"tail_max={float(pre_unc_tail_max):.4f} ms"
                    ),
                }
            )

    if outer_uncovered_steady_series and outer_uncovered_all_series:
        out_unc_p50 = percentile_ceil_1indexed(outer_uncovered_steady_series, 50, 100)
        out_unc_p95 = percentile_ceil_1indexed(outer_uncovered_steady_series, 95, 100)
        out_unc_cold_max = max(outer_uncovered_cold_series) if outer_uncovered_cold_series else Fraction(0)
        out_unc_steady_max = max(outer_uncovered_steady_series)
        out_unc_tail_max = max(outer_uncovered_tail_series) if outer_uncovered_tail_series else Fraction(0)
        out_unc_max = max(outer_uncovered_all_series)
        recomputed["outer_uncovered"] = {
            "steady_window": f"{steady_start}..{steady_end} (N={len(outer_uncovered_steady_series)})",
            "p50_ms": fraction_to_float_str(out_unc_p50, 4),
            "p95_ms": fraction_to_float_str(out_unc_p95, 4),
            "cold_max_ms": fraction_to_float_str(out_unc_cold_max, 4),
            "steady_max_ms": fraction_to_float_str(out_unc_steady_max, 4),
            "tail_max_ms": fraction_to_float_str(out_unc_tail_max, 4),
            "max_ms": fraction_to_float_str(out_unc_max, 4),
        }
        # outer内完全被覆検査: 全フレーム (冷間/定常/tail) で未被覆区間を判定 (14/300や冷間全枠の素通りを防止)
        if (
            out_unc_p50 > Fraction(2, 100)
            or out_unc_p95 > Fraction(5, 100)
            or out_unc_cold_max > Fraction(25, 100)
            or out_unc_steady_max > Fraction(15, 100)
            or out_unc_tail_max > Fraction(15, 100)
        ):
            violations.append(
                {
                    "id": "SPAN_COVERAGE",
                    "detail": (
                        f"Uncovered gap inside outer span (union of shared/destruction/modes/sync): "
                        f"p50={float(out_unc_p50):.4f} ms, p95={float(out_unc_p95):.4f} ms, "
                        f"cold_max={float(out_unc_cold_max):.4f} ms, steady_max={float(out_unc_steady_max):.4f} ms, "
                        f"tail_max={float(out_unc_tail_max):.4f} ms"
                    ),
                }
            )

    # 実Jobの三重並列重なりチェック (スピンJob・キュー待ち開始/終了プローブを拒否)
    job_spans = (
        pb_raw.get("job_samples", [])
        if isinstance(pb_raw, dict) and "job_samples" in pb_raw
        else raw.get("job_samples", raw.get("mode_spans", []))
    )
    overlap = check_real_job_triple_overlap(job_spans, main_thread_id=raw.get("main_thread_id"))
    if (
        overlap["forbidden_spin_job_spans"] > 0
        or overlap["queue_wait_probe_spans"] > 0
        or overlap["invalid_job_name_spans"] > 0
    ):
        violations.append({"id": "OVERLAP", "detail": f"Forbidden spin/queue-wait/non-real job spans: {overlap}"})
    if overlap["cross_mode_triple_overlap_frames"] == 0:
        violations.append(
            {
                "id": "PARALLEL_MISSING",
                "detail": f"0/{len(frames)} steps had 3-distinct-worker real crowd job overlap (overlap={overlap})",
            }
        )

    # Path-C / Path-B GC チェック (自己申告 valid/wrapped に頼らず件数と容量・因果証拠で独立判定)
    path_c_frames = raw.get("path_c_frames", [])
    path_c_cap = raw.get("path_c_capacity")
    if isinstance(path_c_frames, list) and len(path_c_frames) < len(frames):
        violations.append(
            {
                "id": "GC_INCOMPLETE",
                "detail": f"Path-C frame count {len(path_c_frames)} < benchmark frames {len(frames)}",
            }
        )

    gc_summary: dict[str, Any]
    if isinstance(pb_raw, dict) and isinstance(pb_raw.get("events"), list):
        pb_events = pb_raw["events"]
        pb_markers = pb_raw.get("markers", []) if isinstance(pb_raw.get("markers"), list) else []
        pb_jobs = pb_raw.get("job_samples", []) if isinstance(pb_raw.get("job_samples"), list) else []

        c_by_frame: dict[int, tuple[int, int]] = {}
        c_total_bytes = 0
        c_total_count = 0
        for idx_c, r in enumerate(path_c_frames):
            if not isinstance(r, dict):
                continue
            fr_c = require_int(r.get("frame", idx_c), f"path_c_frames[{idx_c}].frame")
            cb = require_int(r.get("bytes", 0), f"path_c_frames[{idx_c}].bytes")
            cc = require_int(r.get("count", 0), f"path_c_frames[{idx_c}].count")
            c_by_frame[fr_c] = (cb, cc)
            c_total_bytes += cb
            c_total_count += cc

        b_by_frame: dict[int, list[int]] = {}
        b_total_bytes = 0
        b_total_count = 0
        b_target_bytes = 0
        b_target_count = 0
        b_bg_bytes = 0
        b_bg_count = 0
        b_unknown_bytes = 0
        b_unknown_count = 0
        boundary_unproven_bytes = 0
        boundary_unproven_count = 0
        target_samples: list[dict[str, Any]] = []
        unknown_samples: list[dict[str, Any]] = []

        all_pf = sorted(
            set(c_by_frame.keys())
            | {int(ev.get("frame", 0)) for ev in pb_events if isinstance(ev, dict)}
            | {int(m.get("frame", 0)) for m in pb_markers if isinstance(m, dict)}
        )
        boundary_frames: set[int] = {all_pf[0], all_pf[-1]} if len(all_pf) >= 3 else set()

        # 境界フレームへの群衆マーカー・実群衆Job混入を拒否
        if boundary_frames:
            b_crowd_markers = [
                m
                for m in pb_markers
                if int(m.get("frame", -1)) in boundary_frames
                and any(str(m.get("name", "")).startswith(pfx) for pfx in TARGET_MARKER_PREFIXES)
            ]
            if b_crowd_markers:
                violations.append(
                    {
                        "id": "BOUNDARY_CONTAMINATION",
                        "detail": (
                            f"B boundary frame {b_crowd_markers[0].get('frame')} contains crowd marker "
                            f"{b_crowd_markers[0].get('name')!r} (count={len(b_crowd_markers)})"
                        ),
                    }
                )
            b_real_jobs = [
                j
                for j in pb_jobs
                if int(j.get("frame", -1)) in boundary_frames
                and _classify_real_crowd_job_mode(str(j.get("name", j.get("job_name", "")) or "")) is not None
            ]
            if b_real_jobs:
                violations.append(
                    {
                        "id": "BOUNDARY_CONTAMINATION",
                        "detail": (
                            f"B boundary frame {b_real_jobs[0].get('frame')} contains real crowd job "
                            f"{b_real_jobs[0].get('name')!r} (count={len(b_real_jobs)})"
                        ),
                    }
                )

        for ev in pb_events:
            ev_fr = int(ev.get("frame", -1))
            ev_b = int(ev.get("bytes", 0))
            b_by_frame.setdefault(ev_fr, [0, 0])
            b_by_frame[ev_fr][0] += ev_b
            b_by_frame[ev_fr][1] += 1
            b_total_bytes += ev_b
            b_total_count += 1
            attr, reason = classify_pathb_event(ev)
            if attr in ("target_main", "target_job"):
                b_target_bytes += ev_b
                b_target_count += 1
                if ev_fr in boundary_frames:
                    violations.append(
                        {
                            "id": "BOUNDARY_CONTAMINATION",
                            "detail": f"B boundary frame {ev_fr} contains target allocation {ev_b} B",
                        }
                    )
                if len(target_samples) < 10:
                    target_samples.append(
                        {
                            "frame": ev_fr,
                            "bytes": ev_b,
                            "active_marker": ev.get("active_marker", ""),
                            "parent_chain": ev.get("parent_chain", ""),
                            "callstack": ev.get("callstack", [])[:6],
                        }
                    )
            elif attr == "background_proven":
                b_bg_bytes += ev_b
                b_bg_count += 1
            else:
                if ev_fr in boundary_frames:
                    boundary_unproven_bytes += ev_b
                    boundary_unproven_count += 1
                else:
                    b_unknown_bytes += ev_b
                    b_unknown_count += 1
                    if len(unknown_samples) < 10:
                        unknown_samples.append(
                            {
                                "frame": ev_fr,
                                "bytes": ev_b,
                                "thread_name": ev.get("thread_name", ""),
                                "parent_chain": ev.get("parent_chain", ""),
                                "callstack": ev.get("callstack", [])[:6],
                                "reason": reason,
                            }
                        )

        # Path-B vs Path-C フレーム別突合 (境界差分は記録、内点不一致は GC_INCOMPLETE)
        interior_bc_mismatch_frames = 0
        interior_bc_mismatch_samples: list[dict[str, Any]] = []
        boundary_bc_diffs: list[dict[str, Any]] = []
        for fr_k in all_pf:
            cb, cc = c_by_frame.get(fr_k, (0, 0))
            bb, bc = b_by_frame.get(fr_k, [0, 0])
            if (cb, cc) != (bb, bc):
                diff_row = {
                    "frame": fr_k,
                    "path_c_bytes": cb,
                    "path_c_count": cc,
                    "path_b_bytes": bb,
                    "path_b_count": bc,
                    "diff_bytes": bb - cb,
                    "diff_count": bc - cc,
                }
                if fr_k in boundary_frames:
                    boundary_bc_diffs.append(diff_row)
                else:
                    interior_bc_mismatch_frames += 1
                    if len(interior_bc_mismatch_samples) < 10:
                        interior_bc_mismatch_samples.append(diff_row)

        if interior_bc_mismatch_frames > 0:
            violations.append(
                {
                    "id": "GC_INCOMPLETE",
                    "detail": (
                        f"B Path-B vs Path-C interior mismatch on {interior_bc_mismatch_frames} frame(s); "
                        f"first={interior_bc_mismatch_samples[0]}"
                    ),
                }
            )

        if b_target_bytes > 0 or b_target_count > 0:
            violations.append(
                {
                    "id": "GC_TARGET",
                    "detail": f"Path-B target GC non-zero: {b_target_bytes} B ({b_target_count} allocs)",
                }
            )
        if b_unknown_bytes > 0 or b_unknown_count > 0:
            violations.append(
                {
                    "id": "GC_UNKNOWN",
                    "detail": f"Path-B unattributed GC: {b_unknown_bytes} B ({b_unknown_count} allocs)",
                }
            )
        gc_summary = {
            "c_total_bytes": c_total_bytes,
            "c_total_count": c_total_count,
            "b_total_bytes": b_total_bytes,
            "b_total_count": b_total_count,
            "total_bc_diff_bytes": b_total_bytes - c_total_bytes,
            "total_bc_diff_count": b_total_count - c_total_count,
            "path_b_total_events": len(pb_events),
            "target_bytes": b_target_bytes,
            "target_count": b_target_count,
            "background_proven_bytes": b_bg_bytes,
            "background_proven_count": b_bg_count,
            "unknown_bytes": b_unknown_bytes,
            "unknown_count": b_unknown_count,
            "boundary_frames": sorted(boundary_frames),
            "boundary_unproven_bytes": boundary_unproven_bytes,
            "boundary_unproven_count": boundary_unproven_count,
            "boundary_bc_diffs": boundary_bc_diffs,
            "interior_bc_mismatch_frames": interior_bc_mismatch_frames,
            "interior_bc_mismatch_samples": interior_bc_mismatch_samples,
            "target_samples": target_samples,
            "unknown_samples": unknown_samples,
        }
    else:
        gc_res = evaluate_gc_bc(
            path_c_frames,
            raw.get("path_b_events"),
            require_b=bool(case_cfg.get("require_profiler_b", False)),
            allow_target_gc=False,
            c_capacity=int(path_c_cap) if isinstance(path_c_cap, int) and path_c_cap > 0 else None,
        )
        violations.extend(gc_res["violations"])
        gc_summary = {
            "c_total_bytes": gc_res.get("c_total_bytes", 0),
            "c_total_count": gc_res.get("c_total_count", 0),
            "target_bytes": gc_res.get("target_bytes", 0),
            "unknown_bytes": gc_res.get("unknown_bytes", 0),
        }

    return {
        "case_id": case_id,
        "passed": len(violations) == 0,
        "hz": hz,
        "frame_count": len(frames),
        "steady_count": len(steady_series["outer"]),
        "recomputed_ms": recomputed,
        "overlap": overlap,
        "gc": gc_summary,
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
    """HのPath-B + Path-C + マーカー実在・一意性 + 不明0 + 全返値から独立判定する。"""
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

    # raw_profile_sha256 照合
    h_sha = str(h_raw.get("raw_profile_sha256", ""))
    pb_sha = str(pb_raw.get("raw_profile_sha256", ""))
    if not SHA64_RE.match(h_sha) or not SHA64_RE.match(pb_sha) or h_sha != pb_sha:
        violations.append(
            {"id": "EVIDENCE", "detail": f"H raw_profile_sha256 invalid or mismatch: h={h_sha!r} vs pb={pb_sha!r}"}
        )

    # Path-C 必須
    path_c_samples = h_raw.get("path_c_samples")
    if not isinstance(path_c_samples, list) or not path_c_samples:
        violations.append({"id": "GC_INCOMPLETE", "detail": "H missing Path-C path_c_samples"})
        path_c_samples = []

    gc_gates = config["gc_gates"]
    required_markers = ("HpaStar.EmptySolve", "HpaStar.Solve20", "HpaStar.EmptyChannel", "HpaStar.Channel1000")

    markers: list[dict[str, Any]] = pb_raw.get("markers", [])
    events: list[dict[str, Any]] = pb_raw.get("events", [])
    marker_counts: dict[str, int] = {m: 0 for m in required_markers}
    for mk in markers:
        name = str(mk.get("name", ""))
        if name in marker_counts:
            marker_counts[name] += 1

    for m, cnt in marker_counts.items():
        if cnt != 1:
            violations.append(
                {
                    "id": "GC_INCOMPLETE",
                    "detail": f"H required Path-B marker {m!r} count={cnt} (must be exactly 1)",
                }
            )

    # 接続と切断の境界2フレームを実マーカーと実記録から導出 (フレーム番号を硬書きしない)
    c_by_frame: dict[int, tuple[int, int]] = {}
    for s in path_c_samples:
        pidx = require_int(s["sample_index"], "h.path_c_samples.sample_index")
        cb = require_int(s["bytes"], "h.path_c_samples.bytes")
        cc = require_int(s["count"], "h.path_c_samples.count")
        c_by_frame[pidx] = (cb, cc)

    b_by_frame: dict[int, list[int]] = {}
    classified_events: list[tuple[dict[str, Any], str, str]] = []
    marker_bytes: dict[str, int] = {m: 0 for m in required_markers}
    marker_allocs: dict[str, int] = {m: 0 for m in required_markers}

    for idx, ev in enumerate(events):
        fr = require_int(ev.get("frame", -1), f"h_pathb.events[{idx}].frame")
        ev_b = require_int(ev.get("bytes", 0), f"h_pathb.events[{idx}].bytes")
        b_by_frame.setdefault(fr, [0, 0])
        b_by_frame[fr][0] += ev_b
        b_by_frame[fr][1] += 1

        attr, reason = classify_pathb_event(ev)
        classified_events.append((ev, attr, reason))

        chain = str(ev.get("parent_chain", ""))
        for m in required_markers:
            if m in chain:
                marker_bytes[m] += ev_b
                marker_allocs[m] += 1
                break

    marker_frames_all = [require_int(m.get("frame", 0), "h.markers.frame") for m in markers]
    all_frames = sorted(set(c_by_frame.keys()) | set(b_by_frame.keys()) | set(marker_frames_all))
    min_fr = all_frames[0] if all_frames else 0
    max_fr = all_frames[-1] if all_frames else 0
    boundary_set: set[int] = set()
    if len(all_frames) < 3:
        violations.append(
            {
                "id": "GC_INCOMPLETE",
                "detail": f"H requires >= 3 recorded frames (connect + interior + disconnect), got {len(all_frames)}",
            }
        )
    else:
        boundary_set = {min_fr, max_fr}

    # 境界フレームへの H / Crowd マーカー侵入を拒否
    boundary_target_markers = [
        m
        for m in markers
        if int(m.get("frame", -1)) in boundary_set
        and any(str(m.get("name", "")).startswith(pfx) for pfx in TARGET_MARKER_PREFIXES)
    ]
    if boundary_target_markers:
        sample_m = boundary_target_markers[0]
        violations.append(
            {
                "id": "BOUNDARY_CONTAMINATION",
                "detail": f"H marker {sample_m.get('name')!r} overlapped boundary frame {sample_m.get('frame')} (count={len(boundary_target_markers)})",
            }
        )

    interior_unknown_count = 0
    interior_unknown_bytes = 0
    boundary_unproven_count = 0
    boundary_unproven_bytes = 0
    boundary_target_count = 0
    boundary_target_bytes = 0

    for ev, attr, _ in classified_events:
        fr = int(ev["frame"])
        ev_b = int(ev["bytes"])
        if fr in boundary_set:
            if attr in ("target_main", "target_job"):
                boundary_target_count += 1
                boundary_target_bytes += ev_b
            elif attr != "background_proven":
                boundary_unproven_count += 1
                boundary_unproven_bytes += ev_b
        else:
            if attr == "unknown":
                interior_unknown_count += 1
                interior_unknown_bytes += ev_b

    if boundary_target_count > 0:
        violations.append(
            {
                "id": "BOUNDARY_CONTAMINATION",
                "detail": f"H boundary frames contain {boundary_target_count} target allocations ({boundary_target_bytes} B)",
            }
        )

    if interior_unknown_count > 0:
        sample_u = next(
            (
                f"frame={e.get('frame')} bytes={e.get('bytes')} pc={e.get('parent_chain', '')!r}"
                for e, a, _ in classified_events
                if int(e["frame"]) not in boundary_set and a == "unknown"
            ),
            "",
        )
        violations.append(
            {
                "id": "GC_UNKNOWN",
                "detail": f"H Path-B has {interior_unknown_count} unknown events ({interior_unknown_bytes} B) on interior frames; sample={sample_u}",
            }
        )

    interior_bc_mismatch_frames = 0
    if path_c_samples:
        for fr in all_frames:
            if fr in boundary_set:
                continue
            cb, cc = c_by_frame.get(fr, (0, 0))
            bb, bc = b_by_frame.get(fr, [0, 0])
            if cb != bb or cc != bc:
                interior_bc_mismatch_frames += 1
                if interior_bc_mismatch_frames <= 5:
                    violations.append(
                        {"id": "GC_INCOMPLETE", "detail": f"H interior Path-B/C mismatch at frame {fr}: C=({cb}B,{cc}) vs B=({bb}B,{bc})"}
                    )

    boundary_summary: dict[str, Any] | None = None
    if boundary_set:
        boundary_summary = {
            "connect": _build_boundary_frame_record(min_fr, c_by_frame, classified_events),
            "disconnect": _build_boundary_frame_record(max_fr, c_by_frame, classified_events),
            "boundary_target_markers": len(boundary_target_markers),
            "boundary_target_events": boundary_target_count,
            "boundary_target_bytes": boundary_target_bytes,
        }

    if marker_bytes["HpaStar.EmptySolve"] != 0 or marker_allocs["HpaStar.EmptySolve"] != 0:
        violations.append(
            {"id": "GC_TARGET", "detail": f"H EmptySolve control allocated {marker_bytes['HpaStar.EmptySolve']} B"}
        )
    if marker_bytes["HpaStar.EmptyChannel"] != 0 or marker_allocs["HpaStar.EmptyChannel"] != 0:
        violations.append(
            {"id": "GC_TARGET", "detail": f"H EmptyChannel control allocated {marker_bytes['HpaStar.EmptyChannel']} B"}
        )

    solve_b = marker_bytes["HpaStar.Solve20"]
    ch_b = marker_bytes["HpaStar.Channel1000"]
    lim_solve = Fraction(int(gc_gates["h_solve_20_max_bytes"]["num"]), int(gc_gates["h_solve_20_max_bytes"]["den"]))
    lim_ch = Fraction(int(gc_gates["h_channel_1000_max_bytes"]["num"]), int(gc_gates["h_channel_1000_max_bytes"]["den"]))
    if not compare_rational(Fraction(solve_b, 1), gc_gates["h_solve_20_max_bytes"]["op"], lim_solve):
        violations.append({"id": "GC_TARGET", "detail": f"H Solve 20 calls {solve_b} B >= {lim_solve}"})
    if not compare_rational(Fraction(ch_b, 1), gc_gates["h_channel_1000_max_bytes"]["op"], lim_ch):
        violations.append({"id": "GC_TARGET", "detail": f"H TryFindChannel 1000 calls {ch_b} B >= {lim_ch}"})

    # 全返値配列の独立検証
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
        "recorded_window": [min_fr, max_fr],
        "boundary_frames": [min_fr, max_fr] if boundary_set else [],
        "interior_window": [min_fr + 1, max_fr - 1] if boundary_set else [],
        "interior_unknown_events": interior_unknown_count,
        "interior_unknown_bytes": interior_unknown_bytes,
        "boundary_unproven_events": boundary_unproven_count,
        "boundary_unproven_bytes": boundary_unproven_bytes,
        "interior_bc_mismatch_frames": interior_bc_mismatch_frames,
        "boundary_summary": boundary_summary,
        "empty_solve_bytes": marker_bytes["HpaStar.EmptySolve"],
        "empty_channel_bytes": marker_bytes["HpaStar.EmptyChannel"],
        "solve_20_bytes": solve_b,
        "channel_1000_bytes": ch_b,
        "solve_returns_count": len(solve_returns) if isinstance(solve_returns, list) else 0,
        "channel_returns_count": len(channel_returns) if isinstance(channel_returns, list) else 0,
        "legacy_quarantine": config["legacy_quarantine"]["h_try_find_channel_bytes_per_call"],
        "violations": violations,
    }


def evaluate_sync_control(
    raw: dict[str, Any],
    *,
    config: dict[str, Any] | None = None,
    expected_ticket: dict[str, Any] | None = None,
    expected_case_id: str | None = None,
) -> dict[str, Any]:
    """方式別分離試行による sync 対照の生 tick 列を独立再計算し、identity・窓実測・枠ごと合算を検証する。"""
    violations: list[dict[str, Any]] = []
    raw_case_id = str(raw.get("case_id", ""))
    target_case_id = (
        expected_case_id
        if expected_case_id is not None
        else (
            str(expected_ticket["case_id"])
            if expected_ticket is not None and expected_ticket.get("case_id")
            else (raw_case_id or "SYNC_WRITEBACK_CONTROL_1000")
        )
    )
    if expected_case_id is not None and raw_case_id != expected_case_id:
        violations.append(
            {
                "id": "EVIDENCE",
                "detail": f"sync_control.case_id={raw_case_id!r} != expected ticket case_id {expected_case_id!r}",
            }
        )
    case_id = target_case_id
    violations.extend(
        validate_identity(
            raw.get("identity"),
            case_id,
            expected_ticket=expected_ticket,
            expected_case_id=target_case_id,
        )
    )
    violations.extend(validate_environment(raw.get("environment"), case_id))

    cfg = config if config is not None else load_strict_json(Path(__file__).with_name("crowd-gates-config.json"))
    case_cfg = _lookup_case_config(cfg, case_id)
    win_name = str(case_cfg.get("window", "standard_or_mutation")) if case_cfg is not None else "standard_or_mutation"
    win = cfg["windows"][win_name]
    expected_warmup = int(win["warmup_steps"])
    expected_steady = int(win["steady_steps"])
    expected_tail = int(win["tail_steps"])
    expected_total_steps = expected_warmup + expected_steady + expected_tail
    expected_steady_start = expected_warmup + 1
    expected_steady_end = expected_warmup + expected_steady

    hz = require_pos_int(raw.get("hz", 0), "sync_control.hz")
    try:
        total_steps = require_pos_int(raw.get("total_steps", 0), "sync_control.total_steps")
    except ValueError as exc:
        violations.append({"id": "EVIDENCE", "detail": str(exc)})
        total_steps = 0
    try:
        steady_start = require_pos_int(raw.get("steady_start_step", 0), "sync_control.steady_start_step")
    except ValueError as exc:
        violations.append({"id": "EVIDENCE", "detail": str(exc)})
        steady_start = 0
    try:
        steady_end = require_pos_int(raw.get("steady_end_step", 0), "sync_control.steady_end_step")
    except ValueError as exc:
        violations.append({"id": "EVIDENCE", "detail": str(exc)})
        steady_end = 0

    if total_steps != expected_total_steps:
        violations.append(
            {
                "id": "EVIDENCE",
                "detail": f"sync_control.total_steps={total_steps} != config expected {expected_total_steps} (window={win_name})",
            }
        )
    if steady_start != expected_steady_start:
        violations.append(
            {
                "id": "EVIDENCE",
                "detail": f"sync_control.steady_start_step={steady_start} != config expected {expected_steady_start} (window={win_name})",
            }
        )
    if steady_end != expected_steady_end:
        violations.append(
            {
                "id": "EVIDENCE",
                "detail": f"sync_control.steady_end_step={steady_end} != config expected {expected_steady_end} (window={win_name})",
            }
        )

    modes = raw.get("modes")
    if not isinstance(modes, dict) or not modes:
        violations.append({"id": "EVIDENCE", "detail": "sync_control missing 'modes' object"})
        return {"case_id": case_id, "passed": False, "violations": violations}

    required_modes = ("current_16root_world", "current_16root_local", "merged_16root_local_single_job")
    for rm in required_modes:
        if rm not in modes:
            violations.append({"id": "EVIDENCE", "detail": f"sync_control missing required mode {rm!r}"})

    recomputed_modes: dict[str, Any] = {}
    for mname, mobj in modes.items():
        if not isinstance(mobj, dict):
            violations.append({"id": "EVIDENCE", "detail": f"sync_control.modes.{mname} must be object"})
            continue
        series_ticks: dict[str, list[int]] = {}
        for sk in (
            "join_post_ticks",
            "memory_ticks",
            "sink_record_ticks",
            "writeback_ticks",
            "binding_record_ticks",
            "sync_window_ticks",
        ):
            arr = mobj.get(sk)
            if not isinstance(arr, list) or len(arr) != expected_total_steps:
                violations.append(
                    {
                        "id": "EVIDENCE",
                        "detail": f"sync_control.{mname}.{sk} missing or len != {expected_total_steps}",
                    }
                )
                continue
            try:
                series_ticks[sk] = [require_int(v, f"{mname}.{sk}[{i}]") for i, v in enumerate(arr)]
            except ValueError as exc:
                violations.append({"id": "CLOCK", "detail": str(exc)})
        if len(series_ticks) != 6:
            continue

        # 枠ごとに runtime (join_post + memory + writeback), record (sink_record + binding_record),
        # non_writeback (join_post + memory + sink_record + binding_record), unclassified (sync_window - sum5) を再計算
        derived_ticks: dict[str, list[int]] = {
            "join_post": series_ticks["join_post_ticks"],
            "memory_update": series_ticks["memory_ticks"],
            "sink_record": series_ticks["sink_record_ticks"],
            "writeback": series_ticks["writeback_ticks"],
            "binding_record": series_ticks["binding_record_ticks"],
            "sync_window": series_ticks["sync_window_ticks"],
            "sync_runtime": [],
            "sync_record": [],
            "sync_non_writeback": [],
            "sync_unclassified": [],
        }
        for i in range(expected_total_steps):
            jp = series_ticks["join_post_ticks"][i]
            mem = series_ticks["memory_ticks"][i]
            sr = series_ticks["sink_record_ticks"][i]
            wb = series_ticks["writeback_ticks"][i]
            br = series_ticks["binding_record_ticks"][i]
            sw = series_ticks["sync_window_ticks"][i]
            derived_ticks["sync_runtime"].append(jp + mem + wb)
            derived_ticks["sync_record"].append(sr + br)
            derived_ticks["sync_non_writeback"].append(jp + mem + sr + br)
            uncl = sw - (jp + mem + sr + wb + br)
            if uncl < 0:
                violations.append(
                    {
                        "id": "SPAN_COVERAGE",
                        "detail": f"sync_control.{mname} step {i + 1}: breakdown sum exceeds measured sync_window ({sw})",
                    }
                )
                uncl = 0
            derived_ticks["sync_unclassified"].append(uncl)

        mode_summary: dict[str, Any] = {}
        for dname, ticks in derived_ticks.items():
            all_samples = [(i + 1, Fraction(t * 1000, hz)) for i, t in enumerate(ticks)]
            cold_samples = all_samples[: expected_steady_start - 1]
            steady_samples = all_samples[expected_steady_start - 1 : expected_steady_end]
            tail_samples = all_samples[expected_steady_end:]
            steady_ms = [v for _, v in steady_samples]
            cold_mx, cold_mx_step = _max_with_step(cold_samples)
            steady_mx, steady_mx_step = _max_with_step(steady_samples)
            tail_mx, tail_mx_step = _max_with_step(tail_samples)
            all_mx, all_mx_step = _max_with_step(all_samples)
            sc_win_labels = _window_labels(
                expected_steady_start,
                expected_steady_end,
                expected_total_steps,
                len(cold_samples),
                len(steady_samples),
                len(tail_samples),
                len(all_samples),
            )
            mode_summary[dname] = {
                **sc_win_labels,
                "p50_ms": fraction_to_float_str(percentile_ceil_1indexed(steady_ms, 50, 100), 4),
                "p95_ms": fraction_to_float_str(percentile_ceil_1indexed(steady_ms, 95, 100), 4),
                "cold_max_ms": fraction_to_float_str(cold_mx, 4),
                "cold_max_step": cold_mx_step,
                "steady_max_ms": fraction_to_float_str(steady_mx, 4),
                "steady_max_step": steady_mx_step,
                "tail_max_ms": fraction_to_float_str(tail_mx, 4),
                "tail_max_step": tail_mx_step,
                "all_max_ms": fraction_to_float_str(all_mx, 4),
                "all_max_step": all_mx_step,
            }
            if dname == "sync_unclassified":
                su_p50 = percentile_ceil_1indexed(steady_ms, 50, 100)
                su_p95 = percentile_ceil_1indexed(steady_ms, 95, 100)
                su_cold_max = cold_mx
                su_steady_max = steady_mx
                su_tail_max = tail_mx
                # B ケースと同一の既存 sync_unclassified 上限を適用 (新規数値は発明しない)
                if (
                    su_p50 > Fraction(2, 100)
                    or su_p95 > Fraction(5, 100)
                    or su_cold_max > Fraction(25, 100)
                    or su_steady_max > Fraction(15, 100)
                    or su_tail_max > Fraction(15, 100)
                ):
                    violations.append(
                        {
                            "id": "SPAN_COVERAGE",
                            "detail": (
                                f"sync_control.{mname}: unclassified gap inside sync window "
                                f"(p50={float(su_p50):.4f} ms, p95={float(su_p95):.4f} ms, "
                                f"cold_max={float(su_cold_max):.4f} ms, steady_max={float(su_steady_max):.4f} ms, "
                                f"tail_max={float(su_tail_max):.4f} ms)"
                            ),
                        }
                    )
        recomputed_modes[mname] = mode_summary

    return {
        "case_id": case_id,
        "passed": len(violations) == 0,
        "modes": recomputed_modes,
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
        if xml_info["failed"] > 0 or xml_info["skipped"] > 0 or xml_info["inconclusive"] > 0 or xml_info["total"] == 0:
            violations.append({"id": "CASE_SET", "detail": f"{case_id}: XML failed/skipped/empty {xml_info}"})

        if not raw_path.exists():
            violations.append({"id": "EVIDENCE", "detail": f"{case_id}: raw file missing {raw_path}"})
            continue

        raw_data = load_strict_json(raw_path)
        raw_case_id = str(raw_data.get("case_id", ""))
        if raw_case_id != case_id:
            violations.append(
                {
                    "id": "EVIDENCE",
                    "detail": f"{case_id}: raw_data.case_id={raw_case_id!r} != ticket entry case_id={case_id!r}",
                }
            )

        entry_ticket = dict(ticket)
        if "trial" in entry:
            entry_ticket["trial"] = require_pos_int(entry["trial"], f"{case_id}.trial")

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

            # 生 .raw ファイルの SHA-256 を実ファイルと必須突合
            raw_trace_rel = entry.get("raw_profile_path") or raw_data.get("raw_profile_path")
            if not raw_trace_rel:
                violations.append({"id": "EVIDENCE", "detail": f"{case_id}: raw_profile_path missing for Path-B case"})
            else:
                rt_path = Path(str(raw_trace_rel))
                if not rt_path.is_absolute():
                    rt_path = (base_dir / rt_path).resolve()
                if not rt_path.exists():
                    violations.append({"id": "EVIDENCE", "detail": f"{case_id}: raw_profile_path missing {rt_path}"})
                else:
                    actual_trace_sha = sha256_file(rt_path)
                    if raw_data.get("raw_profile_sha256") != actual_trace_sha:
                        violations.append(
                            {
                                "id": "EVIDENCE",
                                "detail": f"{case_id}: raw_profile_sha256 mismatch vs .raw file ({actual_trace_sha})",
                            }
                        )

            if role == "calibration":
                res = evaluate_calibration(
                    raw_data,
                    pb_data,
                    config,
                    expected_ticket=entry_ticket,
                    require_crowd_triple_overlap=True,
                )
            else:
                res = evaluate_h_case(raw_data, pb_data, config, expected_ticket=entry_ticket)
        elif role == "sync_control":
            res = evaluate_sync_control(raw_data, config=config, expected_ticket=entry_ticket, expected_case_id=case_id)
        else:
            pb_data_opt: dict[str, Any] | None = None
            pb_rel = entry.get("pathb_extracted_path")
            if pb_rel:
                pb_path = (base_dir / pb_rel).resolve()
                if not pb_path.exists():
                    violations.append({"id": "EVIDENCE", "detail": f"{case_id}: pathb file missing {pb_path}"})
                    continue
                pb_data_opt = load_strict_json(pb_path)
            raw_trace_rel = entry.get("raw_profile_path") or (raw_data.get("raw_profile_path") if pb_rel else None)
            if pb_rel and not raw_trace_rel:
                violations.append({"id": "EVIDENCE", "detail": f"{case_id}: raw_profile_path missing for Path-B case"})
            elif raw_trace_rel:
                rt_path = Path(str(raw_trace_rel))
                if not rt_path.is_absolute():
                    rt_path = (base_dir / rt_path).resolve()
                if not rt_path.exists():
                    violations.append({"id": "EVIDENCE", "detail": f"{case_id}: raw_profile_path missing {rt_path}"})
                else:
                    actual_trace_sha = sha256_file(rt_path)
                    if raw_data.get("raw_profile_sha256") != actual_trace_sha:
                        violations.append(
                            {
                                "id": "EVIDENCE",
                                "detail": f"{case_id}: raw_profile_sha256 mismatch vs .raw file ({actual_trace_sha})",
                            }
                        )
            res = evaluate_benchmark_case(raw_data, config, expected_ticket=entry_ticket, pb_raw=pb_data_opt)

        # 環境の別版混在チェック (Burst版・Unity版・SafetyChecks・Worker数)
        t_env = ticket.get("environment", {})
        c_env = raw_data.get("environment", {})
        if isinstance(t_env, dict) and isinstance(c_env, dict):
            for ek in ("unity_version", "burst_enabled", "burst_version", "safety_checks", "job_worker_count"):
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
        if not c["passed"]:
            return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
