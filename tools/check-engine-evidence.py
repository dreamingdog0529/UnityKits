#!/usr/bin/env python3
"""Unity テストおよびプレイヤービルドの実行証跡検証器。

exit code:
  0: 検証合格
  1: 検証不合格（テスト欠落・失敗・警告・レポート不整合など）
  2: 入力不備（スキーマ違反・引数不正・許可skip一覧不正など）
"""

from __future__ import annotations

import argparse
from dataclasses import dataclass
from datetime import datetime, timezone
import hashlib
import json
from pathlib import Path
import re
import shutil
import subprocess
import sys
from typing import Any
import xml.etree.ElementTree as ET


SCHEMA_VERSION = 1

ALLOWED_SKIP_KEYS = frozenset({"platform", "assembly", "fullname", "parameterCase", "reason"})
WILDCARD_RE = re.compile(r"[*?]|(?:\.\*)")

COMPILE_ERROR_RE = re.compile(
    r"(: error CS\d{4}:|Compilation failed|Scripts have compiler errors)"
)
WARNING_LINE_RE = re.compile(
    r"^(?P<file>.+?)\((?P<line>\d+)(?:,\d+)?\):\s*warning\s+(?P<code>[A-Z]+\d+)\s*:\s*(?P<msg>.*)$"
)
GENERIC_WARNING_RE = re.compile(
    r"\bwarning\s+(?P<code>(?:CS|UNT|CA|IDE|SYSLIB|IL|NU)\d+)\s*:\s*(?P<msg>.*)$"
)

# 単純な完全名・クラス名・メソッド名フィルタとして機械照合できる文字集合
SIMPLE_FILTER_RE = re.compile(r"^[A-Za-z_][A-Za-z0-9_.+]*$")

# 秘密値になり得る引数をマスクするためのパターン
SECRET_ARG_RE = re.compile(r"(?i)(token|secret|password|passwd|apikey|api-key|auth)")

KNOWN_EXTERNAL_WARNING_PATTERNS: tuple[tuple[str, str, re.Pattern[str]], ...] = ()


@dataclass(frozen=True)
class LeafKey:
    platform: str
    assembly: str
    fullname: str
    parameter_case: str = ""

    def to_dict(self) -> dict[str, str]:
        return {
            "platform": self.platform,
            "assembly": self.assembly,
            "fullname": self.fullname,
            "parameterCase": self.parameter_case,
        }

    def label(self) -> str:
        suffix = f" [{self.parameter_case}]" if self.parameter_case else ""
        return f"{self.platform}:{self.assembly}:{self.fullname}{suffix}"


def sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as f:
        for chunk in iter(lambda: f.read(65536), b""):
            h.update(chunk)
    return h.hexdigest()


def normalize_assembly_name(name: str) -> str:
    cleaned = name.strip()
    if cleaned.lower().endswith(".dll"):
        cleaned = cleaned[:-4]
    return cleaned


def normalize_leaf_from_xml(platform: str, assembly: str, elem: ET.Element) -> LeafKey:
    fullname = (elem.attrib.get("fullname") or elem.attrib.get("name") or "").strip()
    param_case = ""
    if "(" in fullname and fullname.endswith(")"):
        idx = fullname.find("(")
        param_case = fullname[idx:]
        fullname = fullname[:idx]
    return LeafKey(
        platform=platform,
        assembly=normalize_assembly_name(assembly),
        fullname=fullname,
        parameter_case=param_case,
    )


def parse_leaf_object(obj: Any, context: str) -> LeafKey:
    if not isinstance(obj, dict):
        raise ValueError(f"{context}: leaf は JSON オブジェクトである必要がある")
    unknown = set(obj.keys()) - {"platform", "assembly", "fullname", "parameterCase"}
    if unknown:
        raise ValueError(f"{context}: 未知キーがある: {sorted(unknown)}")
    platform = obj.get("platform")
    assembly = obj.get("assembly")
    fullname = obj.get("fullname")
    param_case = obj.get("parameterCase", "")
    if not isinstance(platform, str) or not platform.strip():
        raise ValueError(f"{context}: platform が空")
    if not isinstance(assembly, str) or not assembly.strip():
        raise ValueError(f"{context}: assembly が空")
    if not isinstance(fullname, str) or not fullname.strip():
        raise ValueError(f"{context}: fullname が空")
    if not isinstance(param_case, str):
        raise ValueError(f"{context}: parameterCase は文字列である必要がある")
    return LeafKey(
        platform=platform.strip(),
        assembly=normalize_assembly_name(assembly),
        fullname=fullname.strip(),
        parameter_case=param_case,
    )


def load_allowed_skips(path: Path) -> dict[LeafKey, str]:
    try:
        raw = json.loads(path.read_text(encoding="utf-8"))
    except Exception as ex:
        raise ValueError(f"allowed-skips JSON の読込に失敗: {path}: {ex}") from ex

    if not isinstance(raw, dict):
        raise ValueError("allowed-skips ルートは JSON オブジェクトである必要がある")
    unknown_root = set(raw.keys()) - {"schema", "allowedSkips"}
    if unknown_root:
        raise ValueError(f"allowed-skips ルートに未知キーがある: {sorted(unknown_root)}")
    if raw.get("schema") != SCHEMA_VERSION:
        raise ValueError(f"allowed-skips schema は {SCHEMA_VERSION} である必要がある")
    entries = raw.get("allowedSkips")
    if not isinstance(entries, list):
        raise ValueError("allowedSkips は配列である必要がある")

    result: dict[LeafKey, str] = {}
    for idx, entry in enumerate(entries):
        ctx = f"allowedSkips[{idx}]"
        if not isinstance(entry, dict):
            raise ValueError(f"{ctx}: オブジェクトである必要がある")
        unknown = set(entry.keys()) - ALLOWED_SKIP_KEYS
        if unknown:
            raise ValueError(f"{ctx}: 未知キーがある: {sorted(unknown)}")
        missing = ALLOWED_SKIP_KEYS - set(entry.keys())
        if missing:
            raise ValueError(f"{ctx}: 必須キーが不足: {sorted(missing)}")

        for key in ("platform", "assembly", "fullname", "parameterCase", "reason"):
            if not isinstance(entry[key], str):
                raise ValueError(f"{ctx}.{key} は文字列である必要がある")

        reason = entry["reason"].strip()
        if not reason:
            raise ValueError(f"{ctx}.reason が空")

        for key in ("platform", "assembly", "fullname", "parameterCase"):
            if WILDCARD_RE.search(entry[key]):
                raise ValueError(f"{ctx}.{key} にワイルドカードは使用できない: {entry[key]}")

        leaf = parse_leaf_object(
            {
                "platform": entry["platform"],
                "assembly": entry["assembly"],
                "fullname": entry["fullname"],
                "parameterCase": entry["parameterCase"],
            },
            ctx,
        )
        if leaf in result:
            raise ValueError(f"{ctx}: 重複エントリ: {leaf.label()}")
        result[leaf] = reason
    return result


def parse_requirement_allowed_skips(entries: Any, context: str) -> dict[LeafKey, str]:
    if not isinstance(entries, list):
        raise ValueError(f"{context}.allowedSkips は配列である必要がある")
    result: dict[LeafKey, str] = {}
    for idx, entry in enumerate(entries):
        ctx = f"{context}.allowedSkips[{idx}]"
        if not isinstance(entry, dict):
            raise ValueError(f"{ctx}: オブジェクトである必要がある")
        if "leaf" in entry:
            unknown = set(entry.keys()) - {"leaf", "reason"}
            if unknown:
                raise ValueError(f"{ctx}: 未知キーがある: {sorted(unknown)}")
            leaf = parse_leaf_object(entry["leaf"], f"{ctx}.leaf")
            reason = entry.get("reason", "")
        else:
            unknown = set(entry.keys()) - ALLOWED_SKIP_KEYS
            if unknown:
                raise ValueError(f"{ctx}: 未知キーがある: {sorted(unknown)}")
            leaf = parse_leaf_object(
                {k: entry.get(k, "") for k in ("platform", "assembly", "fullname", "parameterCase")},
                ctx,
            )
            reason = entry.get("reason", "")
        if not isinstance(reason, str) or not reason.strip():
            raise ValueError(f"{ctx}.reason が空")
        for field in (leaf.platform, leaf.assembly, leaf.fullname, leaf.parameter_case):
            if WILDCARD_RE.search(field):
                raise ValueError(f"{ctx}: ワイルドカードは使用できない")
        if leaf in result:
            raise ValueError(f"{ctx}: 重複エントリ: {leaf.label()}")
        result[leaf] = reason.strip()
    return result


def classify_warning_path(file_path: str) -> str:
    norm = file_path.replace("\\", "/").lstrip("./")
    low = norm.lower()
    if (
        norm.startswith("packages/")
        or "/packages/" in low
        or norm.startswith("sandbox/Assets/")
        or "/sandbox/assets/" in low
        or norm.startswith("Assets/")
        or "/assets/" in low
        or norm.startswith("Packages/com.unitykits.")
        or "/com.unitykits." in low
        or "/obj/" in low
        or norm.startswith("obj/")
        or "SourceGenerator" in norm
    ):
        # sandbox/Assets/Packages 等の外部同梱 DLL 由来でなければ自前
        if "assets/packages/" in low and "unitykits" not in low:
            return "unknown"
        return "own"
    return "unknown"


def analyze_log_warnings(log_text: str) -> dict[str, Any]:
    compile_errors: list[str] = []
    own_warnings: list[dict[str, str]] = []
    unknown_warnings: list[dict[str, str]] = []
    known_external: list[dict[str, str]] = []

    for raw_line in log_text.splitlines():
        line = raw_line.strip()
        if not line:
            continue
        if COMPILE_ERROR_RE.search(line):
            compile_errors.append(line)
            continue

        m = WARNING_LINE_RE.match(line)
        if m:
            file_path = m.group("file").strip()
            code = m.group("code").strip()
            msg = m.group("msg").strip()
            matched_ext = None
            for ext_source, ext_reason, pattern in KNOWN_EXTERNAL_WARNING_PATTERNS:
                if pattern.search(line):
                    matched_ext = (ext_source, ext_reason)
                    break
            if matched_ext is not None:
                known_external.append(
                    {
                        "code": code,
                        "file": file_path,
                        "source": matched_ext[0],
                        "reason": matched_ext[1],
                        "line": line,
                    }
                )
            else:
                owner = classify_warning_path(file_path)
                item = {"code": code, "file": file_path, "message": msg, "line": line}
                if owner == "own":
                    own_warnings.append(item)
                else:
                    unknown_warnings.append(item)
            continue

        gm = GENERIC_WARNING_RE.search(line)
        if gm:
            code = gm.group("code").strip()
            msg = gm.group("msg").strip()
            unknown_warnings.append({"code": code, "file": "", "message": msg, "line": line})

    total = len(own_warnings) + len(unknown_warnings) + len(known_external)
    return {
        "compileErrors": compile_errors,
        "total": total,
        "own": own_warnings,
        "unknown": unknown_warnings,
        "knownExternal": known_external,
    }


def sanitize_argv(argv: list[str]) -> list[str]:
    sanitized: list[str] = []
    mask_next = False
    for arg in argv:
        if mask_next:
            sanitized.append("***")
            mask_next = False
            continue
        if "=" in arg:
            k, _ = arg.split("=", 1)
            if SECRET_ARG_RE.search(k):
                sanitized.append(f"{k}=***")
                continue
        if SECRET_ARG_RE.search(arg) and arg.startswith("-"):
            sanitized.append(arg)
            mask_next = True
            continue
        sanitized.append(arg)
    return sanitized


def git_head_and_tree() -> tuple[str, str]:
    try:
        head = subprocess.check_output(
            ["git", "rev-parse", "HEAD"], stderr=subprocess.DEVNULL, text=True
        ).strip()
        tree = subprocess.check_output(
            ["git", "rev-parse", "HEAD^{tree}"], stderr=subprocess.DEVNULL, text=True
        ).strip()
        return head, tree
    except Exception:
        return "", ""


def parse_nunit_xml(
    xml_path: Path, platform: str
) -> tuple[dict[str, Any], list[tuple[LeafKey, str, str]], list[str]]:
    errors: list[str] = []
    tree = ET.parse(xml_path)
    root = tree.getroot()

    def get_int(elem: ET.Element, attr: str) -> int:
        val = elem.attrib.get(attr)
        if val is None:
            return 0
        return int(val)

    root_result = root.attrib.get("result", "")
    root_total = get_int(root, "total")
    root_passed = get_int(root, "passed")
    root_failed = get_int(root, "failed")
    root_inconclusive = get_int(root, "inconclusive")
    root_skipped = get_int(root, "skipped")

    if root_total != root_passed + root_failed + root_inconclusive + root_skipped:
        errors.append(
            f"XML ルート件数不整合: total={root_total} != passed({root_passed})+failed({root_failed})+inconclusive({root_inconclusive})+skipped({root_skipped})"
        )

    leaves: list[tuple[LeafKey, str, str]] = []
    valid_results = {"Passed", "Failed", "Inconclusive", "Skipped"}

    def walk(elem: ET.Element, current_assembly: str) -> tuple[int, int, int, int]:
        asm = current_assembly
        if elem.tag == "test-suite":
            suite_type = elem.attrib.get("type", "")
            if suite_type == "Assembly":
                asm_name = elem.attrib.get("name") or elem.attrib.get("fullname") or ""
                asm = normalize_assembly_name(Path(asm_name).name if "/" in asm_name or "\\" in asm_name else asm_name)

        if elem.tag == "test-case":
            res = elem.attrib.get("result", "")
            if res not in valid_results:
                errors.append(f"未知の test-case result: {res!r} ({elem.attrib.get('fullname', '')})")
            if not asm:
                errors.append(f"Assembly 祖先が特定できない test-case: {elem.attrib.get('fullname', '')}")
            leaf = normalize_leaf_from_xml(platform, asm, elem)
            msg_elem = elem.find("./failure/message")
            if msg_elem is None:
                msg_elem = elem.find("./reason/message")
            msg = msg_elem.text.strip() if msg_elem is not None and msg_elem.text else ""
            leaves.append((leaf, res, msg))
            return (
                1 if res == "Passed" else 0,
                1 if res == "Failed" else 0,
                1 if res == "Inconclusive" else 0,
                1 if res == "Skipped" else 0,
            )

        p = f = inc = s = 0
        for child in elem:
            if child.tag in ("test-suite", "test-case"):
                cp, cf, ci, cs = walk(child, asm)
                p += cp
                f += cf
                inc += ci
                s += cs

        if elem.tag == "test-suite":
            if "total" in elem.attrib:
                st = get_int(elem, "total")
                sp = get_int(elem, "passed")
                sf = get_int(elem, "failed")
                si = get_int(elem, "inconclusive")
                ss = get_int(elem, "skipped")
                if st != sp + sf + si + ss:
                    errors.append(
                        f"suite 件数不整合 ({elem.attrib.get('fullname', elem.attrib.get('name', ''))}): total={st}"
                    )
                if (sp, sf, si, ss) != (p, f, inc, s):
                    errors.append(
                        f"suite と leaf 実件数の不整合 ({elem.attrib.get('fullname', elem.attrib.get('name', ''))}): "
                        f"suite=({sp},{sf},{si},{ss}) leaves=({p},{f},{inc},{s})"
                    )
        return p, f, inc, s

    leaf_p, leaf_f, leaf_inc, leaf_s = walk(root, "")
    leaf_total = leaf_p + leaf_f + leaf_inc + leaf_s
    if (root_total, root_passed, root_failed, root_inconclusive, root_skipped) != (
        leaf_total,
        leaf_p,
        leaf_f,
        leaf_inc,
        leaf_s,
    ):
        errors.append(
            f"ルート集計と leaf 実件数の不整合: root=({root_total},{root_passed},{root_failed},{root_inconclusive},{root_skipped}) "
            f"leaves=({leaf_total},{leaf_p},{leaf_f},{leaf_inc},{leaf_s})"
        )

    summary = {
        "result": root_result,
        "total": leaf_total,
        "passed": leaf_p,
        "failed": leaf_f,
        "inconclusive": leaf_inc,
        "skipped": leaf_s,
    }
    return summary, leaves, errors


def matches_simple_filter(leaf: LeafKey, expr: str) -> bool:
    full_with_param = f"{leaf.fullname}{leaf.parameter_case}"
    if expr in (leaf.fullname, full_with_param):
        return True
    if leaf.fullname.startswith(expr + ".") or leaf.fullname.endswith("." + expr):
        return True
    # クラス.メソッド の末尾一致も許容
    parts = leaf.fullname.split(".")
    if expr in parts:
        return True
    return False


def load_plan_requirement(
    plan_path: Path, req_id: str
) -> tuple[dict[str, Any], dict[str, Any], str]:
    try:
        plan = json.loads(plan_path.read_text(encoding="utf-8"))
    except Exception as ex:
        raise ValueError(f"plan.json の読込に失敗: {plan_path}: {ex}") from ex
    if not isinstance(plan, dict) or plan.get("schema") != SCHEMA_VERSION:
        raise ValueError(f"plan.json の schema が不正: {plan_path}")
    reqs = plan.get("requirements")
    if not isinstance(reqs, list):
        raise ValueError("plan.json の requirements が配列でない")
    matched = [r for r in reqs if isinstance(r, dict) and r.get("id") == req_id]
    if len(matched) != 1:
        raise ValueError(f"plan.json 内で requirement id={req_id!r} が一意に見つからない (件数={len(matched)})")
    return plan, matched[0], sha256_file(plan_path)


def write_evidence_bundle(
    evidence_dir: Path,
    copied_files: dict[str, Path],
    extra_json_files: dict[str, Any],
    attempt_meta: dict[str, Any],
) -> None:
    evidence_dir.mkdir(parents=True, exist_ok=True)
    evidence_list: list[dict[str, str]] = []

    for dest_name, src_path in copied_files.items():
        if src_path is not None and src_path.exists():
            dest_path = evidence_dir / dest_name
            if src_path.resolve() != dest_path.resolve():
                shutil.copy2(src_path, dest_path)
            evidence_list.append({"path": dest_name, "sha256": sha256_file(dest_path)})

    for dest_name, payload in extra_json_files.items():
        dest_path = evidence_dir / dest_name
        dest_path.write_text(json.dumps(payload, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
        evidence_list.append({"path": dest_name, "sha256": sha256_file(dest_path)})

    attempt_meta["evidence"] = evidence_list
    attempt_path = evidence_dir / "attempt.json"
    attempt_path.write_text(json.dumps(attempt_meta, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")


def cmd_validate_allowed_skips(args: argparse.Namespace) -> int:
    try:
        entries = load_allowed_skips(Path(args.file))
    except ValueError as ex:
        print(f"check-engine-evidence: allowed-skips 入力不備: {ex}", file=sys.stderr)
        return 2
    print(f"check-engine-evidence: allowed-skips OK (count={len(entries)})")
    return 0


def cmd_verify_unity_test(args: argparse.Namespace) -> int:
    xml_path = Path(args.xml)
    log_path = Path(args.log)
    platform = args.platform
    exit_code = args.exit_code
    req_assemblies = [normalize_assembly_name(a) for a in (args.assembly or []) if a.strip()]
    req_filters = [f.strip() for f in (args.filter or []) if f.strip()]

    scope = "local"
    plan_data: dict[str, Any] | None = None
    req_data: dict[str, Any] | None = None
    plan_sha256 = ""
    required_leaves: list[LeafKey] = []
    allowed_skips: dict[LeafKey, str] = {}

    if args.plan or args.requirement:
        if not (args.plan and args.requirement):
            print("check-engine-evidence: --plan と --requirement は対で指定する必要がある", file=sys.stderr)
            return 2
        try:
            plan_data, req_data, plan_sha256 = load_plan_requirement(Path(args.plan), args.requirement)
            req_leaves_raw = req_data.get("requiredLeaves")
            if not isinstance(req_leaves_raw, list) or len(req_leaves_raw) == 0:
                raise ValueError("requirement.requiredLeaves が空または配列でない")
            seen_req: set[LeafKey] = set()
            for idx, item in enumerate(req_leaves_raw):
                lk = parse_leaf_object(item, f"requirement.requiredLeaves[{idx}]")
                if lk in seen_req:
                    raise ValueError(f"requirement.requiredLeaves に重複がある: {lk.label()}")
                seen_req.add(lk)
                required_leaves.append(lk)
            allowed_skips = parse_requirement_allowed_skips(
                req_data.get("allowedSkips", []), f"requirement({args.requirement})"
            )
            overlap = seen_req.intersection(allowed_skips.keys())
            if overlap:
                raise ValueError(
                    f"requiredLeaves と allowedSkips に重複がある: {[k.label() for k in sorted(overlap, key=lambda x: x.label())]}"
                )
        except ValueError as ex:
            print(f"check-engine-evidence: plan 入力不備: {ex}", file=sys.stderr)
            return 2
        scope = "plan"
    elif args.allowed_skips:
        try:
            allowed_skips = load_allowed_skips(Path(args.allowed_skips))
        except ValueError as ex:
            print(f"check-engine-evidence: allowed-skips 入力不備: {ex}", file=sys.stderr)
            return 2

    failures: list[str] = []
    log_text = log_path.read_text(encoding="utf-8", errors="replace") if log_path.exists() else ""
    warnings_info = analyze_log_warnings(log_text)

    if warnings_info["compileErrors"]:
        failures.append(f"コンパイルエラーが {len(warnings_info['compileErrors'])} 件ある")
    if warnings_info["own"]:
        failures.append(f"自前コードの警告が {len(warnings_info['own'])} 件ある")
    if warnings_info["unknown"]:
        failures.append(f"帰属不明の警告が {len(warnings_info['unknown'])} 件ある")

    summary: dict[str, Any] = {
        "result": "",
        "total": 0,
        "passed": 0,
        "failed": 0,
        "inconclusive": 0,
        "skipped": 0,
        "allowedSkipped": 0,
        "unexpectedSkipped": 0,
        "staleAllowedSkips": 0,
    }
    observed_assemblies: set[str] = set()

    if not xml_path.exists() or xml_path.stat().st_size == 0:
        failures.append(f"テスト結果 XML が生成されていない（Unity 終了コード {exit_code}）")
    else:
        try:
            xml_summary, leaves, xml_errors = parse_nunit_xml(xml_path, platform)
            summary.update(xml_summary)
            failures.extend(xml_errors)
        except Exception as ex:
            failures.append(f"テスト結果 XML の解析に失敗した: {ex}")
            leaves = []

        if summary["total"] == 0:
            failures.append("実行されたテストが 0 件のため不合格")

        if exit_code != 0:
            failures.append(f"Unity 終了コードが非 0 ({exit_code})")

        if summary["failed"] > 0 or summary["inconclusive"] > 0:
            failures.append(
                f"テストに失敗または未解決がある (failed={summary['failed']}, inconclusive={summary['inconclusive']})"
            )

        if summary["passed"] == 0 and summary["skipped"] > 0:
            failures.append("全テストが Skipped のため不合格")

        if summary["result"] != "Passed":
            failures.append(f"XML ルート結果が Passed でない (result={summary['result']!r})")

        seen_leaves: dict[LeafKey, str] = {}
        allowed_skip_hits: list[LeafKey] = []
        unexpected_skips: list[LeafKey] = []
        stale_allowed_skips: list[LeafKey] = []

        for leaf, res, msg in leaves:
            observed_assemblies.add(leaf.assembly)
            if leaf in seen_leaves:
                failures.append(f"重複 leaf が検出された: {leaf.label()}")
                continue
            seen_leaves[leaf] = res
            if res in ("Failed", "Inconclusive"):
                detail = f" - {msg}" if msg else ""
                print(f"{res.upper()}: {leaf.label()}{detail}", file=sys.stderr)
            elif res == "Skipped":
                if leaf in allowed_skips:
                    allowed_skip_hits.append(leaf)
                else:
                    unexpected_skips.append(leaf)
                    failures.append(f"予定外 skip: {leaf.label()}")
            elif res == "Passed":
                if leaf in allowed_skips:
                    stale_allowed_skips.append(leaf)
                    failures.append(f"許可 skip が Passed になっており一覧が陳腐化している: {leaf.label()}")

        summary["allowedSkipped"] = len(allowed_skip_hits)
        summary["unexpectedSkipped"] = len(unexpected_skips)
        summary["staleAllowedSkips"] = len(stale_allowed_skips)

        if scope == "plan" and req_data is not None:
            plan_platform = req_data.get("platform")
            if plan_platform and plan_platform != platform:
                failures.append(f"platform 不一致: plan={plan_platform} actual={platform}")

            plan_assemblies = [normalize_assembly_name(a) for a in req_data.get("assemblies", [])]
            if plan_assemblies and sorted(set(plan_assemblies)) != sorted(set(req_assemblies)):
                failures.append(
                    f"assembly 引数不一致: plan={sorted(set(plan_assemblies))} actual={sorted(set(req_assemblies))}"
                )

            for req_leaf in required_leaves:
                actual_res = seen_leaves.get(req_leaf)
                if actual_res is None:
                    failures.append(f"必須 leaf が欠落している: {req_leaf.label()}")
                elif actual_res != "Passed":
                    failures.append(f"必須 leaf が Passed でない ({actual_res}): {req_leaf.label()}")

            for asm in plan_assemblies or req_assemblies:
                if not any(
                    lk.assembly == asm and seen_leaves.get(lk) == "Passed"
                    for lk in required_leaves
                ):
                    failures.append(f"指定 assembly に Passed の必須 leaf が 1 件以上ない: {asm}")
        else:
            # local scope
            for asm in req_assemblies:
                if not any(lk.assembly == asm and res == "Passed" for lk, res in seen_leaves.items()):
                    failures.append(f"指定 assembly で 1 件も Passed していない: {asm}")

            for flt in req_filters:
                if not SIMPLE_FILTER_RE.match(flt):
                    failures.append(
                        f"正規表現・否定・複合フィルタは plan なしの自動照合を許可しない: {flt}"
                    )
                elif not any(
                    matches_simple_filter(lk, flt) and res == "Passed"
                    for lk, res in seen_leaves.items()
                ):
                    failures.append(f"指定 filter に一致する Passed テストがない: {flt}")

    head, tree_sha = git_head_and_tree()
    argv_list: list[str] = []
    if args.argv_json:
        try:
            parsed_argv = json.loads(args.argv_json)
            if isinstance(parsed_argv, list):
                argv_list = sanitize_argv([str(x) for x in parsed_argv])
        except Exception:
            argv_list = []

    verdict_ok = len(failures) == 0
    attempt_meta = {
        "schema": SCHEMA_VERSION,
        "kind": "unity-test",
        "scope": scope,
        "head": head,
        "tree": tree_sha,
        "run": (plan_data.get("run") if plan_data else "") or args.run_id or "",
        "id": args.requirement or "local",
        "attempt": args.attempt,
        "platform": platform,
        "assemblies": req_assemblies,
        "observedAssemblies": sorted(observed_assemblies),
        "filters": req_filters,
        "toolVersion": args.tool_version or "",
        "argv": argv_list,
        "exit": exit_code,
        "planSha256": plan_sha256,
        "startedAt": args.started_at or "",
        "finishedAt": datetime.now(timezone.utc).isoformat(),
        "passed": verdict_ok,
        "failures": failures,
        "summary": summary,
        "warnings": {
            "total": warnings_info["total"],
            "own": len(warnings_info["own"]),
            "unknown": len(warnings_info["unknown"]),
            "knownExternal": len(warnings_info["knownExternal"]),
        },
    }

    if args.evidence_dir:
        try:
            write_evidence_bundle(
                Path(args.evidence_dir),
                {"unity.log": log_path, "results.xml": xml_path},
                {"warnings.json": warnings_info},
                attempt_meta,
            )
        except Exception as ex:
            print(f"check-engine-evidence: 証跡出力に失敗した: {ex}", file=sys.stderr)
            return 1

    if not verdict_ok:
        for f in failures[:20]:
            print(f"check-engine-evidence: FAIL: {f}", file=sys.stderr)
        return 1

    asm_note = (
        ",".join(sorted(observed_assemblies))
        if observed_assemblies
        else "(none)"
    )
    print(
        f"check-engine-evidence: OK (scope={scope}, platform={platform}, assemblies={asm_note}, "
        f"total={summary['total']}, passed={summary['passed']}, allowedSkipped={summary['allowedSkipped']}, "
        f"warnings={warnings_info['total']})"
    )
    return 0


def cmd_verify_player_build(args: argparse.Namespace) -> int:
    report_path = Path(args.report)
    log_path = Path(args.log)
    exit_code = args.exit_code
    expected_run = args.expected_run or ""
    expected_target = args.expected_target or ""

    scope = "local"
    plan_data: dict[str, Any] | None = None
    req_data: dict[str, Any] | None = None
    plan_sha256 = ""

    if args.plan or args.requirement:
        if not (args.plan and args.requirement):
            print("check-engine-evidence: --plan と --requirement は対で指定する必要がある", file=sys.stderr)
            return 2
        try:
            plan_data, req_data, plan_sha256 = load_plan_requirement(Path(args.plan), args.requirement)
        except ValueError as ex:
            print(f"check-engine-evidence: plan 入力不備: {ex}", file=sys.stderr)
            return 2
        scope = "plan"
        if req_data.get("target") and not expected_target:
            expected_target = str(req_data["target"])

    failures: list[str] = []
    log_text = log_path.read_text(encoding="utf-8", errors="replace") if log_path.exists() else ""
    warnings_info = analyze_log_warnings(log_text)

    if warnings_info["compileErrors"]:
        failures.append(f"コンパイルエラーが {len(warnings_info['compileErrors'])} 件ある")
    if warnings_info["own"]:
        failures.append(f"自前コードの警告が {len(warnings_info['own'])} 件ある")
    if warnings_info["unknown"]:
        failures.append(f"帰属不明の警告が {len(warnings_info['unknown'])} 件ある")

    if exit_code != 0:
        failures.append(f"Unity 終了コードが非 0 ({exit_code})")

    report_data: dict[str, Any] = {}
    if not report_path.exists() or report_path.stat().st_size == 0:
        failures.append("PlayerBuildCheck レポートが生成されていない")
    else:
        try:
            parsed = json.loads(report_path.read_text(encoding="utf-8"))
            if not isinstance(parsed, dict):
                raise ValueError("JSON オブジェクトでない")
            report_data = parsed
        except Exception as ex:
            failures.append(f"PlayerBuildCheck レポートの解析に失敗: {ex}")

    if report_data:
        req_keys = {"run", "target", "result", "errors", "warnings"}
        missing = req_keys - set(report_data.keys())
        if missing:
            failures.append(f"PlayerBuildCheck レポート必須キー不足: {sorted(missing)}")
        else:
            actual_run = str(report_data.get("run", ""))
            actual_target = str(report_data.get("target", ""))
            actual_result = str(report_data.get("result", ""))
            actual_errors = report_data.get("errors")
            actual_warnings = report_data.get("warnings")

            if expected_run and actual_run != expected_run:
                failures.append(f"試行 run 不一致: expected={expected_run!r} actual={actual_run!r}")
            if not actual_run:
                failures.append("レポートの run が空")
            if expected_target and actual_target != expected_target:
                failures.append(f"BuildTarget 不一致: expected={expected_target!r} actual={actual_target!r}")
            if actual_result != "Succeeded":
                failures.append(f"BuildResult が Succeeded でない: {actual_result!r}")
            if not isinstance(actual_errors, int) or actual_errors != 0:
                failures.append(f"BuildReport errors が 0 でない: {actual_errors!r}")
            if not isinstance(actual_warnings, int) or actual_warnings < 0:
                failures.append(f"BuildReport warnings が不正: {actual_warnings!r}")
            else:
                if actual_warnings > 0 and len(warnings_info["knownExternal"]) < actual_warnings:
                    failures.append(
                        f"BuildReport に未説明の警告がある: report.warnings={actual_warnings}, knownExternal={len(warnings_info['knownExternal'])}"
                    )
                if warnings_info["total"] > actual_warnings and (
                    warnings_info["own"] or warnings_info["unknown"]
                ):
                    failures.append(
                        f"ログ警告数と BuildReport 警告数に未説明の差異がある: log={warnings_info['total']} report={actual_warnings}"
                    )

    head, tree_sha = git_head_and_tree()
    argv_list: list[str] = []
    if args.argv_json:
        try:
            parsed_argv = json.loads(args.argv_json)
            if isinstance(parsed_argv, list):
                argv_list = sanitize_argv([str(x) for x in parsed_argv])
        except Exception:
            argv_list = []

    verdict_ok = len(failures) == 0
    attempt_meta = {
        "schema": SCHEMA_VERSION,
        "kind": "player-build",
        "scope": scope,
        "head": head,
        "tree": tree_sha,
        "run": (plan_data.get("run") if plan_data else "") or expected_run,
        "id": args.requirement or "local",
        "attempt": args.attempt,
        "expectedTarget": expected_target,
        "toolVersion": args.tool_version or "",
        "argv": argv_list,
        "exit": exit_code,
        "planSha256": plan_sha256,
        "startedAt": args.started_at or "",
        "finishedAt": datetime.now(timezone.utc).isoformat(),
        "passed": verdict_ok,
        "failures": failures,
        "player": report_data,
        "warnings": {
            "total": warnings_info["total"],
            "own": len(warnings_info["own"]),
            "unknown": len(warnings_info["unknown"]),
            "knownExternal": len(warnings_info["knownExternal"]),
        },
    }

    if args.evidence_dir:
        try:
            write_evidence_bundle(
                Path(args.evidence_dir),
                {"unity.log": log_path, "player-report.json": report_path},
                {"warnings.json": warnings_info},
                attempt_meta,
            )
        except Exception as ex:
            print(f"check-engine-evidence: 証跡出力に失敗した: {ex}", file=sys.stderr)
            return 1

    if not verdict_ok:
        for f in failures[:20]:
            print(f"check-engine-evidence: FAIL: {f}", file=sys.stderr)
        return 1

    print(
        f"check-engine-evidence: OK (scope={scope}, kind=player-build, "
        f"target={report_data.get('target', '')}, errors={report_data.get('errors', 0)}, "
        f"warnings={report_data.get('warnings', 0)})"
    )
    return 0


def build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(description="Unity 実行証跡検証器")
    sub = parser.add_subparsers(dest="command", required=True)

    p_skip = sub.add_parser("validate-allowed-skips")
    p_skip.add_argument("--file", required=True)
    p_skip.set_defaults(func=cmd_validate_allowed_skips)

    p_test = sub.add_parser("verify-unity-test")
    p_test.add_argument("--xml", required=True)
    p_test.add_argument("--log", required=True)
    p_test.add_argument("--platform", required=True, choices=["EditMode", "PlayMode"])
    p_test.add_argument("--exit-code", required=True, type=int)
    p_test.add_argument("--assembly", action="append", default=[])
    p_test.add_argument("--filter", action="append", default=[])
    p_test.add_argument("--plan", default="")
    p_test.add_argument("--requirement", default="")
    p_test.add_argument("--allowed-skips", default="")
    p_test.add_argument("--evidence-dir", default="")
    p_test.add_argument("--argv-json", default="")
    p_test.add_argument("--tool-version", default="")
    p_test.add_argument("--run-id", default="")
    p_test.add_argument("--attempt", type=int, default=1)
    p_test.add_argument("--started-at", default="")
    p_test.set_defaults(func=cmd_verify_unity_test)

    p_player = sub.add_parser("verify-player-build")
    p_player.add_argument("--report", required=True)
    p_player.add_argument("--log", required=True)
    p_player.add_argument("--expected-run", default="")
    p_player.add_argument("--expected-target", default="")
    p_player.add_argument("--exit-code", required=True, type=int)
    p_player.add_argument("--plan", default="")
    p_player.add_argument("--requirement", default="")
    p_player.add_argument("--evidence-dir", default="")
    p_player.add_argument("--argv-json", default="")
    p_player.add_argument("--tool-version", default="")
    p_player.add_argument("--attempt", type=int, default=1)
    p_player.add_argument("--started-at", default="")
    p_player.set_defaults(func=cmd_verify_player_build)

    return parser


def main(argv: list[str] | None = None) -> int:
    parser = build_parser()
    try:
        args = parser.parse_args(argv)
    except SystemExit as ex:
        return int(ex.code) if isinstance(ex.code, int) else 2
    return int(args.func(args))


if __name__ == "__main__":
    sys.exit(main())
