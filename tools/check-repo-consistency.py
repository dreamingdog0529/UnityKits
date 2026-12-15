#!/usr/bin/env python3
"""リポジトリ横断の整合性検証スクリプト。

以下を静的検証する:
1. UnityKits.slnx と packages/**/*.csproj の収録網羅性
2. 各キットの Directory.Build.props の <Version> と Unity/package.json の version の一致、および .csproj 側の重複 <Version> 不在
3. NuGet シンボル既定値の一致（IncludeSymbols=false / DebugType=embedded 等の上書き禁止）
4. UPM 対象キットの README.md における導入 URL 記載網羅性
5. SourceGenerator 以外の全プロジェクトで netstandard2.0 が混入していないこと
6. ルート・sandbox/・sandbox-godot/ の Directory.Packages.props 構成と packages/ 配下での重複禁止
7. sandbox-godot/ の Godot SDK 版数・project.godot 整合・Pure C# / Godot アダプタ参照境界
8. packages/*/Godot/ の Pure C# のみ依存制約・Unity 側への逆依存禁止・Godot 版数整合
9. 3 層依存境界（Layer 1 Core の独立性、Layer 2 の Debug 任意参照ガード、廃止パッケージ不在）
10. キット単位 slnx の存在と自キット内 csproj の収録網羅性
11. csproj を記載する README の src と Godot と tests の記載網羅性
12. 配布対象ライブラリのビルド時パッケージ生成と README 同梱
"""

import json
import pathlib
import re
import sys
import xml.etree.ElementTree as ET

ROOT = pathlib.Path(__file__).resolve().parent.parent
DEBUG_PACKAGE_NAME = "com.dreamingdog0529.debug"
DEPRECATED_PACKAGE_NAMES = {"com.dreamingdog0529.signalrouter"}


def check_slnx_coverage(errors: list[str]) -> int:
    all_csprojs = sorted(p.relative_to(ROOT).as_posix() for p in ROOT.glob("packages/**/*.csproj"))
    root_sln = sorted(
        el.attrib["Path"].replace("\\", "/")
        for el in ET.parse(ROOT / "UnityKits.slnx").getroot().iter("Project")
    )
    if all_csprojs != root_sln:
        missing = sorted(set(all_csprojs) - set(root_sln))
        extra = sorted(set(root_sln) - set(all_csprojs))
        errors.append(f"UnityKits.slnx と packages/**/*.csproj が不一致 (不足={missing}, 余剰={extra})")
    return len(all_csprojs)


def check_versions(errors: list[str]) -> int:
    checked = 0
    for kit_dir in sorted((ROOT / "packages").iterdir()):
        if not kit_dir.is_dir():
            continue
        pjson = kit_dir / "Unity" / "package.json"
        dbp = kit_dir / "Directory.Build.props"
        if not (pjson.exists() and dbp.exists()):
            continue
        checked += 1
        pkg_ver = json.loads(pjson.read_text(encoding="utf-8")).get("version", "").strip()
        tree = ET.parse(dbp)
        ver_el = tree.find(".//Version")
        if ver_el is None or not (ver_el.text or "").strip():
            errors.append(f"{dbp.relative_to(ROOT)} に <Version> が未定義 (package.json={pkg_ver})")
            continue
        dbp_ver = ver_el.text.strip()
        if dbp_ver != pkg_ver:
            errors.append(
                f"{kit_dir.name}: Directory.Build.props の Version ({dbp_ver}) と package.json ({pkg_ver}) が不一致"
            )
    for csproj in sorted(ROOT.glob("packages/**/*.csproj")):
        tree = ET.parse(csproj)
        ver_els = tree.findall("./PropertyGroup/Version")
        if ver_els:
            errors.append(
                f"{csproj.relative_to(ROOT)} に重複した <Version> 定義がある（パッケージ側 Directory.Build.props に一本化すること）"
            )
    return checked


def check_nuget_symbol_defaults(errors: list[str]) -> None:
    for props_or_proj in sorted(list(ROOT.glob("packages/**/Directory.Build.props")) + list(ROOT.glob("packages/**/*.csproj"))):
        tree = ET.parse(props_or_proj)
        rel = props_or_proj.relative_to(ROOT).as_posix()
        for inc in tree.findall(".//PropertyGroup/IncludeSymbols"):
            if (inc.text or "").strip().lower() == "false":
                errors.append(f"{rel} で IncludeSymbols=false が指定されている（ルート既定 snupkg に統一すること）")
        for dbg in tree.findall(".//PropertyGroup/DebugType"):
            val = (dbg.text or "").strip().lower()
            if val in ("embedded", "none"):
                errors.append(f"{rel} で DebugType={val} が指定されている（ルート既定 snupkg に統一すること）")
        for fmt in tree.findall(".//PropertyGroup/SymbolPackageFormat"):
            val = (fmt.text or "").strip().lower()
            if val and val != "snupkg":
                errors.append(f"{rel} で SymbolPackageFormat={val} が指定されている（ルート既定 snupkg に統一すること）")


def check_upm_readme_urls(errors: list[str]) -> int:
    checked = 0
    for kit_dir in sorted((ROOT / "packages").iterdir()):
        if not kit_dir.is_dir():
            continue
        readme = kit_dir / "README.md"
        pjsons = [p for sub in ("Unity", "Unity.Editor") if (p := kit_dir / sub / "package.json").exists()]
        if not pjsons:
            continue
        if not readme.exists():
            errors.append(f"{kit_dir.name}: README.md が存在しない")
            continue
        text = readme.read_text(encoding="utf-8")
        for pjson in pjsons:
            checked += 1
            sub = pjson.parent.name
            expected_url = f"https://github.com/dreamingdog0529/UnityKits.git?path=/packages/{kit_dir.name}/{sub}"
            if not re.search(re.escape(expected_url) + r"(?![A-Za-z0-9_.-])", text):
                errors.append(f"{readme.relative_to(ROOT)} に UPM 導入 URL ({expected_url}) が未記載")
    return checked


def check_target_frameworks(errors: list[str]) -> int:
    checked = 0
    for csproj in sorted(ROOT.glob("packages/**/*.csproj")):
        if "SourceGenerator" in csproj.name:
            continue
        checked += 1
        tree = ET.parse(csproj)
        for tf in tree.findall(".//TargetFramework") + tree.findall(".//TargetFrameworks"):
            text = (tf.text or "").strip()
            if "netstandard2.0" in text:
                errors.append(f"{csproj.relative_to(ROOT)} に非推奨の netstandard2.0 が残存 ({text})")
    return checked


def _check_sandbox_cpm_disabled(sandbox_name: str, reason: str, errors: list[str]) -> None:
    cpm_path = ROOT / sandbox_name / "Directory.Packages.props"
    if not cpm_path.exists():
        errors.append(f"{sandbox_name}/Directory.Packages.props が存在しない ({reason})")
        return
    tree = ET.parse(cpm_path)
    prop = tree.find(".//ManagePackageVersionsCentrally")
    if prop is None or (prop.text or "").strip().lower() != "false":
        errors.append(f"{sandbox_name}/Directory.Packages.props で ManagePackageVersionsCentrally=false が未設定")


def check_cpm_layout(errors: list[str]) -> None:
    root_cpm = ROOT / "Directory.Packages.props"
    if not root_cpm.exists():
        errors.append("ルートに Directory.Packages.props が存在しない")
    _check_sandbox_cpm_disabled("sandbox", "Unity 自動生成 .csproj の NU1008 防止に必須", errors)
    if (ROOT / "sandbox-godot").is_dir():
        _check_sandbox_cpm_disabled("sandbox-godot", "Godot .NET SDK プロジェクトの NU1008 防止に必須", errors)
    nested = sorted(p.relative_to(ROOT).as_posix() for p in (ROOT / "packages").glob("**/Directory.Packages.props"))
    if nested:
        errors.append(f"packages/ 配下に個別の Directory.Packages.props が残存: {nested}")


def check_godot_sandbox_boundaries(errors: list[str]) -> int:
    sandbox_dir = ROOT / "sandbox-godot"
    if not sandbox_dir.is_dir():
        return 0

    csprojs = sorted(p for p in sandbox_dir.rglob("*.csproj") if ".godot" not in p.parts)
    csproj = sandbox_dir / "SandboxGodot.csproj"
    if not csproj.exists():
        errors.append("sandbox-godot/SandboxGodot.csproj が存在しない")
        return 0
    if csprojs != [csproj]:
        extras = [p.relative_to(ROOT).as_posix() for p in csprojs if p != csproj]
        errors.append(f"sandbox-godot/ 配下に未管理の .csproj が存在: {extras}")

    version_file = ROOT / "tools" / "godot-version.txt"
    expected_sdk_ver = ""
    if not version_file.exists():
        errors.append("tools/godot-version.txt が存在しない (sandbox-godot 検証に必須)")
    else:
        for raw in version_file.read_text(encoding="utf-8").splitlines():
            line = raw.strip()
            if line.startswith("GODOT_DOTNET_SDK_VERSION="):
                expected_sdk_ver = line.split("=", 1)[1].strip()
                break
        if not expected_sdk_ver:
            errors.append("tools/godot-version.txt に GODOT_DOTNET_SDK_VERSION が未定義")

    tree = ET.parse(csproj)
    root_el = tree.getroot()
    sdk_attr = (root_el.attrib.get("Sdk") or "").strip()
    if expected_sdk_ver and sdk_attr != f"Godot.NET.Sdk/{expected_sdk_ver}":
        errors.append(
            f"sandbox-godot/SandboxGodot.csproj の Sdk ({sdk_attr}) が "
            f"tools/godot-version.txt (Godot.NET.Sdk/{expected_sdk_ver}) と不一致"
        )

    asm_el = root_el.find(".//AssemblyName")
    asm_name = (asm_el.text or "").strip() if asm_el is not None else csproj.stem

    project_godot = sandbox_dir / "project.godot"
    if not project_godot.exists():
        errors.append("sandbox-godot/project.godot が存在しない")
    else:
        pg_text = project_godot.read_text(encoding="utf-8")
        m_asm = re.search(r'^project/assembly_name="([^"]+)"', pg_text, re.MULTILINE)
        if not m_asm:
            errors.append("sandbox-godot/project.godot に project/assembly_name が未定義")
        elif m_asm.group(1) != asm_name:
            errors.append(
                f"sandbox-godot/project.godot の assembly_name ({m_asm.group(1)}) が "
                f"SandboxGodot.csproj の AssemblyName ({asm_name}) と不一致"
            )
        if expected_sdk_ver:
            major_minor = ".".join(expected_sdk_ver.split(".")[:2])
            m_feat = re.search(r'^config/features=PackedStringArray\(([^)]*)\)', pg_text, re.MULTILINE)
            if not m_feat or f'"{major_minor}"' not in m_feat.group(1) or '"C#"' not in m_feat.group(1):
                errors.append(
                    f"sandbox-godot/project.godot の config/features に \"{major_minor}\" および \"C#\" が含まれない"
                )

    ref_count = 0
    for pr in root_el.findall(".//ProjectReference"):
        inc = (pr.attrib.get("Include") or "").replace("\\", "/").strip()
        if not inc:
            continue
        ref_count += 1
        resolved = (csproj.parent / inc).resolve()
        try:
            rel = resolved.relative_to(ROOT).as_posix()
        except ValueError:
            errors.append(f"sandbox-godot/SandboxGodot.csproj がリポジトリ外を参照: {inc}")
            continue
        parts = pathlib.Path(rel).parts
        if len(parts) < 4 or parts[0] != "packages" or parts[2] not in ("src", "Godot"):
            errors.append(
                f"sandbox-godot/SandboxGodot.csproj は packages/<Kit>/src/ または packages/<Kit>/Godot/ 配下のみ参照可能: {rel}"
            )
        if not resolved.exists():
            errors.append(f"sandbox-godot/SandboxGodot.csproj の参照先が存在しない: {rel}")

    for ref in root_el.findall(".//Reference") + root_el.findall(".//PackageReference"):
        inc = (ref.attrib.get("Include") or "").strip()
        if inc.startswith(("UnityEngine", "UnityEditor", "Unity.")):
            errors.append(f"sandbox-godot/SandboxGodot.csproj に Unity 依存が混入: {inc}")

    for comp in root_el.findall(".//Compile"):
        inc = (comp.attrib.get("Include") or "").replace("\\", "/").strip()
        if inc and ("/Unity/" in f"/{inc}" or inc.startswith("../packages/")):
            errors.append(f"sandbox-godot/SandboxGodot.csproj に禁止された Compile Include 参照: {inc}")

    return ref_count


def _read_godot_sdk_version() -> str:
    version_file = ROOT / "tools" / "godot-version.txt"
    if not version_file.exists():
        return ""
    for raw in version_file.read_text(encoding="utf-8").splitlines():
        line = raw.strip()
        if line.startswith("GODOT_DOTNET_SDK_VERSION="):
            return line.split("=", 1)[1].strip()
    return ""


UNITY_USING_RE = re.compile(
    r"^\s*(?:global\s+)?using\s+(?:static\s+)?(?:[A-Za-z_][A-Za-z0-9_]*\s*=\s*)?(?:global::)?(UnityEngine|UnityEditor|Unity\.)",
    re.MULTILINE,
)
UNITY_QUALIFIED_RE = re.compile(
    r"(?<![A-Za-z0-9_.])(?:global::)?(UnityEngine|UnityEditor)\."
)
CS_COMMENT_RE = re.compile(r"//[^\n]*|/\*.*?\*/", re.DOTALL)


def _strip_cs_comments(text: str) -> str:
    return CS_COMMENT_RE.sub("", text)


def _is_unity_ref_name(name: str) -> bool:
    lower = name.strip().lower()
    return lower.startswith(("unityengine", "unityeditor", "unity."))


def check_godot_adapter_boundaries(errors: list[str]) -> int:
    expected_sdk_ver = _read_godot_sdk_version()

    root_cpm = ROOT / "Directory.Packages.props"
    if root_cpm.exists() and expected_sdk_ver:
        cpm_tree = ET.parse(root_cpm)
        for pv in cpm_tree.findall(".//PackageVersion"):
            pkg = (pv.attrib.get("Include") or "").strip()
            ver = (pv.attrib.get("Version") or "").strip()
            if pkg in ("GodotSharp", "Godot.SourceGenerators") and ver != expected_sdk_ver:
                errors.append(
                    f"Directory.Packages.props の {pkg} ({ver}) が "
                    f"tools/godot-version.txt ({expected_sdk_ver}) と不一致"
                )

    adapter_csprojs = sorted(
        p
        for p in ROOT.glob("packages/*/Godot/**/*.csproj")
        if not any(part in ("obj", "bin", ".godot") for part in p.parts)
    )

    for csproj in adapter_csprojs:
        rel_csproj = csproj.relative_to(ROOT).as_posix()
        kit_name = csproj.relative_to(ROOT / "packages").parts[0]
        tree = ET.parse(csproj)
        root_el = tree.getroot()

        sdk_attr = (root_el.attrib.get("Sdk") or "").strip()
        if sdk_attr.startswith("Godot.NET.Sdk/") and expected_sdk_ver:
            if sdk_attr != f"Godot.NET.Sdk/{expected_sdk_ver}":
                errors.append(
                    f"{rel_csproj} の Sdk ({sdk_attr}) が "
                    f"tools/godot-version.txt (Godot.NET.Sdk/{expected_sdk_ver}) と不一致"
                )

        for pr in root_el.findall(".//ProjectReference"):
            inc = (pr.attrib.get("Include") or "").replace("\\", "/").strip()
            if not inc:
                continue
            resolved = (csproj.parent / inc).resolve()
            try:
                rel = resolved.relative_to(ROOT).as_posix()
            except ValueError:
                errors.append(f"{rel_csproj} がリポジトリ外を参照: {inc}")
                continue
            parts = pathlib.Path(rel).parts
            if len(parts) < 4 or parts[0] != "packages" or parts[2] != "src":
                errors.append(
                    f"{rel_csproj} は packages/<Kit>/src/ 配下の Pure C# 本体のみ参照可能: {rel}"
                )
            elif kit_name == "Core" and parts[1] != "Core":
                errors.append(
                    f"Layer 1 Godot アダプタ ({rel_csproj}) が他キットを参照: {rel}"
                )
            elif kit_name not in ("Core", "Debug") and parts[1] == "Debug":
                errors.append(
                    f"Layer 2 Godot アダプタ ({rel_csproj}) が Debug キットへ直接依存: {rel}"
                )
            if not resolved.exists():
                errors.append(f"{rel_csproj} の参照先が存在しない: {rel}")

        for ref in root_el.findall(".//Reference") + root_el.findall(".//PackageReference"):
            inc = (ref.attrib.get("Include") or "").strip()
            if _is_unity_ref_name(inc):
                errors.append(f"{rel_csproj} に Unity 側への逆依存が混入: {inc}")
            if ref.tag == "PackageReference" and inc in ("GodotSharp", "Godot.SourceGenerators"):
                vo = (ref.attrib.get("VersionOverride") or ref.attrib.get("Version") or "").strip()
                if vo and expected_sdk_ver and vo != expected_sdk_ver:
                    errors.append(
                        f"{rel_csproj} の {inc} 版数指定 ({vo}) が tools/godot-version.txt ({expected_sdk_ver}) と不一致"
                    )
            for hp in ref.findall("HintPath"):
                hp_text = (hp.text or "").replace("\\", "/").strip()
                if hp_text and (
                    "/unity/" in f"/{hp_text.lower()}"
                    or "unityengine" in hp_text.lower()
                    or "unityeditor" in hp_text.lower()
                ):
                    errors.append(f"{rel_csproj} の HintPath に Unity 側への逆依存が混入: {hp_text}")

        for comp in root_el.findall(".//Compile"):
            inc = (comp.attrib.get("Include") or "").replace("\\", "/").strip()
            if inc and ("/Unity/" in f"/{inc}" or "/Unity.Editor/" in f"/{inc}" or inc.startswith("..")):
                errors.append(f"{rel_csproj} に禁止された Compile Include 参照: {inc}")

        godot_dir = ROOT / "packages" / kit_name / "Godot"
        for cs_file in sorted(godot_dir.rglob("*.cs")):
            if any(part in ("obj", "bin", ".godot") for part in cs_file.parts):
                continue
            stripped = _strip_cs_comments(cs_file.read_text(encoding="utf-8"))
            m = UNITY_USING_RE.search(stripped)
            if m:
                errors.append(
                    f"{cs_file.relative_to(ROOT).as_posix()} に Unity 側への逆依存 using が混入 ({m.group(1)})"
                )
            else:
                mq = UNITY_QUALIFIED_RE.search(stripped)
                if mq:
                    errors.append(
                        f"{cs_file.relative_to(ROOT).as_posix()} に Unity 側への完全修飾逆依存が混入 ({mq.group(1)}.)"
                    )

    for src_csproj in sorted(ROOT.glob("packages/*/src/**/*.csproj")):
        rel_src = src_csproj.relative_to(ROOT).as_posix()
        root_el = ET.parse(src_csproj).getroot()
        for pr in root_el.findall(".//ProjectReference"):
            inc = (pr.attrib.get("Include") or "").replace("\\", "/").strip()
            if "/Godot/" in f"/{inc}":
                errors.append(f"Pure C# 本体 ({rel_src}) が Godot アダプタへ逆依存: {inc}")
        for ref in root_el.findall(".//Reference") + root_el.findall(".//PackageReference"):
            inc = (ref.attrib.get("Include") or "").strip()
            if inc.lower().startswith("godot"):
                errors.append(f"Pure C# 本体 ({rel_src}) に Godot 依存が混入: {inc}")
        for comp in root_el.findall(".//Compile"):
            inc = (comp.attrib.get("Include") or "").replace("\\", "/").strip()
            if inc and "/Godot/" in f"/{inc}":
                errors.append(f"Pure C# 本体 ({rel_src}) に Godot ソースの Compile Include が混入: {inc}")

    for asmdef in sorted(ROOT.glob("packages/*/Unity/**/*.asmdef")):
        rel_asmdef = asmdef.relative_to(ROOT).as_posix()
        data = json.loads(asmdef.read_text(encoding="utf-8"))
        for ref in data.get("references") or []:
            if ref.endswith(".Godot") or ref.startswith("Godot"):
                errors.append(f"Unity 側 ({rel_asmdef}) が Godot アダプタへ逆依存: {ref}")

    return len(adapter_csprojs)


def check_layer_boundaries(errors: list[str]) -> int:
    checked_asmdefs = 0
    if (ROOT / "packages" / "SignalRouter").exists():
        errors.append("廃止済みパッケージ packages/SignalRouter が残存")

    for pjson in sorted(ROOT.glob("packages/**/package.json")):
        data = json.loads(pjson.read_text(encoding="utf-8"))
        deps = data.get("dependencies") or {}
        rel = pjson.relative_to(ROOT).as_posix()
        for dep in deps:
            if dep in DEPRECATED_PACKAGE_NAMES:
                errors.append(f"{rel} が廃止パッケージ {dep} に依存")
        kit_name = pjson.relative_to(ROOT / "packages").parts[0]
        if kit_name == "Core":
            for dep in deps:
                if dep.startswith("com.dreamingdog0529."):
                    errors.append(f"Layer 1 ({rel}) が他 UnityKits パッケージ {dep} に依存")
        elif kit_name != "Debug":
            if DEBUG_PACKAGE_NAME in deps:
                errors.append(f"Layer 2 ({rel}) が {DEBUG_PACKAGE_NAME} を必須依存に含めている")

    for asmdef in sorted(ROOT.glob("packages/**/*.asmdef")):
        checked_asmdefs += 1
        data = json.loads(asmdef.read_text(encoding="utf-8"))
        rel = asmdef.relative_to(ROOT).as_posix()
        parts = asmdef.relative_to(ROOT / "packages").parts
        kit_name = parts[0]
        is_test = "Tests" in parts
        refs = data.get("references") or []
        version_defines = data.get("versionDefines") or []
        define_constraints = set(data.get("defineConstraints") or [])

        if kit_name == "Core" and not is_test:
            for ref in refs:
                if ref.startswith("UnityKits.") and not ref.startswith("UnityKits.Core"):
                    errors.append(f"Layer 1 ランタイム ({rel}) が他キットアセンブリ {ref} を参照")

        references_debug = any(r == "UnityKits.Debug" or r.startswith("UnityKits.Debug.") for r in refs)
        if kit_name not in ("Core", "Debug") and references_debug:
            debug_defines = [
                vd.get("define", "")
                for vd in version_defines
                if vd.get("name") == DEBUG_PACKAGE_NAME and vd.get("define")
            ]
            if not debug_defines:
                errors.append(
                    f"Layer 2 ({rel}) が UnityKits.Debug 系アセンブリを参照しているが {DEBUG_PACKAGE_NAME} の versionDefines ガードが未設定"
                )
            elif not any(d in define_constraints for d in debug_defines):
                errors.append(
                    f"Layer 2 ({rel}) が UnityKits.Debug 系アセンブリを参照しているが defineConstraints に {debug_defines} が未設定"
                )

    return checked_asmdefs


def _kit_dirs() -> list[pathlib.Path]:
    return sorted(d for d in (ROOT / "packages").iterdir() if d.is_dir())


def check_kit_slnx_coverage(errors: list[str]) -> int:
    checked = 0
    for kit_dir in _kit_dirs():
        csprojs = sorted(c.relative_to(kit_dir).as_posix() for c in kit_dir.rglob("*.csproj"))
        if not csprojs:
            continue
        checked += 1
        slnx = kit_dir / f"{kit_dir.name}.slnx"
        if not slnx.exists():
            errors.append(f"{slnx.relative_to(ROOT).as_posix()} が存在しない")
            continue
        listed = [
            el.attrib["Path"].replace("\\", "/")
            for el in ET.parse(slnx).getroot().iter("Project")
        ]
        rel = slnx.relative_to(ROOT).as_posix()
        for missing in sorted(set(csprojs) - set(listed)):
            errors.append(f"{rel} に {missing} が未収録")
        for extra in sorted(set(listed) - set(csprojs)):
            errors.append(f"{rel} に実在しない {extra} が収録されている")
        if len(listed) != len(set(listed)):
            errors.append(f"{rel} に重複した収録がある")
    return checked


def _readme_mentions(text: str, csproj: pathlib.Path) -> bool:
    return re.search(re.escape(csproj.name) + r"(?![A-Za-z0-9_.-])", text) is not None


def check_readme_csproj_coverage(errors: list[str]) -> int:
    checked = 0
    for kit_dir in _kit_dirs():
        readme = kit_dir / "README.md"
        if not readme.exists():
            continue
        text = readme.read_text(encoding="utf-8")
        csprojs = sorted(kit_dir.rglob("*.csproj"))
        groups = [
            [c for c in csprojs if c.relative_to(kit_dir).parts[0] in ("src", "Godot")],
            [c for c in csprojs if c.relative_to(kit_dir).parts[0] == "tests"],
        ]
        for group in groups:
            # Why not: csproj を1件も書かない書式の README へ表の新設を強制しない
            if not any(_readme_mentions(text, c) for c in group):
                continue
            checked += 1
            for csproj in group:
                if not _readme_mentions(text, csproj):
                    errors.append(
                        f"{readme.relative_to(ROOT).as_posix()} に "
                        f"{csproj.relative_to(ROOT).as_posix()} が未記載"
                    )
    return checked


def _property(root_el: ET.Element, name: str) -> str:
    values = [(el.text or "").strip() for el in root_el.findall(f".//PropertyGroup/{name}")]
    return values[-1] if values else ""


def check_packable_libraries(errors: list[str]) -> int:
    checked = 0
    for csproj in sorted(ROOT.glob("packages/**/*.csproj")):
        root_el = ET.parse(csproj).getroot()
        if _property(root_el, "IsPackable").lower() != "true":
            continue
        # Why not: PackAsTool のツール配布形は意図の確認なしにビルド時生成へ変えない
        if _property(root_el, "PackAsTool").lower() == "true":
            continue
        checked += 1
        rel = csproj.relative_to(ROOT).as_posix()
        if _property(root_el, "GeneratePackageOnBuild").lower() != "true":
            errors.append(f"{rel} に GeneratePackageOnBuild=true がない")
        readme_file = _property(root_el, "PackageReadmeFile")
        if not readme_file:
            errors.append(f"{rel} に PackageReadmeFile がない")
            continue
        packed = [
            el
            for tag in ("None", "Content")
            for el in root_el.findall(f".//{tag}")
            if (el.attrib.get("Pack") or "").strip().lower() == "true"
            and pathlib.PureWindowsPath(el.attrib.get("Include") or "").name == readme_file
        ]
        if not packed:
            errors.append(f"{rel} に {readme_file} を同梱する項目がない")
    return checked


def main() -> int:
    errors: list[str] = []
    csproj_count = check_slnx_coverage(errors)
    ver_count = check_versions(errors)
    check_nuget_symbol_defaults(errors)
    upm_url_count = check_upm_readme_urls(errors)
    tf_count = check_target_frameworks(errors)
    check_cpm_layout(errors)
    godot_ref_count = check_godot_sandbox_boundaries(errors)
    godot_adapter_count = check_godot_adapter_boundaries(errors)
    asmdef_count = check_layer_boundaries(errors)
    kit_slnx_count = check_kit_slnx_coverage(errors)
    readme_group_count = check_readme_csproj_coverage(errors)
    packable_count = check_packable_libraries(errors)

    if errors:
        for err in errors:
            print(f"ERROR: {err}", file=sys.stderr)
        return 1

    print(
        f"check-repo-consistency: OK ({csproj_count} プロジェクト収録一致 / "
        f"{ver_count} キット版数一致・重複なし / {upm_url_count} UPM URL記載確認 / {tf_count} 非SGプロジェクト TFM 適合 / "
        f"CPM 構成正常 / Godot参照 {godot_ref_count} 件・Godotアダプタ {godot_adapter_count} 件境界適合 / "
        f"{asmdef_count} asmdef 3層境界適合 / {kit_slnx_count} キット slnx 収録一致 / "
        f"README 記載 {readme_group_count} 群網羅 / 配布ライブラリ {packable_count} 件同梱形一致)"
    )
    return 0


if __name__ == "__main__":
    sys.exit(main())
