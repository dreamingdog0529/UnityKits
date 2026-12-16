#!/usr/bin/env python3
"""Unity テスト・プレイヤービルド・Godot ヘッドレス検証の実行証跡検証器。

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
ZERO_SHA = "0" * 40

ALLOWED_SKIP_KEYS = frozenset({"platform", "assembly", "fullname", "parameterCase", "reason"})
WILDCARD_RE = re.compile(r"[*?]|(?:\.\*)")

# 共通ログ診断パターン（tools/check-candidate.py の正本と整合）
COMPILE_ERROR_RE = re.compile(
    r"(: error CS\d{4}:|Compilation failed|Scripts have compiler errors)"
)
WARNING_LINE_RE = re.compile(
    r"^(?P<file>.+?)\((?P<line>\d+)(?:,\d+)?\):\s*warning\s+(?P<code>[A-Z]+\d+)\s*:\s*(?P<msg>.*)$"
)
GENERIC_WARNING_RE = re.compile(
    r"\bwarning\s+(?P<code>(?:CS|UNT|CA|IDE|SYSLIB|IL|NU)\d+)\s*:\s*(?P<msg>.*)$"
)
GODOT_ERROR_RE = re.compile(
    r"(?m)(?:^|\s)(?:ERROR:|SCRIPT ERROR:|USER ERROR:|Unhandled exception|System\.\w+Exception:|\berror\s+CS\d{4}:)"
)
GODOT_WARNING_RE = re.compile(
    r"(?m)(?:^|\s)(?:WARNING:|USER WARNING:|\bwarning\s+(?:CS|CA|IDE|SYSLIB|NU)\d+:)"
)
GODOT_LEAK_RE = re.compile(
    r"(?i)(?:ObjectDB instances (?:were )?leaked|resources still in use at exit|RID allocations of type .+ were leaked)"
)

# 単純な完全名・クラス名・メソッド名フィルタとして機械照合できる文字集合
SIMPLE_FILTER_RE = re.compile(r"^[A-Za-z_][A-Za-z0-9_.+]*$")

# 秘密値・識別子になり得る引数をマスクするためのパターン（R25: serial 系を含む）
SECRET_ARG_RE = re.compile(r"(?i)(token|secret|password|passwd|apikey|api-key|auth|serial|license)")
SECRET_SHORT_FLAGS = frozenset({"-s"})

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


def is_strict_int(val: Any) -> bool:
    return isinstance(val, int) and not isinstance(val, bool)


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


def analyze_godot_log(log_text: str, check_leaks: bool = True) -> dict[str, list[str]]:
    errors: list[str] = []
    warnings: list[str] = []
    leaks: list[str] = []

    for idx, raw_line in enumerate(log_text.splitlines(), start=1):
        line = raw_line.strip()
        if not line:
            continue
        if GODOT_ERROR_RE.search(raw_line):
            errors.append(f"{idx}:{line[:200]}")
        elif check_leaks and GODOT_LEAK_RE.search(raw_line):
            leaks.append(f"{idx}:{line[:200]}")
        elif GODOT_WARNING_RE.search(raw_line):
            warnings.append(f"{idx}:{line[:200]}")

    return {"errors": errors, "warnings": warnings, "leaks": leaks}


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
            if SECRET_ARG_RE.search(k) or k in SECRET_SHORT_FLAGS:
                sanitized.append(f"{k}=***")
                continue
        if arg in SECRET_SHORT_FLAGS or (SECRET_ARG_RE.search(arg) and arg.startswith("-")):
            sanitized.append(arg)
            mask_next = True
            continue
        sanitized.append(arg)
    return sanitized


def parse_argv_json(argv_json: str) -> list[str]:
    if not argv_json:
        return []
    try:
        parsed = json.loads(argv_json)
        if isinstance(parsed, list):
            return sanitize_argv([str(x) for x in parsed])
    except Exception:
        pass
    return []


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


def check_git_plan_binding(plan_data: dict[str, Any], head: str, tree_sha: str) -> list[str]:
    errs: list[str] = []
    plan_head = str(plan_data.get("head") or "").strip()
    plan_tree = str(plan_data.get("tree") or "").strip()
    if not head or not tree_sha:
        errs.append("Git HEAD/tree を取得できないため plan と照合できない")
        return errs
    if plan_head and head != plan_head:
        errs.append(f"head SHA 不一致: plan={plan_head} actual={head}")
    if plan_tree and tree_sha != plan_tree:
        errs.append(f"tree SHA 不一致: plan={plan_tree} actual={tree_sha}")
    return errs


def parse_nunit_xml(
    xml_path: Path, platform: str
) -> tuple[dict[str, Any], list[tuple[LeafKey, str, str]], list[str]]:
    errors: list[str] = []
    tree = ET.parse(xml_path)
    root = tree.getroot()

    def get_required_int(elem: ET.Element, attr: str, ctx: str) -> int | None:
        val = elem.attrib.get(attr)
        if val is None:
            errors.append(f"{ctx}: 必須属性 {attr} が欠落している")
            return None
        try:
            parsed = int(val)
        except ValueError:
            errors.append(f"{ctx}: 属性 {attr} が整数でない: {val!r}")
            return None
        if parsed < 0:
            errors.append(f"{ctx}: 属性 {attr} が負数: {parsed}")
            return None
        return parsed

    root_result = (root.attrib.get("result") or "").strip()
    root_total = get_required_int(root, "total", "test-run")
    root_passed = get_required_int(root, "passed", "test-run")
    root_failed = get_required_int(root, "failed", "test-run")
    root_inconclusive = get_required_int(root, "inconclusive", "test-run")
    root_skipped = get_required_int(root, "skipped", "test-run")

    if (
        root_total is not None
        and root_passed is not None
        and root_failed is not None
        and root_inconclusive is not None
        and root_skipped is not None
    ):
        if root_total != root_passed + root_failed + root_inconclusive + root_skipped:
            errors.append(
                f"XML ルート件数不整合: total={root_total} != passed({root_passed})+failed({root_failed})+inconclusive({root_inconclusive})+skipped({root_skipped})"
            )

    leaves: list[tuple[LeafKey, str, str]] = []
    valid_results = {"Passed", "Failed", "Inconclusive", "Skipped"}
    count_attrs = ("total", "passed", "failed", "inconclusive", "skipped")

    def walk(elem: ET.Element, current_assembly: str) -> tuple[int, int, int, int]:
        asm = current_assembly
        if elem.tag == "test-suite":
            suite_type = elem.attrib.get("type", "")
            if suite_type == "Assembly":
                asm_name = elem.attrib.get("name") or elem.attrib.get("fullname") or ""
                asm = normalize_assembly_name(
                    Path(asm_name).name if "/" in asm_name or "\\" in asm_name else asm_name
                )

        if elem.tag == "test-case":
            res = (elem.attrib.get("result") or "").strip()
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
            suite_label = elem.attrib.get("fullname") or elem.attrib.get("name") or "(unnamed)"
            suite_result = (elem.attrib.get("result") or "").strip()
            if suite_result:
                if suite_result not in valid_results:
                    errors.append(f"未知の test-suite result: {suite_result!r} ({suite_label})")
                elif suite_result in ("Failed", "Inconclusive"):
                    errors.append(f"test-suite が不合格状態 ({suite_result}): {suite_label}")
                elif suite_result == "Skipped" and s == 0:
                    errors.append(
                        f"test-suite が Skipped 状態（leaf 未展開または suite 単位 skip）: {suite_label}"
                    )

            if any(a in elem.attrib for a in count_attrs):
                ctx = f"test-suite({suite_label})"
                st = get_required_int(elem, "total", ctx)
                sp = get_required_int(elem, "passed", ctx)
                sf = get_required_int(elem, "failed", ctx)
                si = get_required_int(elem, "inconclusive", ctx)
                ss = get_required_int(elem, "skipped", ctx)
                if (
                    st is not None
                    and sp is not None
                    and sf is not None
                    and si is not None
                    and ss is not None
                ):
                    if st != sp + sf + si + ss:
                        errors.append(f"suite 件数不整合 ({suite_label}): total={st}")
                    if (sp, sf, si, ss) != (p, f, inc, s):
                        errors.append(
                            f"suite と leaf 実件数の不整合 ({suite_label}): "
                            f"suite=({sp},{sf},{si},{ss}) leaves=({p},{f},{inc},{s})"
                        )
        return p, f, inc, s

    leaf_p, leaf_f, leaf_inc, leaf_s = walk(root, "")
    leaf_total = leaf_p + leaf_f + leaf_inc + leaf_s
    if (
        root_total is not None
        and root_passed is not None
        and root_failed is not None
        and root_inconclusive is not None
        and root_skipped is not None
    ):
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
    if "." in expr:
        if leaf.fullname.startswith(expr + ".") or leaf.fullname.endswith("." + expr):
            return True
        return False
    parts = leaf.fullname.split(".")
    if expr == parts[-1]:
        return True
    if len(parts) >= 2:
        class_part = parts[-2]
        if expr == class_part or expr in class_part.split("+"):
            return True
    return False


def load_plan_requirement(
    plan_path: Path, req_id: str, expected_kind: str | None = None
) -> tuple[dict[str, Any], dict[str, Any], str]:
    try:
        plan = json.loads(plan_path.read_text(encoding="utf-8"))
    except Exception as ex:
        raise ValueError(f"plan.json の読込に失敗: {plan_path}: {ex}") from ex
    if not isinstance(plan, dict) or plan.get("schema") != SCHEMA_VERSION:
        raise ValueError(f"plan.json の schema が不正: {plan_path}")
    for key in ("base", "head", "tree", "run"):
        val = plan.get(key)
        if not isinstance(val, str) or not val.strip() or val.strip() == ZERO_SHA:
            raise ValueError(f"plan.json の {key} が空または無効: {val!r}")
    reqs = plan.get("requirements")
    if not isinstance(reqs, list):
        raise ValueError("plan.json の requirements が配列でない")
    matched = [r for r in reqs if isinstance(r, dict) and r.get("id") == req_id]
    if len(matched) != 1:
        raise ValueError(
            f"plan.json 内で requirement id={req_id!r} が一意に見つからない (件数={len(matched)})"
        )
    req = matched[0]
    if expected_kind is not None and req.get("kind") != expected_kind:
        raise ValueError(
            f"requirement id={req_id!r} の kind が {expected_kind!r} でない: {req.get('kind')!r}"
        )
    return plan, req, sha256_file(plan_path)


def write_evidence_bundle(
    evidence_dir: Path,
    copied_files: dict[str, Path],
    extra_json_files: dict[str, Any],
    attempt_meta: dict[str, Any],
) -> None:
    evidence_dir.mkdir(parents=True, exist_ok=True)
    evidence_list: list[dict[str, str]] = []

    for dest_name, src_path in copied_files.items():
        if src_path is not None and src_path.is_file():
            dest_path = evidence_dir / dest_name
            if src_path.resolve() != dest_path.resolve():
                shutil.copy2(src_path, dest_path)
            evidence_list.append({"path": dest_name, "sha256": sha256_file(dest_path)})

    for dest_name, payload in extra_json_files.items():
        dest_path = evidence_dir / dest_name
        dest_path.write_text(
            json.dumps(payload, ensure_ascii=False, indent=2) + "\n", encoding="utf-8"
        )
        evidence_list.append({"path": dest_name, "sha256": sha256_file(dest_path)})

    attempt_meta["evidence"] = evidence_list
    attempt_path = evidence_dir / "attempt.json"
    attempt_path.write_text(
        json.dumps(attempt_meta, ensure_ascii=False, indent=2) + "\n", encoding="utf-8"
    )


def cmd_validate_allowed_skips(args: argparse.Namespace) -> int:
    try:
        entries = load_allowed_skips(Path(args.file))
    except ValueError as ex:
        print(f"check-engine-evidence: allowed-skips 入力不備: {ex}", file=sys.stderr)
        return 2
    print(f"check-engine-evidence: allowed-skips OK (count={len(entries)})")
    return 0


def cmd_init_attempt(args: argparse.Namespace) -> int:
    if not is_strict_int(args.attempt) or args.attempt < 1:
        print(f"check-engine-evidence: --attempt は正の整数である必要がある: {args.attempt!r}", file=sys.stderr)
        return 2

    scope = "local"
    plan_data: dict[str, Any] | None = None
    plan_sha256 = ""
    if args.plan or args.requirement:
        if not (args.plan and args.requirement):
            print("check-engine-evidence: --plan と --requirement は対で指定する必要がある", file=sys.stderr)
            return 2
        try:
            plan_data, _, plan_sha256 = load_plan_requirement(
                Path(args.plan), args.requirement, expected_kind=args.kind
            )
        except ValueError as ex:
            print(f"check-engine-evidence: plan 入力不備: {ex}", file=sys.stderr)
            return 2
        scope = "plan"

    head, tree_sha = git_head_and_tree()
    attempt_meta: dict[str, Any] = {
        "schema": SCHEMA_VERSION,
        "kind": args.kind,
        "scope": scope,
        "status": "running",
        "head": head,
        "tree": tree_sha,
        "run": (plan_data.get("run") if plan_data else "") or args.run_id or "",
        "id": args.requirement or "local",
        "attempt": args.attempt,
        "toolVersion": args.tool_version or "",
        "argv": parse_argv_json(args.argv_json),
        "exit": -1,
        "planSha256": plan_sha256,
        "startedAt": args.started_at or datetime.now(timezone.utc).isoformat(),
        "finishedAt": "",
        "passed": False,
        "failures": ["実行中（完了前に終了した場合は中断扱い）"],
        "evidence": [],
    }
    if args.platform:
        attempt_meta["platform"] = args.platform
    if args.expected_target:
        attempt_meta["expectedTarget"] = args.expected_target
    if args.assembly:
        attempt_meta["assemblies"] = [normalize_assembly_name(a) for a in args.assembly if a.strip()]
    if args.filter:
        attempt_meta["filters"] = [f.strip() for f in args.filter if f.strip()]

    ev_dir = Path(args.evidence_dir)
    ev_dir.mkdir(parents=True, exist_ok=True)
    (ev_dir / "attempt.json").write_text(
        json.dumps(attempt_meta, ensure_ascii=False, indent=2) + "\n", encoding="utf-8"
    )
    return 0


def cmd_finalize_interrupted(args: argparse.Namespace) -> int:
    ev_dir = Path(args.evidence_dir)
    ev_dir.mkdir(parents=True, exist_ok=True)
    attempt_path = ev_dir / "attempt.json"

    attempt_meta: dict[str, Any]
    if attempt_path.is_file():
        try:
            loaded = json.loads(attempt_path.read_text(encoding="utf-8"))
            attempt_meta = loaded if isinstance(loaded, dict) else {}
        except Exception:
            attempt_meta = {}
    else:
        attempt_meta = {}

    head, tree_sha = git_head_and_tree()
    attempt_meta.setdefault("schema", SCHEMA_VERSION)
    attempt_meta.setdefault("kind", args.kind or "unknown")
    attempt_meta.setdefault("scope", "local")
    attempt_meta.setdefault("head", head)
    attempt_meta.setdefault("tree", tree_sha)
    attempt_meta.setdefault("run", "")
    attempt_meta.setdefault("id", "local")
    attempt_meta.setdefault("attempt", 1)
    attempt_meta.setdefault("planSha256", "")

    copied_files: dict[str, Path] = {}
    for spec in args.file or []:
        if "=" not in spec:
            continue
        dest_name, src_str = spec.split("=", 1)
        dest_name = dest_name.strip()
        src_path = Path(src_str.strip())
        if dest_name and src_path.is_file():
            copied_files[dest_name] = src_path

    reason = args.reason or f"実行が中断または事後検証前に終了した (exit={args.exit_code})"
    attempt_meta["status"] = "interrupted"
    attempt_meta["exit"] = args.exit_code
    attempt_meta["finishedAt"] = datetime.now(timezone.utc).isoformat()
    attempt_meta["passed"] = False
    attempt_meta["failures"] = [reason]

    write_evidence_bundle(ev_dir, copied_files, {}, attempt_meta)
    return 0


def cmd_verify_unity_test(args: argparse.Namespace) -> int:
    if not is_strict_int(args.attempt) or args.attempt < 1:
        print(f"check-engine-evidence: --attempt は正の整数である必要がある: {args.attempt!r}", file=sys.stderr)
        return 2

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
            plan_data, req_data, plan_sha256 = load_plan_requirement(
                Path(args.plan), args.requirement, expected_kind="unity-test"
            )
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
    head, tree_sha = git_head_and_tree()
    if scope == "plan" and plan_data is not None:
        failures.extend(check_git_plan_binding(plan_data, head, tree_sha))

    # R44: Unity 生ログ欠落・空ファイルを警告 0 件として合格させない
    if not log_path.is_file():
        failures.append(f"unity.log が存在しない: {log_path}")
        log_text = ""
    else:
        log_text = log_path.read_text(encoding="utf-8", errors="replace")
        if not log_text.strip():
            failures.append("unity.log が空である")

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

    if not xml_path.is_file() or xml_path.stat().st_size == 0:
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
                    # N51: 許可 skip の XML 実理由と登録理由を照合
                    expected_reason = allowed_skips[leaf].strip()
                    actual_reason = msg.strip()
                    if not actual_reason:
                        failures.append(f"許可 skip の XML 理由が空である: {leaf.label()}")
                    elif expected_reason not in actual_reason:
                        failures.append(
                            f"許可 skip の XML 理由が登録理由と不一致: {leaf.label()} "
                            f"(expected={expected_reason!r}, actual={actual_reason!r})"
                        )
                    else:
                        allowed_skip_hits.append(leaf)
                else:
                    unexpected_skips.append(leaf)
                    failures.append(f"予定外 skip: {leaf.label()}")
            elif res == "Passed":
                if leaf in allowed_skips:
                    stale_allowed_skips.append(leaf)
                    failures.append(f"許可 skip が Passed になっており一覧が陳腐化している: {leaf.label()}")

        # R45: 許可 skip の leaf 自体が実行結果から消滅している陳腐化を検出
        for allowed_leaf in allowed_skips:
            if allowed_leaf in seen_leaves:
                continue
            if scope == "plan":
                in_scope = True
            else:
                in_scope = (
                    allowed_leaf.platform == platform
                    and (not req_assemblies or allowed_leaf.assembly in req_assemblies)
                    and (
                        not req_filters
                        or any(
                            SIMPLE_FILTER_RE.match(flt) and matches_simple_filter(allowed_leaf, flt)
                            for flt in req_filters
                        )
                    )
                )
            if in_scope:
                stale_allowed_skips.append(allowed_leaf)
                failures.append(
                    f"許可 skip の leaf が実行結果に存在せず陳腐化している: {allowed_leaf.label()}"
                )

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

            # N52: plan 経路でも filters の一致および各 filter と実行 leaf の対応を検証
            plan_filters = [str(f).strip() for f in (req_data.get("filters") or []) if str(f).strip()]
            if sorted(set(plan_filters)) != sorted(set(req_filters)):
                failures.append(
                    f"filter 引数不一致: plan={sorted(set(plan_filters))} actual={sorted(set(req_filters))}"
                )

            for flt in req_filters:
                if not SIMPLE_FILTER_RE.match(flt):
                    failures.append(f"正規表現・否定・複合フィルタは自動照合を許可しない: {flt}")
                elif not any(
                    matches_simple_filter(lk, flt) and res == "Passed"
                    for lk, res in seen_leaves.items()
                ):
                    failures.append(f"指定 filter に一致する Passed テストがない: {flt}")

            if req_filters and all(SIMPLE_FILTER_RE.match(flt) for flt in req_filters):
                for lk in seen_leaves:
                    if not any(matches_simple_filter(lk, flt) for flt in req_filters):
                        failures.append(f"指定 filter に一致しない leaf が実行された: {lk.label()}")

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

            if req_filters and all(SIMPLE_FILTER_RE.match(flt) for flt in req_filters):
                for lk in seen_leaves:
                    if not any(matches_simple_filter(lk, flt) for flt in req_filters):
                        failures.append(f"指定 filter に一致しない leaf が実行された: {lk.label()}")

    argv_list = parse_argv_json(args.argv_json)
    verdict_ok = len(failures) == 0
    attempt_meta = {
        "schema": SCHEMA_VERSION,
        "kind": "unity-test",
        "scope": scope,
        "status": "completed",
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

    asm_note = ",".join(sorted(observed_assemblies)) if observed_assemblies else "(none)"
    print(
        f"check-engine-evidence: OK (scope={scope}, platform={platform}, assemblies={asm_note}, "
        f"total={summary['total']}, passed={summary['passed']}, allowedSkipped={summary['allowedSkipped']}, "
        f"warnings={warnings_info['total']})"
    )
    return 0


def cmd_verify_player_build(args: argparse.Namespace) -> int:
    if not is_strict_int(args.attempt) or args.attempt < 1:
        print(f"check-engine-evidence: --attempt は正の整数である必要がある: {args.attempt!r}", file=sys.stderr)
        return 2

    report_path = Path(args.report)
    log_path = Path(args.log)
    exit_code = args.exit_code
    expected_run = args.expected_run or ""
    expected_target = (args.expected_target or "").strip()

    scope = "local"
    plan_data: dict[str, Any] | None = None
    req_data: dict[str, Any] | None = None
    plan_sha256 = ""
    failures: list[str] = []

    if args.plan or args.requirement:
        if not (args.plan and args.requirement):
            print("check-engine-evidence: --plan と --requirement は対で指定する必要がある", file=sys.stderr)
            return 2
        try:
            plan_data, req_data, plan_sha256 = load_plan_requirement(
                Path(args.plan), args.requirement, expected_kind="player-build"
            )
        except ValueError as ex:
            print(f"check-engine-evidence: plan 入力不備: {ex}", file=sys.stderr)
            return 2
        scope = "plan"
        # R46: plan の target を環境変数・CLI 引数で上書きさせない
        plan_target = str(req_data.get("target") or "").strip()
        if not plan_target:
            print("check-engine-evidence: plan 入力不備: requirement.target が空", file=sys.stderr)
            return 2
        if expected_target and expected_target != plan_target:
            failures.append(
                f"expected-target が plan の target と不一致（上書き不可）: plan={plan_target!r} actual={expected_target!r}"
            )
        expected_target = plan_target

    head, tree_sha = git_head_and_tree()
    if scope == "plan" and plan_data is not None:
        failures.extend(check_git_plan_binding(plan_data, head, tree_sha))

    # R44: Unity 生ログ欠落・空ファイルを警告 0 件として合格させない
    if not log_path.is_file():
        failures.append(f"unity.log が存在しない: {log_path}")
        log_text = ""
    else:
        log_text = log_path.read_text(encoding="utf-8", errors="replace")
        if not log_text.strip():
            failures.append("unity.log が空である")

    warnings_info = analyze_log_warnings(log_text)

    if warnings_info["compileErrors"]:
        failures.append(f"コンパイルエラーが {len(warnings_info['compileErrors'])} 件ある")
    if warnings_info["own"]:
        failures.append(f"自前コードの警告が {len(warnings_info['own'])} 件ある")
    if warnings_info["unknown"]:
        failures.append(f"帰属不明の警告が {len(warnings_info['unknown'])} 件ある")

    if exit_code != 0:
        failures.append(f"Unity 終了コードが非 0 ({exit_code})")

    # N53: 空 JSON オブジェクト {} をスキップさせず、bool の整数扱いを拒否する
    report_data: dict[str, Any] | None = None
    if not report_path.is_file() or report_path.stat().st_size == 0:
        failures.append("PlayerBuildCheck レポートが生成されていない")
    else:
        try:
            parsed = json.loads(report_path.read_text(encoding="utf-8"))
            if not isinstance(parsed, dict):
                raise ValueError("JSON オブジェクトでない")
            report_data = parsed
        except Exception as ex:
            failures.append(f"PlayerBuildCheck レポートの解析に失敗: {ex}")

    if report_data is not None:
        req_keys = {"run", "target", "result", "errors", "warnings"}
        missing = req_keys - set(report_data.keys())
        if missing:
            failures.append(f"PlayerBuildCheck レポート必須キー不足: {sorted(missing)}")
        else:
            raw_run = report_data.get("run")
            raw_target = report_data.get("target")
            raw_result = report_data.get("result")
            actual_errors = report_data.get("errors")
            actual_warnings = report_data.get("warnings")

            if not isinstance(raw_run, str) or not raw_run.strip():
                failures.append(f"レポートの run が空または文字列でない: {raw_run!r}")
            elif expected_run and raw_run != expected_run:
                failures.append(f"試行 run 不一致: expected={expected_run!r} actual={raw_run!r}")

            if not isinstance(raw_target, str) or not raw_target.strip():
                failures.append(f"レポートの target が空または文字列でない: {raw_target!r}")
            elif expected_target and raw_target != expected_target:
                failures.append(f"BuildTarget 不一致: expected={expected_target!r} actual={raw_target!r}")

            if not isinstance(raw_result, str) or raw_result != "Succeeded":
                failures.append(f"BuildResult が Succeeded でない: {raw_result!r}")

            if not is_strict_int(actual_errors) or actual_errors != 0:
                failures.append(f"BuildReport errors が 0 でない: {actual_errors!r}")
            if not is_strict_int(actual_warnings) or actual_warnings < 0:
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

    argv_list = parse_argv_json(args.argv_json)
    verdict_ok = len(failures) == 0
    attempt_meta = {
        "schema": SCHEMA_VERSION,
        "kind": "player-build",
        "scope": scope,
        "status": "completed",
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
        "player": report_data if report_data is not None else {},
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

    rep = report_data or {}
    print(
        f"check-engine-evidence: OK (scope={scope}, kind=player-build, "
        f"target={rep.get('target', '')}, errors={rep.get('errors', 0)}, "
        f"warnings={rep.get('warnings', 0)})"
    )
    return 0


def cmd_verify_godot_test(args: argparse.Namespace) -> int:
    if not is_strict_int(args.attempt) or args.attempt < 1:
        print(f"check-engine-evidence: --attempt は正の整数である必要がある: {args.attempt!r}", file=sys.stderr)
        return 2

    build_log = Path(args.build_log)
    run_log = Path(args.run_log)
    results_json = Path(args.results_json)
    build_status = args.build_status
    godot_status = args.godot_status
    timed_out = args.timed_out != 0
    actual_filters = [f.strip() for f in (args.filter or []) if f.strip()]
    project_name = (args.project or "sandbox-godot/SandboxGodot.csproj").strip()

    scope = "local"
    plan_data: dict[str, Any] | None = None
    req_data: dict[str, Any] | None = None
    plan_sha256 = ""
    plan_filters: list[str] = []
    required_cases: list[str] = []
    failures: list[str] = []

    if args.plan or args.requirement:
        if not (args.plan and args.requirement):
            print("check-engine-evidence: --plan と --requirement は対で指定する必要がある", file=sys.stderr)
            return 2
        try:
            plan_data, req_data, plan_sha256 = load_plan_requirement(
                Path(args.plan), args.requirement, expected_kind="godot-test"
            )
        except ValueError as ex:
            print(f"check-engine-evidence: plan 入力不備: {ex}", file=sys.stderr)
            return 2
        scope = "plan"
        if isinstance(req_data.get("project"), str) and req_data["project"].strip():
            project_name = req_data["project"].strip()
        if isinstance(req_data.get("filters"), list):
            plan_filters = [str(x).strip() for x in req_data["filters"] if str(x).strip()]
        if isinstance(req_data.get("requiredCases"), list):
            required_cases = [str(x) for x in req_data["requiredCases"]]
        if not required_cases:
            print("check-engine-evidence: plan 入力不備: requirement.requiredCases が空", file=sys.stderr)
            return 2
        if sorted(set(plan_filters)) != sorted(set(actual_filters)):
            failures.append(
                f"filter 引数不一致: plan={sorted(set(plan_filters))} actual={sorted(set(actual_filters))}"
            )

    head, tree_sha = git_head_and_tree()
    if scope == "plan" and plan_data is not None:
        failures.extend(check_git_plan_binding(plan_data, head, tree_sha))

    effective_exit = build_status if build_status != 0 else godot_status
    summary: dict[str, Any] = {
        "total": 0,
        "passed": 0,
        "failed": 0,
        "elapsedMs": 0.0,
        "buildMs": args.build_ms,
        "headlessMs": args.run_ms,
        "caseNames": [],
    }

    # build.log の存在・非空・診断検査
    if not build_log.is_file():
        failures.append(f"build.log が存在しない: {build_log}")
    else:
        build_text = build_log.read_text(encoding="utf-8", errors="replace")
        if not build_text.strip():
            failures.append("build.log が空である")
        else:
            bdiag = analyze_godot_log(build_text, check_leaks=False)
            if bdiag["errors"]:
                failures.append(f"build.log にエラー出力を検出 ({len(bdiag['errors'])} 件)")
            if bdiag["warnings"]:
                failures.append(f"build.log に警告出力を検出 ({len(bdiag['warnings'])} 件)")

    if build_status != 0:
        failures.append(f"sandbox-godot のビルドに失敗 (exit={build_status})")
    else:
        if timed_out:
            failures.append(
                f"Godot ヘッドレス実行がタイムアウト ({args.timeout_sec}s, exit={godot_status})"
            )

        # N55: godot.log の欠落・空・一般 ERROR/WARNING/リーク文の網羅検出
        if not run_log.is_file():
            failures.append(f"godot.log が存在しない: {run_log}")
        else:
            run_text = run_log.read_text(encoding="utf-8", errors="replace")
            if not run_text.strip():
                failures.append("godot.log が空である")
            else:
                rdiag = analyze_godot_log(run_text, check_leaks=True)
                if rdiag["errors"]:
                    failures.append(
                        f"Godot 実行ログにエラーを検出 ({len(rdiag['errors'])} 件)"
                    )
                    for line in rdiag["errors"][:20]:
                        print(line, file=sys.stderr)
                if rdiag["leaks"]:
                    failures.append(
                        f"Godot 実行ログにリークを検出 ({len(rdiag['leaks'])} 件)"
                    )
                    for line in rdiag["leaks"][:20]:
                        print(line, file=sys.stderr)
                if rdiag["warnings"]:
                    failures.append(
                        f"Godot 実行ログに警告を検出 ({len(rdiag['warnings'])} 件)"
                    )
                    for line in rdiag["warnings"][:20]:
                        print(line, file=sys.stderr)

        if not results_json.is_file() or results_json.stat().st_size == 0:
            if godot_status == 0:
                failures.append(
                    f"結果 JSON が生成されなかった（--quit-after {args.quit_after} 到達による途中終了の可能性）"
                )
            else:
                failures.append(f"結果 JSON が生成されなかった (exit={godot_status})")
            if run_log.is_file():
                tail_lines = run_log.read_text(encoding="utf-8", errors="replace").splitlines()[-40:]
                for line in tail_lines:
                    print(line, file=sys.stderr)
        else:
            try:
                data = json.loads(results_json.read_text(encoding="utf-8"))
            except Exception as ex:
                failures.append(f"結果 JSON の解析に失敗: {ex}")
                data = None

            if data is not None:
                if not isinstance(data, dict):
                    failures.append("結果 JSON のルートがオブジェクトでない")
                else:
                    reported_total = data.get("Total")
                    reported_passed = data.get("Passed")
                    reported_failed = data.get("Failed")
                    elapsed_raw = data.get("ElapsedMs", 0.0)
                    cases = data.get("Cases")

                    if not (
                        is_strict_int(reported_total)
                        and is_strict_int(reported_passed)
                        and is_strict_int(reported_failed)
                    ):
                        failures.append(
                            f"Total/Passed/Failed が整数でない: Total={reported_total!r}, Passed={reported_passed!r}, Failed={reported_failed!r}"
                        )

                    if not isinstance(cases, list):
                        failures.append("Cases が配列でない")
                        cases = []

                    recalc_passed = 0
                    recalc_failed = 0
                    seen_names: set[str] = set()
                    case_map: dict[str, bool] = {}

                    for idx, item in enumerate(cases):
                        if not isinstance(item, dict):
                            failures.append(f"Cases[{idx}] がオブジェクトでない")
                            continue
                        name = item.get("Name")
                        passed_flag = item.get("Passed")
                        if not isinstance(name, str) or not name.strip():
                            failures.append(f"Cases[{idx}].Name が空または文字列でない")
                            continue
                        if not isinstance(passed_flag, bool):
                            failures.append(
                                f"Cases[{idx}].Passed ({name}) が真偽値でない: {passed_flag!r}"
                            )
                            continue
                        if name in seen_names:
                            failures.append(f"Cases に重複ケース名がある: {name}")
                            continue
                        seen_names.add(name)
                        case_map[name] = passed_flag
                        if passed_flag:
                            recalc_passed += 1
                        else:
                            recalc_failed += 1
                            err_msg = item.get("Error") or ""
                            print(f"FAIL {name}: {err_msg}", file=sys.stderr)

                    recalc_total = recalc_passed + recalc_failed
                    try:
                        elapsed_ms = float(elapsed_raw)
                    except Exception:
                        elapsed_ms = 0.0

                    summary["total"] = recalc_total
                    summary["passed"] = recalc_passed
                    summary["failed"] = recalc_failed
                    summary["elapsedMs"] = round(elapsed_ms, 1)
                    summary["caseNames"] = sorted(seen_names)

                    if (
                        is_strict_int(reported_total)
                        and is_strict_int(reported_passed)
                        and is_strict_int(reported_failed)
                    ):
                        if reported_total != reported_passed + reported_failed:
                            failures.append(
                                f"集計不整合: Total({reported_total}) != Passed({reported_passed}) + Failed({reported_failed})"
                            )
                        if (reported_total, reported_passed, reported_failed) != (
                            recalc_total,
                            recalc_passed,
                            recalc_failed,
                        ):
                            failures.append(
                                f"Cases 再集計とヘッダ集計の不整合: reported=({reported_total},{reported_passed},{reported_failed}) "
                                f"recalc=({recalc_total},{recalc_passed},{recalc_failed})"
                            )

                    if recalc_total == 0:
                        failures.append(
                            "実行されたテストが 0 件のため失敗扱いとする（--filter を確認）"
                        )

                    if recalc_failed > 0:
                        failures.append(
                            f"テスト失敗 (total={recalc_total}, passed={recalc_passed}, failed={recalc_failed})"
                        )

                    if actual_filters and seen_names:
                        for name in sorted(seen_names):
                            low_name = name.lower()
                            if not any(f.lower() in low_name for f in actual_filters):
                                failures.append(f"フィルタ不一致のケースが実行された: {name}")
                        for flt in actual_filters:
                            low_f = flt.lower()
                            if not any(low_f in name.lower() for name in seen_names):
                                failures.append(f"指定フィルタに一致するケースが 0 件: {flt}")

                    for req_case in required_cases:
                        if req_case not in case_map:
                            failures.append(f"必須ケースが欠落している: {req_case}")
                        elif not case_map[req_case]:
                            failures.append(f"必須ケースが失敗している: {req_case}")

        if godot_status != 0 and not timed_out:
            failures.append(f"Godot 終了コードが非 0 ({godot_status})")

    argv_list = parse_argv_json(args.argv_json)
    verdict_ok = len(failures) == 0
    attempt_meta: dict[str, Any] = {
        "schema": SCHEMA_VERSION,
        "kind": "godot-test",
        "scope": scope,
        "status": "completed",
        "head": head,
        "tree": tree_sha,
        "run": (plan_data.get("run") if plan_data else "") or args.run_id or "",
        "id": args.requirement or "local",
        "attempt": args.attempt,
        "project": project_name,
        "filters": actual_filters,
        "toolVersion": args.tool_version or "",
        "argv": argv_list,
        "exit": effective_exit,
        "planSha256": plan_sha256,
        "startedAt": args.started_at or "",
        "finishedAt": datetime.now(timezone.utc).isoformat(),
        "passed": verdict_ok,
        "failures": failures,
        "summary": summary,
    }

    if args.evidence_dir:
        try:
            write_evidence_bundle(
                Path(args.evidence_dir),
                {
                    "build.log": build_log,
                    "godot.log": run_log,
                    "results.json": results_json,
                },
                {},
                attempt_meta,
            )
        except Exception as ex:
            print(f"check-godot-tests: 証跡出力に失敗した: {ex}", file=sys.stderr)
            return 1

    if not verdict_ok:
        for msg in failures[:20]:
            print(f"check-godot-tests: FAIL: {msg}", file=sys.stderr)
        return 1

    # N50: 最終成功行に scope と対象単位（id / project / filters）を明示する
    filters_note = ",".join(actual_filters) if actual_filters else "(all)"
    print(
        f"check-godot-tests: OK (scope={scope}, id={args.requirement or 'local'}, "
        f"project={project_name}, filters={filters_note}, "
        f"total={summary['total']}, passed={summary['passed']}, "
        f"failed={summary['failed']}, build={args.build_ms}ms, "
        f"headless={args.run_ms}ms, test={summary['elapsedMs']:.1f}ms)"
    )
    return 0


def build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(description="Unity / Godot 実行証跡検証器")
    sub = parser.add_subparsers(dest="command", required=True)

    p_skip = sub.add_parser("validate-allowed-skips")
    p_skip.add_argument("--file", required=True)
    p_skip.set_defaults(func=cmd_validate_allowed_skips)

    p_init = sub.add_parser("init-attempt")
    p_init.add_argument("--kind", required=True, choices=["unity-test", "player-build", "godot-test"])
    p_init.add_argument("--evidence-dir", required=True)
    p_init.add_argument("--plan", default="")
    p_init.add_argument("--requirement", default="")
    p_init.add_argument("--run-id", default="")
    p_init.add_argument("--attempt", type=int, default=1)
    p_init.add_argument("--started-at", default="")
    p_init.add_argument("--argv-json", default="")
    p_init.add_argument("--tool-version", default="")
    p_init.add_argument("--platform", default="")
    p_init.add_argument("--expected-target", default="")
    p_init.add_argument("--assembly", action="append", default=[])
    p_init.add_argument("--filter", action="append", default=[])
    p_init.set_defaults(func=cmd_init_attempt)

    p_fin = sub.add_parser("finalize-interrupted")
    p_fin.add_argument("--evidence-dir", required=True)
    p_fin.add_argument("--kind", default="")
    p_fin.add_argument("--exit-code", required=True, type=int)
    p_fin.add_argument("--reason", default="")
    p_fin.add_argument("--file", action="append", default=[])
    p_fin.set_defaults(func=cmd_finalize_interrupted)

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

    p_godot = sub.add_parser("verify-godot-test")
    p_godot.add_argument("--build-log", required=True)
    p_godot.add_argument("--run-log", required=True)
    p_godot.add_argument("--results-json", required=True)
    p_godot.add_argument("--build-status", required=True, type=int)
    p_godot.add_argument("--godot-status", required=True, type=int)
    p_godot.add_argument("--timed-out", type=int, default=0)
    p_godot.add_argument("--build-ms", type=int, default=0)
    p_godot.add_argument("--run-ms", type=int, default=0)
    p_godot.add_argument("--quit-after", type=int, default=600)
    p_godot.add_argument("--timeout-sec", type=int, default=60)
    p_godot.add_argument("--project", default="sandbox-godot/SandboxGodot.csproj")
    p_godot.add_argument("--filter", action="append", default=[])
    p_godot.add_argument("--plan", default="")
    p_godot.add_argument("--requirement", default="")
    p_godot.add_argument("--evidence-dir", default="")
    p_godot.add_argument("--argv-json", default="")
    p_godot.add_argument("--tool-version", default="")
    p_godot.add_argument("--run-id", default="")
    p_godot.add_argument("--attempt", type=int, default=1)
    p_godot.add_argument("--started-at", default="")
    p_godot.set_defaults(func=cmd_verify_godot_test)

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
