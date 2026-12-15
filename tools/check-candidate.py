#!/usr/bin/env python3
"""変更差分に基づく検証計画（plan.json）生成および証跡束の最終検証器。

CLI:
  python3 tools/check-candidate.py plan --base <BASE> --head <HEAD> --out <UK_PLAN> \
      [--allowed-skips <path>] [--run <id>] [--baseline-xml <path>...]
  python3 tools/check-candidate.py verify --plan <UK_PLAN> --evidence <UK_EVIDENCE>

exit code:
  0: 確認済み
  1: 不成立（検証失敗・要件欠落・SHA不一致・改ざん等）
  2: 入力不備（引数不正・Git基点不足・未分類パス・必須一覧空・スキーマ不正等）
"""

from __future__ import annotations

import argparse
from dataclasses import dataclass, field
from datetime import datetime, timezone
import fnmatch
import hashlib
import json
from pathlib import Path
import re
import subprocess
import sys
from typing import Any
import xml.etree.ElementTree as ET


SCHEMA_VERSION = 1
ALLOWED_SKIP_KEYS = frozenset({"platform", "assembly", "fullname", "parameterCase", "reason"})
WILDCARD_RE = re.compile(r"[*?]|(?:\.\*)")
ZERO_SHA = "0" * 40

# C# テスト宣言走査用パターン
CS_NAMESPACE_RE = re.compile(r"^\s*namespace\s+([A-Za-z_][A-Za-z0-9_.]*)\s*(;|\{)?")
CS_TYPE_RE = re.compile(
    r"\b(?:public|internal|private|protected|sealed|static|partial|abstract|readonly|ref|\s)*"
    r"\b(class|struct|record)\s+([A-Za-z_][A-Za-z0-9_]*)"
)
CS_METHOD_RE = re.compile(
    r"\b(?:public|internal|private|protected)\s+"
    r"(?:(?:static|virtual|override|sealed|async|new|unsafe|extern)\s+)*"
    r"[A-Za-z_][A-Za-z0-9_<>,.\[\]? ]*\s+"
    r"([A-Za-z_][A-Za-z0-9_]*)\s*(?:<[^>]+>)?\s*\("
)
TEST_ATTR_RE = re.compile(
    r"\[\s*(?:(?:global::)?(?:NUnit\.Framework\.|UnityEngine\.TestTools\.))?"
    r"(Test|UnityTest|TestCase|TestCaseSource|Theory)\b(?:\s*\(([^)]*)\))?"
)
GUID_LINE_RE = re.compile(r"^guid:\s*([0-9a-fA-F]+)\s*$", re.MULTILINE)
GODOT_CASE_NAME_RE = re.compile(r'\bCaseName\s*=\s*"([^"]+)"')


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


@dataclass
class CsprojInfo:
    path: str
    directory: str
    is_test: bool
    enable_default_compile_items: bool
    project_references: list[str] = field(default_factory=list)
    compile_patterns: list[str] = field(default_factory=list)


@dataclass
class AsmdefInfo:
    name: str
    path: str
    directory: str
    kit: str
    package_root: str
    references: list[str]
    include_platforms: list[str]
    define_constraints: list[str]
    is_editor_only: bool
    is_test: bool
    platform: str  # "EditMode" | "PlayMode" | ""
    has_test_methods: bool = False


def sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as f:
        for chunk in iter(lambda: f.read(65536), b""):
            h.update(chunk)
    return h.hexdigest()


def to_posix(rel: str | Path) -> str:
    s = str(rel).replace("\\", "/")
    while s.startswith("./"):
        s = s[2:]
    return s.rstrip("/")


def normalize_assembly_name(name: str) -> str:
    cleaned = name.strip()
    if cleaned.lower().endswith(".dll"):
        cleaned = cleaned[:-4]
    return cleaned


def is_strict_int(val: Any) -> bool:
    return isinstance(val, int) and not isinstance(val, bool)


def resolve_relative_posix(base_dir: str, rel_ref: str) -> str:
    parts = [p for p in base_dir.split("/") if p] + [p for p in rel_ref.replace("\\", "/").split("/") if p]
    stack: list[str] = []
    for part in parts:
        if part == ".":
            continue
        if part == "..":
            if stack:
                stack.pop()
        else:
            stack.append(part)
    return "/".join(stack)


def run_git(repo_root: Path, args: list[str]) -> str:
    proc = subprocess.run(
        ["git", "-C", str(repo_root), *args],
        capture_output=True,
        text=True,
        check=False,
    )
    if proc.returncode != 0:
        err = proc.stderr.strip() or proc.stdout.strip()
        raise ValueError(f"git {' '.join(args)} に失敗: {err}")
    return proc.stdout.strip()


def resolve_git_commit(repo_root: Path, rev: str, label: str) -> str:
    cleaned = (rev or "").strip()
    if not cleaned or cleaned == ZERO_SHA:
        raise ValueError(f"{label} が未指定または無効なゼロ SHA: {rev!r}")
    return run_git(repo_root, ["rev-parse", "--verify", f"{cleaned}^{{commit}}"])


def get_changed_paths(repo_root: Path, base_sha: str, head_sha: str) -> list[str]:
    out = run_git(repo_root, ["diff", "--name-status", "-M", base_sha, head_sha])
    paths: set[str] = set()
    for line in out.splitlines():
        if not line.strip():
            continue
        cols = line.split("\t")
        if len(cols) < 2:
            continue
        status = cols[0]
        if (status.startswith("R") or status.startswith("C")) and len(cols) >= 3:
            paths.add(to_posix(cols[1]))
            paths.add(to_posix(cols[2]))
        else:
            paths.add(to_posix(cols[1]))
    return sorted(p for p in paths if p)


def load_allowed_skips(path: Path) -> list[dict[str, str]]:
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

    seen: set[LeafKey] = set()
    validated: list[dict[str, str]] = []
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
        platform = entry["platform"].strip()
        assembly = normalize_assembly_name(entry["assembly"])
        fullname = entry["fullname"].strip()
        param_case = entry["parameterCase"]
        if not platform or not assembly or not fullname:
            raise ValueError(f"{ctx}: platform/assembly/fullname が空")
        lk = LeafKey(platform=platform, assembly=assembly, fullname=fullname, parameter_case=param_case)
        if lk in seen:
            raise ValueError(f"{ctx}: 重複エントリ: {lk.label()}")
        seen.add(lk)
        validated.append(
            {
                "platform": platform,
                "assembly": assembly,
                "fullname": fullname,
                "parameterCase": param_case,
                "reason": reason,
            }
        )
    return validated


def strip_cs_comments(source: str) -> str:
    """C# ソースのコメントを除去しつつ文字列リテラルは保持する。"""
    out: list[str] = []
    i = 0
    n = len(source)
    while i < n:
        ch = source[i]
        nxt = source[i + 1] if i + 1 < n else ""
        if ch == "/" and nxt == "/":
            i += 2
            while i < n and source[i] != "\n":
                i += 1
            continue
        if ch == "/" and nxt == "*":
            i += 2
            while i + 1 < n and not (source[i] == "*" and source[i + 1] == "/"):
                if source[i] == "\n":
                    out.append("\n")
                i += 1
            i += 2
            continue
        if ch == "@" and nxt == '"':
            out.append('@"')
            i += 2
            while i < n:
                if source[i] == '"':
                    if i + 1 < n and source[i + 1] == '"':
                        out.append('""')
                        i += 2
                        continue
                    out.append('"')
                    i += 1
                    break
                out.append(source[i])
                i += 1
            continue
        if ch == '"':
            out.append('"')
            i += 1
            while i < n:
                if source[i] == "\\" and i + 1 < n:
                    out.append(source[i : i + 2])
                    i += 2
                    continue
                out.append(source[i])
                if source[i] == '"':
                    i += 1
                    break
                i += 1
            continue
        if ch == "'":
            out.append("'")
            i += 1
            while i < n:
                if source[i] == "\\" and i + 1 < n:
                    out.append(source[i : i + 2])
                    i += 2
                    continue
                out.append(source[i])
                if source[i] == "'":
                    i += 1
                    break
                i += 1
            continue
        out.append(ch)
        i += 1
    return "".join(out)


def iter_braces_outside_strings(line: str) -> list[str]:
    """文字列・文字リテラル外の '{' / '}' のみを順に返す。"""
    braces: list[str] = []
    i = 0
    n = len(line)
    while i < n:
        ch = line[i]
        if ch == '"':
            i += 1
            while i < n:
                if line[i] == "\\" and i + 1 < n:
                    i += 2
                    continue
                if line[i] == '"':
                    i += 1
                    break
                i += 1
            continue
        if ch == "'":
            i += 1
            while i < n:
                if line[i] == "\\" and i + 1 < n:
                    i += 2
                    continue
                if line[i] == "'":
                    i += 1
                    break
                i += 1
            continue
        if ch in ("{", "}"):
            braces.append(ch)
        i += 1
    return braces


def extract_leaves_from_cs(source: str, platform: str, assembly: str) -> list[LeafKey]:
    """C# テストソースから NUnit テスト leaf 宣言を抽出する。"""
    cleaned = strip_cs_comments(source)
    lines = cleaned.splitlines()

    brace_depth = 0
    file_scoped_ns: str | None = None
    ns_stack: list[tuple[str, int]] = []
    type_stack: list[tuple[str, int, bool]] = []  # (name, open_depth, is_abstract)

    pending_attrs: list[tuple[str, str]] = []
    pending_ns: str | None = None
    pending_type: tuple[str, bool] | None = None
    leaves: list[LeafKey] = []
    seen: set[LeafKey] = set()

    for raw_line in lines:
        line = raw_line.strip()
        if not line:
            continue

        # 属性の収集
        if line.startswith("["):
            for m in TEST_ATTR_RE.finditer(line):
                attr_name = m.group(1)
                attr_arg = (m.group(2) or "").strip()
                pending_attrs.append((attr_name, attr_arg))
            # 同一行にメソッド宣言がない場合は次の行へ
            if line.endswith("]"):
                continue

        # namespace 宣言
        ns_match = CS_NAMESPACE_RE.search(line)
        if ns_match:
            ns_name = ns_match.group(1)
            delim = ns_match.group(2)
            if delim == ";":
                file_scoped_ns = ns_name
            else:
                pending_ns = ns_name

        # 型宣言
        type_match = CS_TYPE_RE.search(line)
        if type_match and not line.startswith("using ") and "(" not in line.split(type_match.group(2), 1)[0]:
            type_name = type_match.group(2)
            is_abstract = bool(re.search(r"\babstract\b", line.split(type_name, 1)[0]))
            pending_type = (type_name, is_abstract)
            pending_attrs.clear()

        # メソッド宣言（直前にテスト属性がある場合）
        if pending_attrs and not type_match:
            meth_match = CS_METHOD_RE.search(line)
            if meth_match:
                method_name = meth_match.group(1)
                if type_stack and not any(is_abs for _, _, is_abs in type_stack):
                    ns_parts: list[str] = []
                    if file_scoped_ns:
                        ns_parts.append(file_scoped_ns)
                    ns_parts.extend(n for n, _ in ns_stack)
                    ns_prefix = ".".join(ns_parts)
                    cls_chain = "+".join(t for t, _, _ in type_stack)
                    fullname = f"{ns_prefix}.{cls_chain}.{method_name}" if ns_prefix else f"{cls_chain}.{method_name}"

                    test_cases = [arg for name, arg in pending_attrs if name == "TestCase"]
                    if test_cases:
                        for arg in test_cases:
                            pcase = f"({arg})" if arg else ""
                            lk = LeafKey(platform=platform, assembly=assembly, fullname=fullname, parameter_case=pcase)
                            if lk not in seen:
                                seen.add(lk)
                                leaves.append(lk)
                    else:
                        lk = LeafKey(platform=platform, assembly=assembly, fullname=fullname, parameter_case="")
                        if lk not in seen:
                            seen.add(lk)
                            leaves.append(lk)
                pending_attrs.clear()

        # ブレース深度の更新
        for ch in iter_braces_outside_strings(line):
            if ch == "{":
                brace_depth += 1
                if pending_ns is not None:
                    ns_stack.append((pending_ns, brace_depth))
                    pending_ns = None
                if pending_type is not None:
                    type_stack.append((pending_type[0], brace_depth, pending_type[1]))
                    pending_type = None
            elif ch == "}":
                while type_stack and type_stack[-1][1] >= brace_depth:
                    type_stack.pop()
                while ns_stack and ns_stack[-1][1] >= brace_depth:
                    ns_stack.pop()
                brace_depth = max(0, brace_depth - 1)
                pending_attrs.clear()

    return leaves


def parse_baseline_xml(xml_paths: list[Path]) -> dict[tuple[str, str], list[LeafKey]]:
    """--baseline-xml から (platform, assembly) ごとの LeafKey 一覧を読み取る。"""
    by_key: dict[tuple[str, str], list[LeafKey]] = {}
    seen_per_key: dict[tuple[str, str], set[LeafKey]] = {}

    for xml_path in xml_paths:
        if not xml_path.exists():
            raise ValueError(f"baseline XML が見つからない: {xml_path}")
        try:
            tree = ET.parse(xml_path)
            root = tree.getroot()
        except Exception as ex:
            raise ValueError(f"baseline XML の解析に失敗: {xml_path}: {ex}") from ex

        def walk(elem: ET.Element, current_asm: str) -> None:
            asm = current_asm
            if elem.tag == "test-suite" and elem.attrib.get("type") == "Assembly":
                raw_name = elem.attrib.get("name") or elem.attrib.get("fullname") or ""
                asm = normalize_assembly_name(Path(raw_name).name if "/" in raw_name or "\\" in raw_name else raw_name)
            if elem.tag == "test-case" and asm:
                fullname = (elem.attrib.get("fullname") or elem.attrib.get("name") or "").strip()
                param_case = ""
                if "(" in fullname and fullname.endswith(")"):
                    idx = fullname.find("(")
                    param_case = fullname[idx:]
                    fullname = fullname[:idx]
                plat = "PlayMode" if "PlayMode" in asm else "EditMode"
                lk = LeafKey(platform=plat, assembly=asm, fullname=fullname, parameter_case=param_case)
                key = (plat, asm)
                seen = seen_per_key.setdefault(key, set())
                if lk not in seen:
                    seen.add(lk)
                    by_key.setdefault(key, []).append(lk)
                return
            for child in elem:
                if child.tag in ("test-suite", "test-case"):
                    walk(child, asm)

        walk(root, "")
    return by_key


class RepoGraph:
    """UnityKits.slnx / .csproj / .asmdef / package.json / manifest.json / SandboxGodot.csproj から依存構造を構築する。"""

    def __init__(self, repo_root: Path) -> None:
        self.repo_root = repo_root
        self.csprojs: dict[str, CsprojInfo] = {}
        self.csproj_reverse_deps: dict[str, set[str]] = {}
        self.godot_csprojs: set[str] = set()
        self.godot_cases: list[str] = []
        self.asmdefs: dict[str, AsmdefInfo] = {}
        self.asm_reverse_deps: dict[str, set[str]] = {}
        self.upm_package_dirs: dict[str, str] = {}  # package_dir -> package_name
        self.testable_packages: set[str] = set()
        self._asm_leaves_cache: dict[str, list[LeafKey]] = {}

        self._load_slnx_and_csprojs()
        self._load_godot_sandbox()
        self._load_unity_manifest_and_packages()
        self._load_asmdefs()

    def _parse_csproj(self, rel_path: str) -> CsprojInfo:
        full_path = self.repo_root / rel_path
        csproj_dir = to_posix(Path(rel_path).parent)
        low_path = rel_path.lower()
        is_test = "/tests/" in f"/{low_path}" or low_path.endswith(".tests.csproj") or low_path.endswith(
            ".integrationtests.csproj"
        )
        enable_default = True
        proj_refs: list[str] = []
        compile_patterns: list[str] = []

        if full_path.exists():
            try:
                root = ET.parse(full_path).getroot()
                for elem in root.iter():
                    tag = elem.tag.split("}", 1)[-1]
                    if tag == "EnableDefaultCompileItems" and (elem.text or "").strip().lower() == "false":
                        enable_default = False
                    elif tag == "ProjectReference":
                        inc = elem.attrib.get("Include", "").strip()
                        if inc:
                            proj_refs.append(resolve_relative_posix(csproj_dir, inc))
                    elif tag == "Compile":
                        inc = elem.attrib.get("Include", "").strip()
                        if inc:
                            compile_patterns.append(resolve_relative_posix(csproj_dir, inc))
            except Exception:
                pass

        return CsprojInfo(
            path=rel_path,
            directory=csproj_dir,
            is_test=is_test,
            enable_default_compile_items=enable_default,
            project_references=proj_refs,
            compile_patterns=compile_patterns,
        )

    def _load_slnx_and_csprojs(self) -> None:
        slnx_path = self.repo_root / "UnityKits.slnx"
        if slnx_path.exists():
            try:
                root = ET.parse(slnx_path).getroot()
                for elem in root.iter():
                    tag = elem.tag.split("}", 1)[-1]
                    if tag == "Project":
                        p = to_posix(elem.attrib.get("Path", ""))
                        if p:
                            info = self._parse_csproj(p)
                            self.csprojs[p] = info
            except Exception:
                pass

        # ProjectReference で参照される未登録 csproj も補完
        queue = list(self.csprojs.keys())
        while queue:
            cur = queue.pop()
            for ref in self.csprojs[cur].project_references:
                if ref not in self.csprojs and (self.repo_root / ref).exists():
                    self.csprojs[ref] = self._parse_csproj(ref)
                    queue.append(ref)

        for p, info in self.csprojs.items():
            for ref in info.project_references:
                self.csproj_reverse_deps.setdefault(ref, set()).add(p)

    def _load_godot_sandbox(self) -> None:
        godot_proj = "sandbox-godot/SandboxGodot.csproj"
        godot_full = self.repo_root / godot_proj
        if godot_full.exists():
            info = self._parse_csproj(godot_proj)
            stack = list(info.project_references)
            while stack:
                ref = stack.pop()
                if ref in self.godot_csprojs:
                    continue
                self.godot_csprojs.add(ref)
                if ref not in self.csprojs and (self.repo_root / ref).exists():
                    self.csprojs[ref] = self._parse_csproj(ref)
                if ref in self.csprojs:
                    for sub_ref in self.csprojs[ref].project_references:
                        if sub_ref not in self.godot_csprojs:
                            stack.append(sub_ref)

        runner_path = self.repo_root / "sandbox-godot" / "Scripts" / "TestRunnerNode.cs"
        if runner_path.exists():
            text = runner_path.read_text(encoding="utf-8", errors="replace")
            cases = sorted(set(GODOT_CASE_NAME_RE.findall(text)))
            self.godot_cases = cases

    def _load_unity_manifest_and_packages(self) -> None:
        manifest_path = self.repo_root / "sandbox" / "Packages" / "manifest.json"
        if manifest_path.exists():
            try:
                data = json.loads(manifest_path.read_text(encoding="utf-8"))
                deps = data.get("dependencies", {})
                if isinstance(deps, dict):
                    for pkg_name, spec in deps.items():
                        if isinstance(spec, str) and spec.startswith("file:"):
                            rel = spec[len("file:") :]
                            resolved = resolve_relative_posix("sandbox/Packages", rel)
                            self.upm_package_dirs[resolved] = pkg_name
                testables = data.get("testables", [])
                if isinstance(testables, list):
                    self.testable_packages = {str(t) for t in testables}
            except Exception:
                pass

        for pkg_json in sorted(self.repo_root.glob("packages/*/Unity*/package.json")):
            pkg_dir = to_posix(pkg_json.parent.relative_to(self.repo_root))
            if pkg_dir not in self.upm_package_dirs:
                try:
                    data = json.loads(pkg_json.read_text(encoding="utf-8"))
                    self.upm_package_dirs[pkg_dir] = str(data.get("name", pkg_dir))
                except Exception:
                    self.upm_package_dirs[pkg_dir] = pkg_dir

    def _load_asmdefs(self) -> None:
        guid_to_name: dict[str, str] = {}
        raw_asmdefs: list[tuple[Path, dict[str, Any]]] = []

        search_roots = [self.repo_root / "packages", self.repo_root / "sandbox" / "Assets"]
        for sroot in search_roots:
            if not sroot.exists():
                continue
            for asm_path in sorted(sroot.rglob("*.asmdef")):
                try:
                    data = json.loads(asm_path.read_text(encoding="utf-8"))
                except Exception:
                    continue
                if not isinstance(data, dict) or not data.get("name"):
                    continue
                name = str(data["name"]).strip()
                raw_asmdefs.append((asm_path, data))
                meta_path = asm_path.with_name(asm_path.name + ".meta")
                if meta_path.exists():
                    meta_text = meta_path.read_text(encoding="utf-8", errors="replace")
                    gm = GUID_LINE_RE.search(meta_text)
                    if gm:
                        guid_to_name[gm.group(1).lower()] = name

        for asm_path, data in raw_asmdefs:
            rel_path = to_posix(asm_path.relative_to(self.repo_root))
            rel_dir = to_posix(asm_path.parent.relative_to(self.repo_root))
            name = str(data["name"]).strip()
            raw_refs = data.get("references") or []
            resolved_refs: list[str] = []
            for r in raw_refs:
                if not isinstance(r, str):
                    continue
                if r.startswith("GUID:"):
                    g = r[5:].strip().lower()
                    if g in guid_to_name:
                        resolved_refs.append(guid_to_name[g])
                else:
                    resolved_refs.append(r.strip())

            include_platforms = [str(p) for p in (data.get("includePlatforms") or [])]
            define_constraints = [str(c) for c in (data.get("defineConstraints") or [])]
            is_editor_only = include_platforms == ["Editor"]
            is_test = (
                "UNITY_INCLUDE_TESTS" in define_constraints
                or "/Tests/" in f"/{rel_path}"
                or ".Tests." in name
                or name.endswith(".Tests")
            )
            platform = ""
            if is_test:
                platform = "EditMode" if "Editor" in include_platforms else "PlayMode"

            parts = rel_path.split("/")
            kit = parts[1] if len(parts) >= 2 and parts[0] == "packages" else "sandbox"
            package_root = ""
            for pdir in sorted(self.upm_package_dirs.keys(), key=len, reverse=True):
                if rel_dir == pdir or rel_dir.startswith(pdir + "/"):
                    package_root = pdir
                    break

            info = AsmdefInfo(
                name=name,
                path=rel_path,
                directory=rel_dir,
                kit=kit,
                package_root=package_root,
                references=resolved_refs,
                include_platforms=include_platforms,
                define_constraints=define_constraints,
                is_editor_only=is_editor_only,
                is_test=is_test,
                platform=platform,
            )
            self.asmdefs[name] = info

        # 逆参照グラフ構築
        for name, info in self.asmdefs.items():
            for ref in info.references:
                if ref in self.asmdefs:
                    self.asm_reverse_deps.setdefault(ref, set()).add(name)

        # テストアセンブリに実テスト宣言があるか判定（Shared テスト補助アセンブリと区別）
        for name, info in self.asmdefs.items():
            if info.is_test:
                leaves = self.scan_assembly_leaves(name)
                info.has_test_methods = len(leaves) > 0

    def scan_assembly_leaves(self, assembly_name: str) -> list[LeafKey]:
        if assembly_name in self._asm_leaves_cache:
            return self._asm_leaves_cache[assembly_name]
        info = self.asmdefs.get(assembly_name)
        if info is None:
            return []
        asm_dir = self.repo_root / info.directory
        if not asm_dir.exists():
            return []

        # サブディレクトリに別 .asmdef がある場合は除外する
        other_dirs = [
            other.directory
            for other in self.asmdefs.values()
            if other.name != assembly_name and other.directory.startswith(info.directory + "/")
        ]

        leaves: list[LeafKey] = []
        seen: set[LeafKey] = set()
        for cs_file in sorted(asm_dir.rglob("*.cs")):
            rel_cs = to_posix(cs_file.relative_to(self.repo_root))
            if any(rel_cs.startswith(od + "/") for od in other_dirs):
                continue
            src = cs_file.read_text(encoding="utf-8", errors="replace")
            for lk in extract_leaves_from_cs(src, info.platform or "EditMode", assembly_name):
                if lk not in seen:
                    seen.add(lk)
                    leaves.append(lk)

        self._asm_leaves_cache[assembly_name] = leaves
        return leaves

    def match_csprojs_for_path(self, rel_path: str) -> set[str]:
        matched: set[str] = set()
        for p, info in self.csprojs.items():
            if rel_path == p or rel_path.startswith(info.directory + "/"):
                matched.add(p)
                continue
            for pat in info.compile_patterns:
                if fnmatch.fnmatch(rel_path, pat):
                    matched.add(p)
                    break
        return matched

    def expand_csproj_dependents(self, seeds: set[str]) -> set[str]:
        visited = set(seeds)
        stack = list(seeds)
        while stack:
            cur = stack.pop()
            for dep in self.csproj_reverse_deps.get(cur, set()):
                if dep not in visited:
                    visited.add(dep)
                    stack.append(dep)
        return visited

    def match_asmdef_for_path(self, rel_path: str) -> AsmdefInfo | None:
        probe = rel_path[:-5] if rel_path.endswith(".meta") else rel_path
        best: AsmdefInfo | None = None
        for info in self.asmdefs.values():
            if probe == info.path or probe.startswith(info.directory + "/"):
                if best is None or len(info.directory) > len(best.directory):
                    best = info
        return best

    def expand_asm_dependents(self, seed_name: str) -> set[str]:
        visited = {seed_name}
        stack = [seed_name]
        while stack:
            cur = stack.pop()
            for dep in self.asm_reverse_deps.get(cur, set()):
                if dep not in visited:
                    visited.add(dep)
                    stack.append(dep)
        return visited

    def kit_test_assemblies(self, kit: str, platform: str | None = None) -> set[str]:
        result: set[str] = set()
        for name, info in self.asmdefs.items():
            if info.kit == kit and info.is_test and info.has_test_methods:
                if platform is None or info.platform == platform:
                    result.add(name)
        return result

    def all_test_assemblies(self, platform: str) -> set[str]:
        return {
            name
            for name, info in self.asmdefs.items()
            if info.is_test and info.has_test_methods and info.platform == platform
        }


def build_plan(
    repo_root: Path,
    base_rev: str,
    head_rev: str,
    allowed_skips_path: Path | None,
    run_id: str,
    baseline_xml_paths: list[Path],
) -> dict[str, Any]:
    base_sha = resolve_git_commit(repo_root, base_rev, "--base")
    head_sha = resolve_git_commit(repo_root, head_rev, "--head")
    tree_sha = run_git(repo_root, ["rev-parse", f"{head_sha}^{{tree}}"])
    changed_paths = get_changed_paths(repo_root, base_sha, head_sha)

    if not changed_paths:
        raise ValueError(f"base ({base_sha[:8]}) と head ({head_sha[:8]}) の間に変更パスが存在しない")

    all_allowed_skips: list[dict[str, str]] = []
    if allowed_skips_path is not None:
        all_allowed_skips = load_allowed_skips(allowed_skips_path)

    baseline_leaves = parse_baseline_xml(baseline_xml_paths) if baseline_xml_paths else {}
    graph = RepoGraph(repo_root)

    need_dotnet = False
    affected_dotnet_tests: set[str] = set()
    need_godot = False
    need_player = False
    need_static = False
    editmode_assemblies: set[str] = set()
    playmode_assemblies: set[str] = set()
    unclassified: list[str] = []

    for path in changed_paths:
        classified = False

        # 1. .NET (.csproj / UnityKits.slnx / Compile Include) 突合
        matched_csprojs = graph.match_csprojs_for_path(path)
        if matched_csprojs:
            classified = True
            need_dotnet = True
            expanded = graph.expand_csproj_dependents(matched_csprojs)
            for cp in expanded:
                cinfo = graph.csprojs.get(cp)
                if cinfo and cinfo.is_test:
                    affected_dotnet_tests.add(cp)
            if expanded.intersection(graph.godot_csprojs):
                need_godot = True

        # 2. Unity UPM / .asmdef 突合
        if path.startswith("packages/"):
            parts = path.split("/")
            kit = parts[1] if len(parts) >= 2 else ""
            sub = parts[2] if len(parts) >= 3 else ""

            if sub in ("Unity", "Unity.Editor"):
                classified = True
                asm = graph.match_asmdef_for_path(path)
                if asm is not None:
                    if asm.is_test and asm.has_test_methods:
                        if asm.platform == "EditMode":
                            editmode_assemblies.add(asm.name)
                        else:
                            playmode_assemblies.add(asm.name)
                    elif asm.is_editor_only or sub == "Unity.Editor":
                        deps = graph.expand_asm_dependents(asm.name)
                        dep_edit = {
                            d
                            for d in deps
                            if d in graph.asmdefs
                            and graph.asmdefs[d].is_test
                            and graph.asmdefs[d].has_test_methods
                            and graph.asmdefs[d].platform == "EditMode"
                        }
                        if dep_edit:
                            editmode_assemblies.update(dep_edit)
                        else:
                            editmode_assemblies.update(graph.kit_test_assemblies(kit, "EditMode"))
                    else:
                        # Unity Runtime またはテスト共有アセンブリ
                        deps = graph.expand_asm_dependents(asm.name)
                        for d in deps:
                            dinfo = graph.asmdefs.get(d)
                            if dinfo and dinfo.is_test and dinfo.has_test_methods:
                                if dinfo.platform == "EditMode":
                                    editmode_assemblies.add(d)
                                else:
                                    playmode_assemblies.add(d)
                        editmode_assemblies.update(graph.kit_test_assemblies(kit, "EditMode"))
                        playmode_assemblies.update(graph.kit_test_assemblies(kit, "PlayMode"))
                        if not asm.is_test:
                            need_player = True
                else:
                    # package.json / Analyzers / Editor配下 / その他
                    if sub == "Unity.Editor" or "/Editor/" in f"/{path}":
                        editmode_assemblies.update(graph.kit_test_assemblies(kit, "EditMode"))
                    else:
                        editmode_assemblies.update(graph.kit_test_assemblies(kit, "EditMode"))
                        playmode_assemblies.update(graph.kit_test_assemblies(kit, "PlayMode"))
                        need_player = True
            elif sub in ("src", "tests", "Godot", "benchmarks", "samples", "sandbox") or path.endswith(
                (".csproj", ".slnx", "Directory.Build.props")
            ):
                classified = True
                need_dotnet = True
                if sub == "Godot":
                    need_godot = True
                else:
                    # 同一キットのプロジェクトが Godot 参照元なら godot-test を追加
                    for gp in graph.godot_csprojs:
                        if gp.startswith(f"packages/{kit}/"):
                            need_godot = True
                            break
            elif sub in ("README.md", "assets") or path.endswith(".md"):
                classified = True
                need_static = True

        # 3. sandbox (Unity) 配下
        elif path.startswith("sandbox/"):
            classified = True
            if (
                path == "sandbox/Packages/manifest.json"
                or path.startswith("sandbox/ProjectSettings/")
                or path.startswith("sandbox/Assets/Settings/")
                or path
                in (
                    "sandbox/Assets/Default.ruleset",
                    "sandbox/Assets/csc.rsp",
                    "sandbox/Assets/packages.config",
                    "sandbox/Assets/NuGet.config",
                )
            ):
                editmode_assemblies.update(graph.all_test_assemblies("EditMode"))
                playmode_assemblies.update(graph.all_test_assemblies("PlayMode"))
                need_player = True
            elif path.startswith("sandbox/Assets/Editor/"):
                if "PlayerBuildCheck" in path or "/Build/" in path:
                    need_player = True
                sandbox_edit = graph.kit_test_assemblies("sandbox", "EditMode")
                if sandbox_edit:
                    editmode_assemblies.update(sandbox_edit)
                else:
                    need_player = True
            else:
                editmode_assemblies.update(graph.kit_test_assemblies("sandbox", "EditMode"))
                playmode_assemblies.update(graph.kit_test_assemblies("sandbox", "PlayMode"))
                need_player = True

        # 4. sandbox-godot 配下
        elif path.startswith("sandbox-godot/"):
            classified = True
            need_godot = True

        # 5. 共通設定・ビルド・ツール・CI・ドキュメント
        elif path in (
            "Directory.Build.props",
            "Directory.Packages.props",
            "global.json",
            "nuget.config",
            ".editorconfig",
            "UnityKits.slnx",
        ) or path.startswith("eng/"):
            classified = True
            need_dotnet = True
            need_godot = True
            need_static = True
        elif path.startswith("tools/"):
            classified = True
            need_static = True
            if path in ("tools/check-godot-tests.sh", "tools/setup-godot.sh", "tools/lib/resolve-godot.sh", "tools/godot-version.txt"):
                need_godot = True
            elif path in ("tools/check-player-build.sh",):
                need_player = True
            elif path in (
                "tools/check-unity-tests.sh",
                "tools/lib/resolve-unity.sh",
                "tools/verification-allowed-skips.json",
            ):
                editmode_assemblies.update(graph.all_test_assemblies("EditMode"))
            elif path == "tools/check-engine-evidence.py":
                editmode_assemblies.update(graph.all_test_assemblies("EditMode"))
                need_player = True
            elif path == "tools/sync-analyzers.sh":
                need_dotnet = True
                need_player = True
        elif path.startswith((".github/", ".config/", ".githooks/")) or path in (
            ".csharpierignore",
            ".csharpierrc",
            ".gitattributes",
            ".gitignore",
        ):
            classified = True
            need_static = True
            if path == ".github/workflows/ci.yml":
                need_dotnet = True
        elif path in ("README.md", "LICENSE") or path.startswith("docs/") or path.endswith(".md"):
            classified = True
            need_static = True

        if not classified:
            unclassified.append(path)

    if unclassified:
        raise ValueError(f"未分類の変更パスが存在するため停止: {unclassified}")

    requirements: list[dict[str, Any]] = []

    if need_static:
        requirements.append(
            {
                "id": "static-check",
                "kind": "static-check",
                "checks": ["csharpier", "uss", "repo-consistency", "python-unit-tests"],
            }
        )

    if need_dotnet:
        requirements.append(
            {
                "id": "dotnet-test",
                "kind": "dotnet-test",
                "solution": "UnityKits.slnx",
                "projects": sorted(affected_dotnet_tests),
            }
        )

    def make_unity_req(req_id: str, platform: str, assemblies: set[str]) -> dict[str, Any]:
        sorted_asms = sorted(assemblies)
        req_allowed: list[dict[str, str]] = [
            entry
            for entry in all_allowed_skips
            if entry["platform"] == platform and entry["assembly"] in assemblies
        ]
        allowed_keys = {
            LeafKey(
                platform=e["platform"],
                assembly=e["assembly"],
                fullname=e["fullname"],
                parameter_case=e["parameterCase"],
            )
            for e in req_allowed
        }

        leaves: list[LeafKey] = []
        seen_leaves: set[LeafKey] = set()
        for asm in sorted_asms:
            # baseline-xml が指定されていればそれを優先し、変更対象アセンブリはソース走査もマージ
            base_key = (platform, asm)
            source_leaves = graph.scan_assembly_leaves(asm)
            if base_key in baseline_leaves:
                # baseline の全 leaf を取り込みつつ、ソースに存在する新規テストも追加
                candidate_leaves = list(baseline_leaves[base_key])
                base_fullnames = {lk.fullname for lk in candidate_leaves}
                for slk in source_leaves:
                    if slk.fullname not in base_fullnames:
                        candidate_leaves.append(slk)
            else:
                candidate_leaves = source_leaves

            for lk in candidate_leaves:
                if lk in allowed_keys:
                    continue
                if lk not in seen_leaves:
                    seen_leaves.add(lk)
                    leaves.append(lk)

        if not leaves:
            raise ValueError(
                f"unity-test requirement ({req_id}) の requiredLeaves が空になった: assemblies={sorted_asms}"
            )

        return {
            "id": req_id,
            "kind": "unity-test",
            "platform": platform,
            "target": "",
            "assemblies": sorted_asms,
            "filters": [],
            "requiredLeaves": [lk.to_dict() for lk in leaves],
            "allowedSkips": req_allowed,
        }

    if editmode_assemblies:
        requirements.append(make_unity_req("unity-editmode", "EditMode", editmode_assemblies))

    if playmode_assemblies:
        requirements.append(make_unity_req("unity-playmode", "PlayMode", playmode_assemblies))

    if need_player:
        requirements.append(
            {
                "id": "unity-player-build",
                "kind": "player-build",
                "target": "StandaloneLinux64",
            }
        )

    if need_godot:
        requirements.append(
            {
                "id": "godot-headless-test",
                "kind": "godot-test",
                "project": "sandbox-godot/SandboxGodot.csproj",
                "filters": [],
                "requiredCases": graph.godot_cases,
            }
        )

    if not requirements:
        raise ValueError("導出された requirements が空のため停止")

    effective_run = run_id.strip() if run_id else ""
    if not effective_run:
        ts = datetime.now(timezone.utc).strftime("%Y%m%dT%H%M%SZ")
        effective_run = f"plan-{ts}-{head_sha[:8]}"

    return {
        "schema": SCHEMA_VERSION,
        "base": base_sha,
        "head": head_sha,
        "tree": tree_sha,
        "run": effective_run,
        "changedPaths": changed_paths,
        "requirements": requirements,
    }


def verify_godot_results_file(results_path: Path, req: dict[str, Any]) -> list[str]:
    errs: list[str] = []
    try:
        data = json.loads(results_path.read_text(encoding="utf-8"))
    except Exception as ex:
        return [f"results.json の解析に失敗: {ex}"]

    if not isinstance(data, dict):
        return ["results.json のルートがオブジェクトでない"]

    rep_total = data.get("Total")
    rep_passed = data.get("Passed")
    rep_failed = data.get("Failed")
    cases = data.get("Cases")

    if not (is_strict_int(rep_total) and is_strict_int(rep_passed) and is_strict_int(rep_failed)):
        errs.append("results.json の Total/Passed/Failed が整数でない")
    if not isinstance(cases, list):
        errs.append("results.json の Cases が配列でない")
        return errs

    recalc_passed = 0
    recalc_failed = 0
    seen: set[str] = set()
    case_map: dict[str, bool] = {}
    for idx, c in enumerate(cases):
        if not isinstance(c, dict):
            errs.append(f"results.json Cases[{idx}] がオブジェクトでない")
            continue
        name = c.get("Name")
        passed_flag = c.get("Passed")
        if not isinstance(name, str) or not name.strip():
            errs.append(f"results.json Cases[{idx}].Name が空")
            continue
        if not isinstance(passed_flag, bool):
            errs.append(f"results.json Cases[{idx}].Passed が真偽値でない")
            continue
        if name in seen:
            errs.append(f"results.json に重複ケース名がある: {name}")
            continue
        seen.add(name)
        case_map[name] = passed_flag
        if passed_flag:
            recalc_passed += 1
        else:
            recalc_failed += 1

    recalc_total = recalc_passed + recalc_failed
    if is_strict_int(rep_total) and is_strict_int(rep_passed) and is_strict_int(rep_failed):
        if (rep_total, rep_passed, rep_failed) != (recalc_total, recalc_passed, recalc_failed):
            errs.append(
                f"results.json 集計不整合: reported=({rep_total},{rep_passed},{rep_failed}) "
                f"recalc=({recalc_total},{recalc_passed},{recalc_failed})"
            )
    if recalc_total == 0:
        errs.append("results.json の実行テストが 0 件")
    if recalc_failed > 0:
        errs.append(f"results.json に失敗テストがある (failed={recalc_failed})")

    for rc in req.get("requiredCases") or []:
        if rc not in case_map:
            errs.append(f"Godot 必須ケースが欠落: {rc}")
        elif not case_map[rc]:
            errs.append(f"Godot 必須ケースが失敗: {rc}")

    return errs


def verify_attempt(
    attempt_path: Path,
    attempt: dict[str, Any],
    plan: dict[str, Any],
    plan_sha256: str,
    req: dict[str, Any],
) -> list[str]:
    errs: list[str] = []
    if attempt.get("schema") != SCHEMA_VERSION:
        errs.append(f"attempt.schema が不正: {attempt.get('schema')!r}")

    if attempt.get("kind") != req.get("kind"):
        errs.append(f"kind 不一致: expected={req.get('kind')!r} actual={attempt.get('kind')!r}")

    if attempt.get("planSha256") != plan_sha256:
        errs.append(
            f"planSha256 不一致 (plan 改変または別 plan): expected={plan_sha256[:12]} actual={str(attempt.get('planSha256', ''))[:12]}"
        )

    if attempt.get("head") != plan.get("head"):
        errs.append(f"head SHA 不一致: expected={plan.get('head')} actual={attempt.get('head')}")

    if attempt.get("tree") != plan.get("tree"):
        errs.append(f"tree SHA 不一致: expected={plan.get('tree')} actual={attempt.get('tree')}")

    plan_run = str(plan.get("run") or "")
    if plan_run and str(attempt.get("run") or "") != plan_run:
        errs.append(f"run 不一致: expected={plan_run!r} actual={attempt.get('run')!r}")

    if attempt.get("passed") is not True:
        errs.append(f"passed が true でない: {attempt.get('passed')!r}")

    if attempt.get("exit") != 0 or isinstance(attempt.get("exit"), bool):
        errs.append(f"exit が 0 でない: {attempt.get('exit')!r}")

    ev_list = attempt.get("evidence")
    ev_dir = attempt_path.parent.resolve()
    verified_files: dict[str, Path] = {}
    if not isinstance(ev_list, list) or len(ev_list) == 0:
        errs.append("evidence が空または配列でない")
    else:
        for idx, item in enumerate(ev_list):
            if not isinstance(item, dict):
                errs.append(f"evidence[{idx}] がオブジェクトでない")
                continue
            rel = item.get("path")
            expected_hash = item.get("sha256")
            if not isinstance(rel, str) or not rel.strip():
                errs.append(f"evidence[{idx}].path が空")
                continue
            if not isinstance(expected_hash, str) or not re.fullmatch(r"[0-9a-fA-F]{64}", expected_hash):
                errs.append(f"evidence[{idx}].sha256 の形式が不正: {expected_hash!r}")
                continue
            target = (ev_dir / rel).resolve()
            try:
                target.relative_to(ev_dir)
            except ValueError:
                errs.append(f"evidence[{idx}].path が証跡ディレクトリ外を指している: {rel}")
                continue
            if not target.is_file():
                errs.append(f"証跡ファイルが存在しない: {rel}")
                continue
            actual_hash = sha256_file(target)
            if actual_hash.lower() != expected_hash.lower():
                errs.append(f"証跡ファイルの SHA-256 不一致（改ざん検知）: {rel}")
                continue
            verified_files[rel] = target

    kind = req.get("kind")
    if kind == "unity-test":
        if req.get("platform") and attempt.get("platform") != req.get("platform"):
            errs.append(f"platform 不一致: expected={req.get('platform')} actual={attempt.get('platform')}")
        for needed in ("results.xml", "unity.log"):
            if needed not in verified_files:
                errs.append(f"unity-test 必須証跡ファイルが不足: {needed}")
        summary = attempt.get("summary")
        if not isinstance(summary, dict):
            errs.append("unity-test summary がない")
        else:
            if not is_strict_int(summary.get("passed")) or summary["passed"] <= 0:
                errs.append(f"unity-test passed 件数が 0 以下: {summary.get('passed')!r}")
            if summary.get("failed", 0) != 0 or summary.get("inconclusive", 0) != 0:
                errs.append("unity-test に failed または inconclusive がある")
    elif kind == "player-build":
        for needed in ("player-report.json", "unity.log"):
            if needed not in verified_files:
                errs.append(f"player-build 必須証跡ファイルが不足: {needed}")
    elif kind == "godot-test":
        for needed in ("build.log", "godot.log", "results.json"):
            if needed not in verified_files:
                errs.append(f"godot-test 必須証跡ファイルが不足（build のみ等は不可）: {needed}")
        if "results.json" in verified_files:
            errs.extend(verify_godot_results_file(verified_files["results.json"], req))

    return errs


def cmd_plan(args: argparse.Namespace) -> int:
    repo_root = Path(args.repo_root).resolve() if args.repo_root else Path(__file__).resolve().parents[1]
    allowed_skips_path: Path | None = None
    if args.allowed_skips:
        allowed_skips_path = Path(args.allowed_skips)
    else:
        default_skips = repo_root / "tools" / "verification-allowed-skips.json"
        if default_skips.exists():
            allowed_skips_path = default_skips

    baseline_xmls = [Path(p) for p in (args.baseline_xml or [])]

    try:
        plan = build_plan(
            repo_root=repo_root,
            base_rev=args.base,
            head_rev=args.head,
            allowed_skips_path=allowed_skips_path,
            run_id=args.run or "",
            baseline_xml_paths=baseline_xmls,
        )
    except ValueError as ex:
        print(f"check-candidate: plan 入力不備: {ex}", file=sys.stderr)
        return 2
    except Exception as ex:
        print(f"check-candidate: plan 生成失敗: {ex}", file=sys.stderr)
        return 2

    out_path = Path(args.out)
    out_path.parent.mkdir(parents=True, exist_ok=True)
    out_path.write_text(json.dumps(plan, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    req_ids = [r["id"] for r in plan["requirements"]]
    print(
        f"check-candidate: plan OK (head={plan['head'][:8]}, changed={len(plan['changedPaths'])}, "
        f"requirements={req_ids}, out={out_path})"
    )
    return 0


def cmd_verify(args: argparse.Namespace) -> int:
    plan_path = Path(args.plan)
    evidence_root = Path(args.evidence)

    if not plan_path.is_file():
        print(f"check-candidate: plan.json が見つからない: {plan_path}", file=sys.stderr)
        return 2
    if not evidence_root.is_dir():
        print(f"check-candidate: evidence ディレクトリが見つからない: {evidence_root}", file=sys.stderr)
        return 2

    try:
        plan = json.loads(plan_path.read_text(encoding="utf-8"))
    except Exception as ex:
        print(f"check-candidate: plan.json の解析に失敗: {ex}", file=sys.stderr)
        return 2

    if not isinstance(plan, dict) or plan.get("schema") != SCHEMA_VERSION:
        print("check-candidate: plan.json の schema が不正", file=sys.stderr)
        return 2
    for key in ("head", "tree"):
        if not isinstance(plan.get(key), str) or not plan[key].strip():
            print(f"check-candidate: plan.json の {key} が空", file=sys.stderr)
            return 2
    reqs = plan.get("requirements")
    if not isinstance(reqs, list) or len(reqs) == 0:
        print("check-candidate: plan.json の requirements が空または配列でない", file=sys.stderr)
        return 2

    req_by_id: dict[str, dict[str, Any]] = {}
    for idx, r in enumerate(reqs):
        if not isinstance(r, dict) or not isinstance(r.get("id"), str) or not r["id"].strip():
            print(f"check-candidate: requirements[{idx}] の id が不正", file=sys.stderr)
            return 2
        rid = r["id"].strip()
        if rid in req_by_id:
            print(f"check-candidate: requirements に重複 id がある: {rid}", file=sys.stderr)
            return 2
        req_by_id[rid] = r

    plan_sha256 = sha256_file(plan_path)
    attempt_files = sorted(evidence_root.rglob("attempt.json"))

    passing_by_req: dict[str, list[Path]] = {}
    errors_by_req: dict[str, list[str]] = {}
    orphan_errors: list[str] = []

    for apath in attempt_files:
        try:
            adata = json.loads(apath.read_text(encoding="utf-8"))
        except Exception as ex:
            orphan_errors.append(f"{apath}: attempt.json の解析に失敗: {ex}")
            continue
        if not isinstance(adata, dict):
            orphan_errors.append(f"{apath}: attempt.json のルートがオブジェクトでない")
            continue
        rid = str(adata.get("id") or "")
        if rid not in req_by_id:
            continue
        errs = verify_attempt(apath, adata, plan, plan_sha256, req_by_id[rid])
        if errs:
            errors_by_req.setdefault(rid, []).extend(f"{apath.name}: {e}" for e in errs)
        else:
            passing_by_req.setdefault(rid, []).append(apath)

    failures: list[str] = []
    for rid, req in req_by_id.items():
        if rid not in passing_by_req:
            detail = errors_by_req.get(rid)
            if detail:
                failures.append(f"requirement '{rid}' ({req.get('kind')}) の有効な合格証跡がない: {'; '.join(detail)}")
            else:
                failures.append(f"requirement '{rid}' ({req.get('kind')}) が未実施（attempt.json なし）")

    if failures:
        for msg in failures:
            print(f"check-candidate: FAIL: {msg}", file=sys.stderr)
        return 1

    print(
        f"check-candidate: VERIFIED (head={plan['head'][:8]}, requirements={len(req_by_id)}, "
        f"planSha256={plan_sha256[:12]})"
    )
    return 0


def build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(description="候補コミットの検証計画生成および証跡束検証器")
    sub = parser.add_subparsers(dest="command", required=True)

    p_plan = sub.add_parser("plan", help="base..head の変更差分から plan.json を生成")
    p_plan.add_argument("--base", required=True, help="比較基点コミット SHA または参照")
    p_plan.add_argument("--head", required=True, help="検査対象コミット SHA または参照")
    p_plan.add_argument("--out", required=True, help="出力する plan.json のパス")
    p_plan.add_argument("--allowed-skips", default="", help="許可 skip 一覧 JSON のパス")
    p_plan.add_argument("--run", default="", help="試行識別子（省略時は自動生成）")
    p_plan.add_argument("--baseline-xml", action="append", default=[], help="基準 NUnit XML パス（複数指定可）")
    p_plan.add_argument("--repo-root", default="", help=argparse.SUPPRESS)
    p_plan.set_defaults(func=cmd_plan)

    p_verify = sub.add_parser("verify", help="plan.json と evidence ディレクトリの証跡束を検証")
    p_verify.add_argument("--plan", required=True, help="plan.json のパス")
    p_verify.add_argument("--evidence", required=True, help="証跡ベースディレクトリ")
    p_verify.set_defaults(func=cmd_verify)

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
