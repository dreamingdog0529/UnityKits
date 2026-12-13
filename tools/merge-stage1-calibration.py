#!/usr/bin/env python3
"""Stage 1 校正の PlayMode 生出力 (Path-C + メタ) と EditMode Path-B 抽出結果を突合し、
独立判定器 (check-crowd-gates.py) 入力用の校正生 JSON を生成する。"""

from __future__ import annotations

import argparse
import json
from pathlib import Path
from typing import Any


def main() -> int:
    parser = argparse.ArgumentParser(description="Merge Stage 1 PlayMode calibration + Path-B extraction")
    parser.add_argument("--playmode", required=True, type=Path)
    parser.add_argument("--pathb", required=True, type=Path)
    parser.add_argument("--out", required=True, type=Path)
    args = parser.parse_args()

    pm: dict[str, Any] = json.loads(args.playmode.read_text(encoding="utf-8"))
    pb: dict[str, Any] = json.loads(args.pathb.read_text(encoding="utf-8"))

    events: list[dict[str, Any]] = pb.get("events", [])
    probes: list[dict[str, Any]] = pb.get("probes", [])
    path_c_samples: list[dict[str, Any]] = pm.get("path_c_samples", [])

    # Build Path-B totals by profiler frame and by span_id
    b_by_frame: dict[int, tuple[int, int]] = {}
    b_by_span: dict[int, tuple[int, int]] = {}
    for ev in events:
        fr = int(ev["frame"])
        by = int(ev["bytes"])
        sp = int(ev["span_id"])
        fb, fc = b_by_frame.get(fr, (0, 0))
        b_by_frame[fr] = (fb + by, fc + 1)
        if sp != 0:
            sb, sc = b_by_span.get(sp, (0, 0))
            b_by_span[sp] = (sb + by, sc + 1)

    probes_by_span: dict[int, list[dict[str, Any]]] = {}
    for pr in probes:
        sp = int(pr["span_id"])
        probes_by_span.setdefault(sp, []).append(pr)

    # Map Unity frame -> Path-B profiler frame using recorded_unity_frames
    # Profiler frame 1 corresponds to recorded_unity_frames[0] (verified by probe frames)
    rec_frames: list[int] = [int(x) for x in pm.get("recorded_unity_frames", [])]
    # Infer exact offset from first matched probe
    frame_offset: int | None = None
    for inj in pm.get("site_injection_meta", []):
        sp = int(inj["span_id"])
        if sp in probes_by_span and len(probes_by_span[sp]) == 1:
            p_frame = int(probes_by_span[sp][0]["frame"])
            u_frame = int(inj["unity_frame"])
            frame_offset = u_frame - p_frame
            break
    if frame_offset is None:
        raise RuntimeError("Could not align Unity frame to Path-B profiler frame from injection probes")

    c_by_pframe: dict[int, tuple[int, int]] = {}
    for s in path_c_samples:
        idx = int(s["sample_index"])
        c_by_pframe[idx] = (int(s["bytes"]), int(s["count"]))

    # 1. Zero-alloc 5 loops (inside Crowd.CalibrationSentinel)
    zero_alloc_loops = []
    for z in pm.get("zero_alloc_meta", []):
        sp = int(z["span_id"])
        zb, zc = b_by_span.get(sp, (0, 0))
        zero_alloc_loops.append(
            {
                "index": int(z["index"]),
                "span_id": sp,
                "bytes": zb,
                "count": zc,
                "thread_bytes": int(z["thread_bytes"]),
            }
        )

    # 2. Single-alloc probes (4096 B, 64 B)
    # Path-C frame total minus Path-B proven background events on that exact frame == probe bytes
    single_alloc_probes = []
    for sp_meta in pm.get("single_probe_meta", []):
        req = int(sp_meta["requested_bytes"])
        sp = int(sp_meta["span_id"])
        pf = int(sp_meta["unity_frame"]) - frame_offset
        b_b, b_n = b_by_span.get(sp, (0, 0))
        cb_tot, cn_tot = c_by_pframe.get(pf, (0, 0))
        # Compute background on this frame from Path-B events outside this span_id
        bg_b = sum(int(e["bytes"]) for e in events if int(e["frame"]) == pf and int(e["span_id"]) != sp)
        bg_n = sum(1 for e in events if int(e["frame"]) == pf and int(e["span_id"]) != sp)
        single_alloc_probes.append(
            {
                "requested_bytes": req,
                "span_id": sp,
                "profiler_frame": pf,
                "b_bytes": b_b,
                "b_count": b_n,
                "c_bytes": max(0, cb_tot - bg_b),
                "c_count": max(0, cn_tot - bg_n),
                "c_frame_total_bytes": cb_tot,
                "c_frame_total_count": cn_tot,
                "b_frame_total_bytes": b_by_frame.get(pf, (0, 0))[0],
                "b_frame_total_count": b_by_frame.get(pf, (0, 0))[1],
            }
        )

    # 3. 7-site injections
    worker_sites = {"GroundStep", "SurfaceStep", "AirStep"}
    site_injections = []
    for inj in pm.get("site_injection_meta", []):
        site = str(inj["site"])
        sp = int(inj["span_id"])
        pf = int(inj["unity_frame"]) - frame_offset
        matched_probes = probes_by_span.get(sp, [])
        span_matched = len(matched_probes) == 1
        b_bytes = int(matched_probes[0]["gc_bytes"]) if span_matched else 0
        b_count = int(matched_probes[0]["gc_count"]) if span_matched else 0
        thread_name = str(matched_probes[0]["thread_name"]) if span_matched else ""
        parent_chain = str(matched_probes[0]["parent_chain"]) if span_matched else ""

        if site in worker_sites:
            thread_valid = bool(inj.get("executed_on_worker", False)) or ("CrowdAllocationProbeJob" in parent_chain)
        else:
            thread_valid = thread_name == "Main Thread"

        cb_tot, cn_tot = c_by_pframe.get(pf, (0, 0))
        # Observer target GC: any target GC on this frame with span_id != sp and not inside Crowd.InjectionProbe
        obs_gc = sum(
            int(e["bytes"])
            for e in events
            if int(e["frame"]) == pf
            and not bool(e.get("inside_injection_probe", False))
            and str(e.get("attribution", "")) in ("target_main", "target_job")
        )
        site_injections.append(
            {
                "site": site,
                "span_id": sp,
                "profiler_frame": pf,
                "fired_count": int(inj["fired_count"]),
                "b_bytes": b_bytes,
                "b_count": b_count,
                "c_bytes": cb_tot,
                "c_count": cn_tot,
                "b_frame_total_bytes": b_by_frame.get(pf, (0, 0))[0],
                "b_frame_total_count": b_by_frame.get(pf, (0, 0))[1],
                "span_id_matched": span_matched,
                "thread_kind_valid": thread_valid,
                "thread_name": thread_name,
                "executed_on_worker": bool(inj.get("executed_on_worker", False)),
                "observer_target_gc_bytes": obs_gc,
            }
        )

    # 4. GC controls (background_only, delayed_job_before_harvest, final_drain_only)
    ctrl_meta = pm.get("gc_controls_meta", {})
    bg_pf = int(ctrl_meta["background_only_frame"]) - frame_offset
    bg_sp = int(ctrl_meta["background_span_id"])
    bg_ev = [e for e in events if int(e["frame"]) == bg_pf and int(e["span_id"]) == bg_sp]
    bg_ok = (
        len(bg_ev) == 1
        and int(bg_ev[0]["bytes"]) >= 128
        and str(bg_ev[0]["attribution"]) == "background_proven"
        and c_by_pframe.get(bg_pf, (-1, -1)) == b_by_frame.get(bg_pf, (-2, -2))
    )

    del_pf = int(ctrl_meta["delayed_job_before_harvest_frame"]) - frame_offset
    del_target = sum(
        int(e["bytes"])
        for e in events
        if int(e["frame"]) == del_pf and str(e.get("attribution", "")) in ("target_main", "target_job")
    )
    del_ok = del_target == 0 and c_by_pframe.get(del_pf, (-1, -1)) == b_by_frame.get(del_pf, (-2, -2))

    drn_pf = int(ctrl_meta["final_drain_only_frame"]) - frame_offset
    drn_target = sum(
        int(e["bytes"])
        for e in events
        if int(e["frame"]) == drn_pf and str(e.get("attribution", "")) in ("target_main", "target_job")
    )
    drn_ok = drn_target == 0 and c_by_pframe.get(drn_pf, (-1, -1)) == b_by_frame.get(drn_pf, (-2, -2))

    merged = {
        "case_id": pm.get("case_id", "M_CAL_SMALL_WORLD"),
        "hz": int(pm["hz"]),
        "frame_offset": frame_offset,
        "path_b_frame_count": int(pb.get("frame_count", 0)),
        "path_c_sample_count": int(pm.get("path_c_sample_count", 0)),
        "zero_alloc_loops": zero_alloc_loops,
        "single_alloc_probes": single_alloc_probes,
        "site_injections": site_injections,
        "gc_controls": {
            "background_only": {
                "profiler_frame": bg_pf,
                "captured_bc_consistent": bg_ok,
                "c_total": list(c_by_pframe.get(bg_pf, (0, 0))),
                "b_total": list(b_by_frame.get(bg_pf, (0, 0))),
            },
            "delayed_job_before_harvest": {
                "profiler_frame": del_pf,
                "target_bytes": del_target,
                "captured_bc_consistent": del_ok,
                "c_total": list(c_by_pframe.get(del_pf, (0, 0))),
                "b_total": list(b_by_frame.get(del_pf, (0, 0))),
            },
            "final_drain_only": {
                "profiler_frame": drn_pf,
                "target_bytes": drn_target,
                "captured_bc_consistent": drn_ok,
                "c_total": list(c_by_pframe.get(drn_pf, (0, 0))),
                "b_total": list(b_by_frame.get(drn_pf, (0, 0))),
            },
        },
        "clock_calibration": pm["clock_calibration"],
        "native_calibration_grow_1_to_2_mib": pm["native_calibration_grow_1_to_2_mib"],
        "native_calibration_40_40_sequential": pm["native_calibration_40_40_sequential"],
        "native_calibration_40_40_overlap_negative": pm["native_calibration_40_40_overlap_negative"],
    }

    args.out.parent.mkdir(parents=True, exist_ok=True)
    args.out.write_text(json.dumps(merged, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
