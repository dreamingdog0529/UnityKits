#!/usr/bin/env python3
"""変更差分に基づく検証計画（plan.json）生成および証跡束の最終検証器。

CLI:
  python3 tools/check-candidate.py plan --base <BASE> --head <HEAD> --out <UK_PLAN> \
      [--allowed-skips <path>] [--run <id>] [--baseline-xml <path>...]
  python3 tools/check-candidate.py verify --plan <UK_PLAN> --evidence <UK_EVIDENCE> \
      [--repo-root <path>] [--allow-kinds <kind,...>]
  python3 tools/check-candidate.py record-ci-attempt --plan <UK_PLAN> --requirement <ID> \
      --evidence-dir <dir> [--trx-dir <dir>] [--static-report <path>]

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
import shutil
import subprocess
import sys
from typing import Any
import xml.etree.ElementTree as ET


SCHEMA_VERSION = 1
KNOWN_REQUIREMENT_KINDS = frozenset(
    {"static-check", "dotnet-test", "unity-test", "player-build", "godot-test"}
)
ALLOWED_SKIP_KEYS = frozenset({"platform", "assembly", "fullname", "parameterCase", "reason"})
WILDCARD_RE = re.compile(r"[*?]|(?:\.\*)")
ZERO_SHA = "0" * 40

# 共通ログ診断パターン（check-engine-evidence.py と共有する正本）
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
    parts = [p for p in base_dir.split("/") if p] + [
        p for p in rel_ref.replace("\\", "/").split("/") if p
    ]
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


class GitTreeReader:
    """指定コミットの Git ツリーからファイル一覧と内容を直接読み取る（作業ツリーの汚れから隔離）。"""

    def __init__(self, repo_root: Path, commit_sha: str) -> None:
        self.repo_root = repo_root
        self.commit_sha = commit_sha
        proc = subprocess.run(
            ["git", "-C", str(repo_root), "ls-tree", "-r", "-z", "--name-only", commit_sha],
            capture_output=True,
            check=False,
        )
        if proc.returncode != 0:
            err = proc.stderr.decode("utf-8", errors="replace").strip()
            raise ValueError(f"git ls-tree に失敗 ({commit_sha[:8]}): {err}")
        raw_names = proc.stdout.decode("utf-8", errors="surrogateescape")
        self.files: tuple[str, ...] = tuple(
            sorted(to_posix(n) for n in raw_names.split("\x00") if n)
        )
        self.file_set: frozenset[str] = frozenset(self.files)
        self._cache: dict[str, bytes] = {}

    def exists(self, rel_path: str) -> bool:
        return to_posix(rel_path) in self.file_set

    def prefetch(self, rel_paths: list[str]) -> None:
        missing = [to_posix(p) for p in rel_paths if to_posix(p) in self.file_set and to_posix(p) not in self._cache]
        if not missing:
            return
        query = "".join(f"{self.commit_sha}:{p}\n" for p in missing).encode("utf-8")
        proc = subprocess.run(
            ["git", "-C", str(self.repo_root), "cat-file", "--batch"],
            input=query,
            capture_output=True,
            check=False,
        )
        if proc.returncode != 0:
            err = proc.stderr.decode("utf-8", errors="replace").strip()
            raise ValueError(f"git cat-file --batch に失敗: {err}")
        buf = proc.stdout
        pos = 0
        for p in missing:
            nl = buf.find(b"\n", pos)
            if nl < 0:
                raise ValueError(f"git cat-file --batch のヘッダが途中で終了: {p}")
            header = buf[pos:nl].decode("utf-8", errors="replace")
            pos = nl + 1
            parts = header.split()
            if len(parts) < 3 or parts[1] == "missing":
                raise ValueError(f"Git ツリーから取得できないファイル: {self.commit_sha[:8]}:{p}")
            size = int(parts[2])
            self._cache[p] = buf[pos : pos + size]
            pos += size + 1  # trailing LF

    def read_text(self, rel_path: str) -> str:
        norm = to_posix(rel_path)
        if norm not in self._cache:
            if norm not in self.file_set:
                raise FileNotFoundError(f"{self.commit_sha[:8]}:{norm}")
            self.prefetch([norm])
        return self._cache[norm].decode("utf-8", errors="replace")

    def glob_suffix(self, prefix: str, suffix: str) -> list[str]:
        pref = to_posix(prefix)
        pref_slash = pref + "/" if pref else ""
        return [
            p
            for p in self.files
            if (not pref_slash or p.startswith(pref_slash)) and p.endswith(suffix)
        ]


def load_allowed_skips(path: Path) -> list[dict[str, str]]:
    try:
        raw = json.loads(path.read_text(encoding="utf-8"))
    except Exception as ex:
        raise ValueError(f"allowed-skips JSON の読込に失敗: {path}: {ex}") from ex

    return parse_allowed_skips_object(raw)


def parse_allowed_skips_object(raw: Any) -> list[dict[str, str]]:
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

        if line.startswith("["):
            for m in TEST_ATTR_RE.finditer(line):
                attr_name = m.group(1)
                attr_arg = (m.group(2) or "").strip()
                pending_attrs.append((attr_name, attr_arg))
            if line.endswith("]"):
                continue

        ns_match = CS_NAMESPACE_RE.search(line)
        if ns_match:
            ns_name = ns_match.group(1)
            delim = ns_match.group(2)
            if delim == ";":
                file_scoped_ns = ns_name
            else:
                pending_ns = ns_name

        type_match = CS_TYPE_RE.search(line)
        if type_match and not line.startswith("using ") and "(" not in line.split(type_match.group(2), 1)[0]:
            type_name = type_match.group(2)
            is_abstract = bool(re.search(r"\babstract\b", line.split(type_name, 1)[0]))
            pending_type = (type_name, is_abstract)
            pending_attrs.clear()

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

        found_any = False

        def walk(elem: ET.Element, current_asm: str) -> None:
            nonlocal found_any
            asm = current_asm
            if elem.tag == "test-suite" and elem.attrib.get("type") == "Assembly":
                raw_name = elem.attrib.get("name") or elem.attrib.get("fullname") or ""
                asm = normalize_assembly_name(Path(raw_name).name if "/" in raw_name or "\\" in raw_name else raw_name)
            if elem.tag == "test-case" and asm:
                found_any = True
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
        if not found_any:
            raise ValueError(f"baseline XML に test-case が 1 件も含まれていない: {xml_path}")
    return by_key


class RepoGraph:
    """指定コミットの Git ツリーから依存構造とテスト一覧を構築する（解析失敗はすべてエラー停止）。"""

    def __init__(self, tree_reader: GitTreeReader) -> None:
        self.tree = tree_reader
        self.csprojs: dict[str, CsprojInfo] = {}
        self.csproj_reverse_deps: dict[str, set[str]] = {}
        self.godot_csprojs: set[str] = set()
        self.godot_cases: list[str] = []
        self.asmdefs: dict[str, AsmdefInfo] = {}
        self.asm_reverse_deps: dict[str, set[str]] = {}
        self.upm_package_dirs: dict[str, str] = {}
        self.testable_packages: set[str] = set()
        self._asm_leaves_cache: dict[str, list[LeafKey]] = {}

        # 一括プリフェッチして cat-file 呼び出し回数を最小化
        prefetch_targets: list[str] = []
        for fixed in (
            "UnityKits.slnx",
            "sandbox-godot/SandboxGodot.csproj",
            "sandbox/Packages/manifest.json",
        ):
            if self.tree.exists(fixed):
                prefetch_targets.append(fixed)
        for p in self.tree.files:
            if (
                p.endswith(".csproj")
                or p.endswith(".asmdef")
                or p.endswith(".asmdef.meta")
                or (p.startswith("packages/") and p.endswith("/package.json"))
                or (p.startswith("sandbox-godot/Scripts/") and p.endswith(".cs"))
            ):
                prefetch_targets.append(p)
        self.tree.prefetch(prefetch_targets)

        self._load_slnx_and_csprojs()
        self._load_godot_sandbox()
        self._load_unity_manifest_and_packages()
        self._load_asmdefs()

    def _parse_csproj(self, rel_path: str) -> CsprojInfo:
        csproj_dir = to_posix(Path(rel_path).parent)
        low_path = rel_path.lower()
        is_test = "/tests/" in f"/{low_path}" or low_path.endswith(".tests.csproj") or low_path.endswith(
            ".integrationtests.csproj"
        )
        enable_default = True
        proj_refs: list[str] = []
        compile_patterns: list[str] = []

        if not self.tree.exists(rel_path):
            raise ValueError(f"参照されている csproj がツリーに存在しない: {rel_path}")
        try:
            root = ET.fromstring(self.tree.read_text(rel_path))
        except Exception as ex:
            raise ValueError(f"csproj の XML 解析に失敗: {rel_path}: {ex}") from ex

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

        return CsprojInfo(
            path=rel_path,
            directory=csproj_dir,
            is_test=is_test,
            enable_default_compile_items=enable_default,
            project_references=proj_refs,
            compile_patterns=compile_patterns,
        )

    def _load_slnx_and_csprojs(self) -> None:
        if self.tree.exists("UnityKits.slnx"):
            try:
                root = ET.fromstring(self.tree.read_text("UnityKits.slnx"))
            except Exception as ex:
                raise ValueError(f"UnityKits.slnx の XML 解析に失敗: {ex}") from ex
            for elem in root.iter():
                tag = elem.tag.split("}", 1)[-1]
                if tag == "Project":
                    p = to_posix(elem.attrib.get("Path", ""))
                    if p:
                        self.csprojs[p] = self._parse_csproj(p)

        queue = list(self.csprojs.keys())
        while queue:
            cur = queue.pop()
            for ref in self.csprojs[cur].project_references:
                if ref not in self.csprojs:
                    self.csprojs[ref] = self._parse_csproj(ref)
                    queue.append(ref)

        for p, info in self.csprojs.items():
            for ref in info.project_references:
                self.csproj_reverse_deps.setdefault(ref, set()).add(p)

    def _load_godot_sandbox(self) -> None:
        godot_proj = "sandbox-godot/SandboxGodot.csproj"
        if self.tree.exists(godot_proj):
            info = self._parse_csproj(godot_proj)
            stack = list(info.project_references)
            while stack:
                ref = stack.pop()
                if ref in self.godot_csprojs:
                    continue
                self.godot_csprojs.add(ref)
                if ref not in self.csprojs:
                    self.csprojs[ref] = self._parse_csproj(ref)
                for sub_ref in self.csprojs[ref].project_references:
                    if sub_ref not in self.godot_csprojs:
                        stack.append(sub_ref)

        # sandbox-godot/Scripts 配下の全 C# ファイルから CaseName を収集する（別ファイル登録ケースの欠落防止）
        cases: set[str] = set()
        for cs_path in self.tree.glob_suffix("sandbox-godot/Scripts", ".cs"):
            text = strip_cs_comments(self.tree.read_text(cs_path))
            cases.update(GODOT_CASE_NAME_RE.findall(text))
        self.godot_cases = sorted(cases)

    def _load_unity_manifest_and_packages(self) -> None:
        manifest_rel = "sandbox/Packages/manifest.json"
        if self.tree.exists(manifest_rel):
            try:
                data = json.loads(self.tree.read_text(manifest_rel))
            except Exception as ex:
                raise ValueError(f"{manifest_rel} の JSON 解析に失敗: {ex}") from ex
            if not isinstance(data, dict):
                raise ValueError(f"{manifest_rel} のルートが JSON オブジェクトでない")
            deps = data.get("dependencies", {})
            if not isinstance(deps, dict):
                raise ValueError(f"{manifest_rel} の dependencies がオブジェクトでない")
            for pkg_name, spec in deps.items():
                if isinstance(spec, str) and spec.startswith("file:"):
                    rel = spec[len("file:") :]
                    resolved = resolve_relative_posix("sandbox/Packages", rel)
                    self.upm_package_dirs[resolved] = pkg_name
            testables = data.get("testables", [])
            if not isinstance(testables, list):
                raise ValueError(f"{manifest_rel} の testables が配列でない")
            self.testable_packages = {str(t) for t in testables}

        for p in self.tree.files:
            if p.startswith("packages/") and p.endswith("/package.json"):
                parts = p.split("/")
                if len(parts) == 4 and parts[2].startswith("Unity"):
                    pkg_dir = to_posix(Path(p).parent)
                    if pkg_dir not in self.upm_package_dirs:
                        try:
                            data = json.loads(self.tree.read_text(p))
                        except Exception as ex:
                            raise ValueError(f"{p} の JSON 解析に失敗: {ex}") from ex
                        if not isinstance(data, dict) or not data.get("name"):
                            raise ValueError(f"{p} の name が不正")
                        self.upm_package_dirs[pkg_dir] = str(data["name"])

    def _load_asmdefs(self) -> None:
        guid_to_name: dict[str, str] = {}
        raw_asmdefs: list[tuple[str, dict[str, Any]]] = []

        for rel_path in self.tree.files:
            if not rel_path.endswith(".asmdef"):
                continue
            if not (rel_path.startswith("packages/") or rel_path.startswith("sandbox/Assets/")):
                continue
            try:
                data = json.loads(self.tree.read_text(rel_path))
            except Exception as ex:
                raise ValueError(f"asmdef の JSON 解析に失敗: {rel_path}: {ex}") from ex
            if not isinstance(data, dict) or not isinstance(data.get("name"), str) or not data["name"].strip():
                raise ValueError(f"asmdef の name が不正: {rel_path}")
            name = data["name"].strip()
            raw_asmdefs.append((rel_path, data))
            meta_rel = rel_path + ".meta"
            if self.tree.exists(meta_rel):
                meta_text = self.tree.read_text(meta_rel)
                gm = GUID_LINE_RE.search(meta_text)
                if gm:
                    guid_to_name[gm.group(1).lower()] = name

        for rel_path, data in raw_asmdefs:
            rel_dir = to_posix(Path(rel_path).parent)
            name = data["name"].strip()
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

        for name, info in self.asmdefs.items():
            for ref in info.references:
                if ref in self.asmdefs:
                    self.asm_reverse_deps.setdefault(ref, set()).add(name)

        # テストアセンブリ配下の C# ファイルを一括プリフェッチ
        test_cs_files: list[str] = []
        for info in self.asmdefs.values():
            if info.is_test:
                test_cs_files.extend(self.tree.glob_suffix(info.directory, ".cs"))
        self.tree.prefetch(test_cs_files)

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

        other_dirs = [
            other.directory
            for other in self.asmdefs.values()
            if other.name != assembly_name and other.directory.startswith(info.directory + "/")
        ]

        leaves: list[LeafKey] = []
        seen: set[LeafKey] = set()
        for rel_cs in self.tree.glob_suffix(info.directory, ".cs"):
            if any(rel_cs.startswith(od + "/") for od in other_dirs):
                continue
            src = self.tree.read_text(rel_cs)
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

    def all_dotnet_test_projects(self) -> set[str]:
        return {p for p, info in self.csprojs.items() if info.is_test}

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

    tree_reader = GitTreeReader(repo_root, head_sha)
    all_allowed_skips: list[dict[str, str]] = []
    if allowed_skips_path is not None:
        all_allowed_skips = load_allowed_skips(allowed_skips_path)
    elif tree_reader.exists("tools/verification-allowed-skips.json"):
        raw_skips = json.loads(tree_reader.read_text("tools/verification-allowed-skips.json"))
        all_allowed_skips = parse_allowed_skips_object(raw_skips)

    baseline_leaves = parse_baseline_xml(baseline_xml_paths) if baseline_xml_paths else {}
    graph = RepoGraph(tree_reader)

    need_dotnet = False
    need_all_dotnet = False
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
                    for gp in graph.godot_csprojs:
                        if gp.startswith(f"packages/{kit}/"):
                            need_godot = True
                            break
                # 該当キット配下の .NET テストプロジェクトが未収集なら補完
                for cp, cinfo in graph.csprojs.items():
                    if cinfo.is_test and cp.startswith(f"packages/{kit}/"):
                        affected_dotnet_tests.add(cp)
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
            need_all_dotnet = True
            need_godot = True
            need_static = True
        elif path.startswith("tools/"):
            classified = True
            need_static = True
            if path in (
                "tools/check-godot-tests.sh",
                "tools/setup-godot.sh",
                "tools/lib/resolve-godot.sh",
                "tools/godot-version.txt",
            ):
                need_godot = True
            elif path in ("tools/check-player-build.sh",):
                need_player = True
            elif path in (
                "tools/check-unity-tests.sh",
                "tools/lib/resolve-unity.sh",
                "tools/verification-allowed-skips.json",
            ):
                editmode_assemblies.update(graph.all_test_assemblies("EditMode"))
                playmode_assemblies.update(graph.all_test_assemblies("PlayMode"))
            elif path in ("tools/check-engine-evidence.py", "tools/check-candidate.py"):
                editmode_assemblies.update(graph.all_test_assemblies("EditMode"))
                playmode_assemblies.update(graph.all_test_assemblies("PlayMode"))
                need_player = True
            elif path == "tools/sync-analyzers.sh":
                need_dotnet = True
                need_all_dotnet = True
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
                need_all_dotnet = True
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
        if need_all_dotnet or not affected_dotnet_tests:
            affected_dotnet_tests.update(graph.all_dotnet_test_projects())
        sorted_projects = sorted(affected_dotnet_tests)
        if not sorted_projects:
            raise ValueError("dotnet-test requirement の projects が空になった")
        requirements.append(
            {
                "id": "dotnet-test",
                "kind": "dotnet-test",
                "solution": "UnityKits.slnx",
                "projects": sorted_projects,
            }
        )

    def make_unity_req(req_id: str, platform: str, asm: str) -> dict[str, Any]:
        req_allowed: list[dict[str, str]] = [
            entry
            for entry in all_allowed_skips
            if entry["platform"] == platform and entry["assembly"] == asm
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

        base_key = (platform, asm)
        source_leaves = graph.scan_assembly_leaves(asm)
        if base_key in baseline_leaves:
            # baseline の全 leaf を取り込みつつ、ソースに存在する新規 leaf（parameterCase 含む）も追加
            candidate_leaves = list(baseline_leaves[base_key])
            base_keys = set(candidate_leaves)
            for slk in source_leaves:
                if slk not in base_keys:
                    candidate_leaves.append(slk)
        else:
            candidate_leaves = source_leaves

        leaves: list[LeafKey] = []
        seen_leaves: set[LeafKey] = set()
        for lk in candidate_leaves:
            if lk in allowed_keys:
                continue
            if lk not in seen_leaves:
                seen_leaves.add(lk)
                leaves.append(lk)

        if not leaves:
            raise ValueError(
                f"unity-test requirement ({req_id}) の requiredLeaves が空になった: assembly={asm}"
            )

        return {
            "id": req_id,
            "kind": "unity-test",
            "platform": platform,
            "target": "",
            "assemblies": [asm],
            "filters": [],
            "requiredLeaves": [lk.to_dict() for lk in leaves],
            "allowedSkips": req_allowed,
        }

    for asm in sorted(editmode_assemblies):
        requirements.append(make_unity_req(f"unity-editmode:{asm}", "EditMode", asm))

    for asm in sorted(playmode_assemblies):
        requirements.append(make_unity_req(f"unity-playmode:{asm}", "PlayMode", asm))

    if need_player:
        requirements.append(
            {
                "id": "unity-player-build",
                "kind": "player-build",
                "target": "StandaloneLinux64",
            }
        )

    if need_godot:
        if not graph.godot_cases:
            raise ValueError("godot-test requirement の requiredCases が空になった")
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


def scan_unity_log_errors(log_path: Path) -> list[str]:
    errs: list[str] = []
    if not log_path.is_file():
        return [f"unity.log が存在しない: {log_path}"]
    text = log_path.read_text(encoding="utf-8", errors="replace")
    if not text.strip():
        return ["unity.log が空である"]
    for idx, line in enumerate(text.splitlines(), start=1):
        if COMPILE_ERROR_RE.search(line):
            errs.append(f"unity.log:{idx} にコンパイルエラー: {line.strip()[:160]}")
        elif WARNING_LINE_RE.search(line) or GENERIC_WARNING_RE.search(line):
            errs.append(f"unity.log:{idx} に警告: {line.strip()[:160]}")
    return errs


def verify_unity_results_xml(xml_path: Path, req: dict[str, Any]) -> list[str]:
    errs: list[str] = []
    try:
        tree = ET.parse(xml_path)
        root = tree.getroot()
    except Exception as ex:
        return [f"results.xml の解析に失敗: {ex}"]

    platform = str(req.get("platform") or "")
    expected_asms = {normalize_assembly_name(a) for a in (req.get("assemblies") or [])}
    allowed_map: dict[LeafKey, str] = {}
    for entry in req.get("allowedSkips") or []:
        lk = LeafKey(
            platform=str(entry.get("platform", "")),
            assembly=normalize_assembly_name(str(entry.get("assembly", ""))),
            fullname=str(entry.get("fullname", "")),
            parameter_case=str(entry.get("parameterCase", "")),
        )
        allowed_map[lk] = str(entry.get("reason", ""))

    passed_leaves: set[LeafKey] = set()
    skipped_leaves: set[LeafKey] = set()
    total_cases = 0

    def walk(elem: ET.Element, current_asm: str) -> None:
        nonlocal total_cases
        asm = current_asm
        if elem.tag == "test-suite" and elem.attrib.get("type") == "Assembly":
            raw_name = elem.attrib.get("name") or elem.attrib.get("fullname") or ""
            asm = normalize_assembly_name(Path(raw_name).name if "/" in raw_name or "\\" in raw_name else raw_name)
        if elem.tag == "test-case":
            total_cases += 1
            fullname = (elem.attrib.get("fullname") or elem.attrib.get("name") or "").strip()
            param_case = ""
            if "(" in fullname and fullname.endswith(")"):
                idx = fullname.find("(")
                param_case = fullname[idx:]
                fullname = fullname[:idx]
            result = (elem.attrib.get("result") or "").strip()
            lk = LeafKey(platform=platform, assembly=asm, fullname=fullname, parameter_case=param_case)
            if result == "Passed":
                passed_leaves.add(lk)
            elif result == "Skipped":
                skipped_leaves.add(lk)
                if lk not in allowed_map:
                    errs.append(f"results.xml に未許可 skip がある: {lk.label()}")
            else:
                errs.append(f"results.xml に不合格 test-case がある ({result}): {lk.label()}")
            return
        for child in elem:
            if child.tag in ("test-suite", "test-case"):
                walk(child, asm)

    walk(root, "")

    if total_cases == 0:
        errs.append("results.xml の test-case が 0 件")

    req_leaves_raw = req.get("requiredLeaves") or []
    if not req_leaves_raw:
        errs.append("requirement の requiredLeaves が空")
    for raw in req_leaves_raw:
        lk = LeafKey(
            platform=str(raw.get("platform", "")),
            assembly=normalize_assembly_name(str(raw.get("assembly", ""))),
            fullname=str(raw.get("fullname", "")),
            parameter_case=str(raw.get("parameterCase", "")),
        )
        if lk not in passed_leaves:
            errs.append(f"results.xml で必須 leaf が Passed でない: {lk.label()}")

    if expected_asms:
        observed_asms = {lk.assembly for lk in passed_leaves | skipped_leaves}
        missing_asms = expected_asms - observed_asms
        if missing_asms:
            errs.append(f"results.xml に必須アセンブリが欠落: {sorted(missing_asms)}")

    return errs


def verify_player_report_file(report_path: Path, req: dict[str, Any]) -> list[str]:
    errs: list[str] = []
    try:
        data = json.loads(report_path.read_text(encoding="utf-8"))
    except Exception as ex:
        return [f"player-report.json の解析に失敗: {ex}"]

    if not isinstance(data, dict):
        return ["player-report.json のルートがオブジェクトでない"]

    expected_target = str(req.get("target") or "")
    actual_target = data.get("target")
    if expected_target and actual_target != expected_target:
        errs.append(f"player-report.json target 不一致: expected={expected_target!r} actual={actual_target!r}")

    result_val = data.get("result")
    succeeded = data.get("succeeded")
    if succeeded is not None:
        if succeeded is not True:
            errs.append(f"player-report.json succeeded が true でない: {succeeded!r}")
    elif result_val != "Succeeded":
        errs.append(f"player-report.json result が Succeeded でない: {result_val!r}")

    total_errors = data.get("totalErrors", data.get("errors"))
    total_warnings = data.get("totalWarnings", data.get("warnings"))
    if not is_strict_int(total_errors) or total_errors != 0:
        errs.append(f"player-report.json errors が 0 でない: {total_errors!r}")
    if not is_strict_int(total_warnings) or total_warnings != 0:
        errs.append(f"player-report.json warnings が 0 でない: {total_warnings!r}")

    return errs


def verify_godot_log_file(log_path: Path, label: str) -> list[str]:
    errs: list[str] = []
    if not log_path.is_file():
        return [f"{label} が存在しない"]
    text = log_path.read_text(encoding="utf-8", errors="replace")
    if not text.strip():
        return [f"{label} が空である"]
    for idx, line in enumerate(text.splitlines(), start=1):
        if GODOT_ERROR_RE.search(line):
            errs.append(f"{label}:{idx} にエラー出力: {line.strip()[:160]}")
        elif GODOT_WARNING_RE.search(line):
            errs.append(f"{label}:{idx} に警告出力: {line.strip()[:160]}")
    return errs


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

    required_cases = req.get("requiredCases") or []
    if not required_cases:
        errs.append("godot-test requirement の requiredCases が空")
    for rc in required_cases:
        if rc not in case_map:
            errs.append(f"Godot 必須ケースが欠落: {rc}")
        elif not case_map[rc]:
            errs.append(f"Godot 必須ケースが失敗: {rc}")

    return errs


def verify_dotnet_trx_files(verified_files: dict[str, Path], req: dict[str, Any]) -> list[str]:
    errs: list[str] = []
    trx_paths = [p for rel, p in sorted(verified_files.items()) if rel.lower().endswith(".trx")]
    if not trx_paths:
        return ["dotnet-test 必須証跡ファイル (.trx) が不足"]

    total_executed = 0
    observed_assemblies: set[str] = set()
    for trx_path in trx_paths:
        try:
            root = ET.parse(trx_path).getroot()
        except Exception as ex:
            errs.append(f"{trx_path.name} の XML 解析に失敗: {ex}")
            continue
        counters_found = False
        for elem in root.iter():
            tag = elem.tag.split("}", 1)[-1]
            if tag == "ResultSummary":
                outcome = elem.attrib.get("outcome", "")
                if outcome not in ("Completed", "Passed"):
                    errs.append(f"{trx_path.name} ResultSummary outcome が不合格: {outcome!r}")
            elif tag == "Counters":
                counters_found = True
                total = int(elem.attrib.get("total", "0"))
                passed = int(elem.attrib.get("passed", "0"))
                failed = int(elem.attrib.get("failed", "0"))
                error = int(elem.attrib.get("error", "0"))
                total_executed += total
                if failed > 0 or error > 0:
                    errs.append(f"{trx_path.name} に失敗テストがある (failed={failed}, error={error})")
                if total == 0 or passed == 0:
                    errs.append(f"{trx_path.name} の実行・合格件数が 0")
            elif tag == "TestMethod":
                cb = elem.attrib.get("codeBase", "")
                if cb:
                    observed_assemblies.add(Path(cb.replace("\\", "/")).stem.lower())
        if not counters_found:
            errs.append(f"{trx_path.name} に Counters 要素がない")

    if total_executed == 0:
        errs.append("dotnet-test の実行件数が 0 件")

    req_projects = req.get("projects") or []
    if req_projects and observed_assemblies:
        for proj in req_projects:
            stem = Path(proj).stem.lower()
            if stem not in observed_assemblies:
                errs.append(f"dotnet-test 必須プロジェクトが TRX に含まれない: {proj}")

    return errs


def verify_static_check_report(verified_files: dict[str, Path], req: dict[str, Any]) -> list[str]:
    report_path = verified_files.get("static-check-report.json")
    if report_path is None:
        return ["static-check 必須証跡ファイル (static-check-report.json) が不足"]
    try:
        data = json.loads(report_path.read_text(encoding="utf-8"))
    except Exception as ex:
        return [f"static-check-report.json の解析に失敗: {ex}"]
    if not isinstance(data, dict):
        return ["static-check-report.json のルートがオブジェクトでない"]
    checks = data.get("checks")
    if not isinstance(checks, dict):
        return ["static-check-report.json の checks がオブジェクトでない"]

    errs: list[str] = []
    for name in req.get("checks") or []:
        entry = checks.get(name)
        if not isinstance(entry, dict):
            errs.append(f"static-check '{name}' の記録が欠落")
            continue
        if entry.get("passed") is not True or not is_strict_int(entry.get("exit")) or entry.get("exit") != 0:
            errs.append(f"static-check '{name}' が合格していない: {entry!r}")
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

    kind = req.get("kind")
    if kind not in KNOWN_REQUIREMENT_KINDS:
        errs.append(f"未知の requirement kind: {kind!r}")
        return errs

    if attempt.get("kind") != kind:
        errs.append(f"kind 不一致: expected={kind!r} actual={attempt.get('kind')!r}")

    if attempt.get("planSha256") != plan_sha256:
        errs.append(
            f"planSha256 不一致 (plan 改変または別 plan): expected={plan_sha256[:12]} actual={str(attempt.get('planSha256', ''))[:12]}"
        )

    if attempt.get("head") != plan.get("head"):
        errs.append(f"head SHA 不一致: expected={plan.get('head')} actual={attempt.get('head')}")

    if attempt.get("tree") != plan.get("tree"):
        errs.append(f"tree SHA 不一致: expected={plan.get('tree')} actual={attempt.get('tree')}")

    plan_run = str(plan.get("run") or "")
    if not plan_run:
        errs.append("plan.run が空")
    elif str(attempt.get("run") or "") != plan_run:
        errs.append(f"run 不一致: expected={plan_run!r} actual={attempt.get('run')!r}")

    if attempt.get("passed") is not True:
        errs.append(f"passed が true でない: {attempt.get('passed')!r}")

    if not is_strict_int(attempt.get("exit")) or attempt.get("exit") != 0:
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

    if kind == "unity-test":
        if req.get("platform") and attempt.get("platform") != req.get("platform"):
            errs.append(f"platform 不一致: expected={req.get('platform')} actual={attempt.get('platform')}")
        for needed in ("results.xml", "unity.log"):
            if needed not in verified_files:
                errs.append(f"unity-test 必須証跡ファイルが不足: {needed}")
        if "results.xml" in verified_files:
            errs.extend(verify_unity_results_xml(verified_files["results.xml"], req))
        if "unity.log" in verified_files:
            errs.extend(scan_unity_log_errors(verified_files["unity.log"]))
    elif kind == "player-build":
        for needed in ("player-report.json", "unity.log"):
            if needed not in verified_files:
                errs.append(f"player-build 必須証跡ファイルが不足: {needed}")
        if "player-report.json" in verified_files:
            errs.extend(verify_player_report_file(verified_files["player-report.json"], req))
        if "unity.log" in verified_files:
            errs.extend(scan_unity_log_errors(verified_files["unity.log"]))
    elif kind == "godot-test":
        for needed in ("build.log", "godot.log", "results.json"):
            if needed not in verified_files:
                errs.append(f"godot-test 必須証跡ファイルが不足（build のみ等は不可）: {needed}")
        if "results.json" in verified_files:
            errs.extend(verify_godot_results_file(verified_files["results.json"], req))
        if "build.log" in verified_files:
            errs.extend(verify_godot_log_file(verified_files["build.log"], "build.log"))
        if "godot.log" in verified_files:
            errs.extend(verify_godot_log_file(verified_files["godot.log"], "godot.log"))
    elif kind == "dotnet-test":
        errs.extend(verify_dotnet_trx_files(verified_files, req))
    elif kind == "static-check":
        errs.extend(verify_static_check_report(verified_files, req))

    return errs


def validate_plan_schema(plan: Any) -> tuple[dict[str, dict[str, Any]], list[str]]:
    if not isinstance(plan, dict) or plan.get("schema") != SCHEMA_VERSION:
        return {}, ["plan.json の schema が不正"]
    errs: list[str] = []
    for key in ("base", "head", "tree", "run"):
        val = plan.get(key)
        if not isinstance(val, str) or not val.strip() or val.strip() == ZERO_SHA:
            errs.append(f"plan.json の {key} が空または無効")
    changed = plan.get("changedPaths")
    if not isinstance(changed, list) or len(changed) == 0 or not all(isinstance(p, str) and p.strip() for p in changed):
        errs.append("plan.json の changedPaths が空または不正")
    reqs = plan.get("requirements")
    if not isinstance(reqs, list) or len(reqs) == 0:
        return {}, errs + ["plan.json の requirements が空または配列でない"]

    req_by_id: dict[str, dict[str, Any]] = {}
    for idx, r in enumerate(reqs):
        if not isinstance(r, dict) or not isinstance(r.get("id"), str) or not r["id"].strip():
            errs.append(f"requirements[{idx}] の id が不正")
            continue
        rid = r["id"].strip()
        if rid in req_by_id:
            errs.append(f"requirements に重複 id がある: {rid}")
            continue
        kind = r.get("kind")
        if kind not in KNOWN_REQUIREMENT_KINDS:
            errs.append(f"requirements[{idx}] ({rid}) に未知の kind: {kind!r}")
            continue
        req_by_id[rid] = r
    return req_by_id, errs


def verify_plan_against_git(plan: dict[str, Any], repo_root: Path) -> list[str]:
    errs: list[str] = []
    try:
        base_sha = resolve_git_commit(repo_root, plan["base"], "plan.base")
        head_sha = resolve_git_commit(repo_root, plan["head"], "plan.head")
        actual_tree = run_git(repo_root, ["rev-parse", f"{head_sha}^{{tree}}"])
    except Exception as ex:
        return [f"plan の Git 照合に失敗: {ex}"]

    if base_sha != plan["base"]:
        errs.append(f"plan.base が正規 SHA と不一致: plan={plan['base']} actual={base_sha}")
    if head_sha != plan["head"]:
        errs.append(f"plan.head が正規 SHA と不一致: plan={plan['head']} actual={head_sha}")
    if actual_tree != plan["tree"]:
        errs.append(f"plan.tree が head^{{tree}} と不一致: plan={plan['tree']} actual={actual_tree}")

    actual_changed = get_changed_paths(repo_root, base_sha, head_sha)
    if sorted(plan["changedPaths"]) != actual_changed:
        errs.append("plan.changedPaths が git diff base..head と一致しない")

    try:
        rederived = build_plan(
            repo_root=repo_root,
            base_rev=base_sha,
            head_rev=head_sha,
            allowed_skips_path=None,
            run_id=plan["run"],
            baseline_xml_paths=[],
        )
    except Exception as ex:
        errs.append(f"plan の再導出に失敗: {ex}")
        return errs

    expected_map = {r["id"]: r["kind"] for r in rederived["requirements"]}
    actual_map = {r["id"]: r["kind"] for r in plan["requirements"]}
    missing_ids = sorted(set(expected_map.keys()) - set(actual_map.keys()))
    if missing_ids:
        errs.append(f"再導出で必須 requirement が欠落している: {missing_ids}")
    for rid, exp_kind in expected_map.items():
        if rid in actual_map and actual_map[rid] != exp_kind:
            errs.append(f"requirement '{rid}' の kind が再導出と不一致: expected={exp_kind} actual={actual_map[rid]}")

    return errs


def cmd_plan(args: argparse.Namespace) -> int:
    repo_root = Path(args.repo_root).resolve() if args.repo_root else Path(__file__).resolve().parents[1]
    allowed_skips_path: Path | None = Path(args.allowed_skips) if args.allowed_skips else None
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


def cmd_record_ci_attempt(args: argparse.Namespace) -> int:
    plan_path = Path(args.plan)
    if not plan_path.is_file():
        print(f"check-candidate: plan.json が見つからない: {plan_path}", file=sys.stderr)
        return 2
    plan = json.loads(plan_path.read_text(encoding="utf-8"))
    req_by_id, schema_errs = validate_plan_schema(plan)
    if schema_errs:
        for e in schema_errs:
            print(f"check-candidate: {e}", file=sys.stderr)
        return 2
    rid = args.requirement.strip()
    if rid not in req_by_id:
        print(f"check-candidate: requirement '{rid}' が plan に存在しない", file=sys.stderr)
        return 2
    req = req_by_id[rid]
    kind = req["kind"]
    ev_dir = Path(args.evidence_dir)
    ev_dir.mkdir(parents=True, exist_ok=True)
    ev_entries: list[dict[str, str]] = []

    if kind == "dotnet-test":
        if not args.trx_dir:
            print("check-candidate: dotnet-test 記録には --trx-dir が必要", file=sys.stderr)
            return 2
        trx_src = Path(args.trx_dir)
        trx_files = sorted(trx_src.rglob("*.trx"))
        if not trx_files:
            print(f"check-candidate: .trx ファイルが見つからない: {trx_src}", file=sys.stderr)
            return 1
        for tf in trx_files:
            dest = ev_dir / tf.name
            if tf.resolve() != dest.resolve():
                shutil.copy2(tf, dest)
            ev_entries.append({"path": tf.name, "sha256": sha256_file(dest)})
    elif kind == "static-check":
        if not args.static_report:
            print("check-candidate: static-check 記録には --static-report が必要", file=sys.stderr)
            return 2
        src = Path(args.static_report)
        if not src.is_file():
            print(f"check-candidate: static-report が見つからない: {src}", file=sys.stderr)
            return 2
        dest = ev_dir / "static-check-report.json"
        if src.resolve() != dest.resolve():
            shutil.copy2(src, dest)
        ev_entries.append({"path": "static-check-report.json", "sha256": sha256_file(dest)})
    else:
        print(f"check-candidate: record-ci-attempt は {kind!r} に未対応", file=sys.stderr)
        return 2

    plan_sha = sha256_file(plan_path)
    meta = {
        "schema": SCHEMA_VERSION,
        "kind": kind,
        "head": plan["head"],
        "tree": plan["tree"],
        "run": plan["run"],
        "id": rid,
        "attempt": int(args.attempt),
        "exit": 0,
        "planSha256": plan_sha,
        "passed": True,
        "evidence": ev_entries,
    }
    attempt_path = ev_dir / "attempt.json"
    attempt_path.write_text(json.dumps(meta, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")

    errs = verify_attempt(attempt_path, meta, plan, plan_sha, req)
    if errs:
        meta["passed"] = False
        meta["exit"] = 1
        attempt_path.write_text(json.dumps(meta, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
        for e in errs:
            print(f"check-candidate: FAIL ({rid}): {e}", file=sys.stderr)
        return 1

    print(f"check-candidate: recorded verified CI attempt ({rid}, files={len(ev_entries)})")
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

    req_by_id, schema_errs = validate_plan_schema(plan)
    if schema_errs:
        for e in schema_errs:
            print(f"check-candidate: {e}", file=sys.stderr)
        return 2

    allow_kinds: set[str] | None = None
    if args.allow_kinds:
        allow_kinds = {k.strip() for k in args.allow_kinds.split(",") if k.strip()}
        unknown_allow = allow_kinds - KNOWN_REQUIREMENT_KINDS
        if unknown_allow:
            print(f"check-candidate: --allow-kinds に未知種別がある: {sorted(unknown_allow)}", file=sys.stderr)
            return 2

    repo_root = Path(args.repo_root).resolve() if args.repo_root else Path(__file__).resolve().parents[1]
    if not args.skip_git_check:
        git_errs = verify_plan_against_git(plan, repo_root)
        if git_errs:
            for e in git_errs:
                print(f"check-candidate: FAIL: {e}", file=sys.stderr)
            return 1

    plan_sha256 = sha256_file(plan_path)
    attempt_files = sorted(evidence_root.rglob("attempt.json"))

    # (attempt_no, apath, errs)
    attempts_by_req: dict[str, list[tuple[int, Path, list[str]]]] = {}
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
        rid = str(adata.get("id") or "").strip()
        if rid not in req_by_id:
            orphan_errors.append(f"{apath}: 未知の requirement id: {rid!r}")
            continue
        raw_attempt_no = adata.get("attempt", 1)
        if not is_strict_int(raw_attempt_no) or raw_attempt_no < 1:
            orphan_errors.append(f"{apath}: attempt 番号が正の整数でない: {raw_attempt_no!r}")
            continue
        errs = verify_attempt(apath, adata, plan, plan_sha256, req_by_id[rid])
        attempts_by_req.setdefault(rid, []).append((raw_attempt_no, apath, errs))

    failures: list[str] = list(orphan_errors)

    for rid, req in req_by_id.items():
        if allow_kinds is not None and req.get("kind") not in allow_kinds:
            continue
        entries = attempts_by_req.get(rid, [])
        if not entries:
            failures.append(f"requirement '{rid}' ({req.get('kind')}) が未実施（attempt.json なし）")
            continue
        seen_nos: set[int] = set()
        dup_nos: list[int] = []
        for no, _, _ in entries:
            if no in seen_nos:
                dup_nos.append(no)
            seen_nos.add(no)
        if dup_nos:
            failures.append(f"requirement '{rid}' に重複する attempt 番号がある: {sorted(set(dup_nos))}")
            continue

        entries.sort(key=lambda x: x[0])
        latest_no, latest_path, latest_errs = entries[-1]
        if latest_errs:
            failures.append(
                f"requirement '{rid}' ({req.get('kind')}) の最新試行 attempt={latest_no} ({latest_path.name}) が不合格: "
                + "; ".join(latest_errs)
            )
        else:
            prior_failed = [no for no, _, errs in entries[:-1] if errs]
            if prior_failed:
                print(
                    f"check-candidate: note: requirement '{rid}' passed on retry attempt={latest_no} "
                    f"(prior failed attempts: {prior_failed})"
                )

    if failures:
        for msg in failures:
            print(f"check-candidate: FAIL: {msg}", file=sys.stderr)
        return 1

    checked_count = sum(
        1 for req in req_by_id.values() if allow_kinds is None or req.get("kind") in allow_kinds
    )
    print(
        f"check-candidate: VERIFIED (head={plan['head'][:8]}, requirements={checked_count}/{len(req_by_id)}, "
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
    p_verify.add_argument("--repo-root", default="", help="Git 照合を行うリポジトリルート")
    p_verify.add_argument("--allow-kinds", default="", help="検証対象とする requirement kind のカンマ区切り（CI 部分検証用）")
    p_verify.add_argument("--skip-git-check", action="store_true", help=argparse.SUPPRESS)
    p_verify.set_defaults(func=cmd_verify)

    p_rec = sub.add_parser("record-ci-attempt", help="CI 実行結果（dotnet-test / static-check）の attempt.json を生成・検証")
    p_rec.add_argument("--plan", required=True, help="plan.json のパス")
    p_rec.add_argument("--requirement", required=True, help="対象 requirement id")
    p_rec.add_argument("--evidence-dir", required=True, help="証跡出力ディレクトリ")
    p_rec.add_argument("--trx-dir", default="", help="dotnet test の TRX 出力ディレクトリ")
    p_rec.add_argument("--static-report", default="", help="static-check-report.json のパス")
    p_rec.add_argument("--attempt", type=int, default=1, help="試行番号（既定: 1）")
    p_rec.set_defaults(func=cmd_record_ci_attempt)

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
