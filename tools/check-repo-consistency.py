#!/usr/bin/env python3
"""リポジトリ横断の整合性検証スクリプト。

以下を静的検証する:
1. UnityKits.slnx と packages/**/*.csproj の収録網羅性
2. 各キットの Directory.Build.props の <Version> と Unity/package.json の version の一致
3. SourceGenerator 以外の全プロジェクトで netstandard2.0 が混入していないこと
4. ルート・sandbox/・sandbox-godot/ の Directory.Packages.props 構成と packages/ 配下での重複禁止
5. sandbox-godot/ の Godot SDK 版数・project.godot 整合・Pure C# (packages/<Kit>/src/) 参照境界
6. 3 層依存境界（Layer 1 Core の独立性、Layer 2 の Debug 任意参照ガード、廃止パッケージ不在）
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
        if len(parts) < 4 or parts[0] != "packages" or parts[2] != "src":
            errors.append(
                f"sandbox-godot/SandboxGodot.csproj は packages/<Kit>/src/ 配下の Pure C# のみ参照可能: {rel}"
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


def main() -> int:
    errors: list[str] = []
    csproj_count = check_slnx_coverage(errors)
    ver_count = check_versions(errors)
    tf_count = check_target_frameworks(errors)
    check_cpm_layout(errors)
    godot_ref_count = check_godot_sandbox_boundaries(errors)
    asmdef_count = check_layer_boundaries(errors)

    if errors:
        for err in errors:
            print(f"ERROR: {err}", file=sys.stderr)
        return 1

    print(
        f"check-repo-consistency: OK ({csproj_count} プロジェクト収録一致 / "
        f"{ver_count} キット版数一致 / {tf_count} 非SGプロジェクト TFM 適合 / "
        f"CPM 構成正常 / Godot参照 {godot_ref_count} 件境界適合 / {asmdef_count} asmdef 3層境界適合)"
    )
    return 0


if __name__ == "__main__":
    sys.exit(main())
