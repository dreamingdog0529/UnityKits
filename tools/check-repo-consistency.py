#!/usr/bin/env python3
"""リポジトリ横断の整合性検証スクリプト。

以下を静的検証する:
1. UnityKits.slnx と packages/**/*.csproj の収録網羅性
2. 各キットの Directory.Build.props の <Version> と Unity/package.json の version の一致
3. SourceGenerator 以外の全プロジェクトで netstandard2.0 が混入していないこと
4. ルートおよび sandbox/ の Directory.Packages.props の存在と packages/ 配下での重複禁止
5. 3 層依存境界（Layer 1 Core の独立性、Layer 2 の Debug 任意参照ガード、廃止パッケージ不在）
"""

import json
import pathlib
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


def check_cpm_layout(errors: list[str]) -> None:
    root_cpm = ROOT / "Directory.Packages.props"
    sandbox_cpm = ROOT / "sandbox" / "Directory.Packages.props"
    if not root_cpm.exists():
        errors.append("ルートに Directory.Packages.props が存在しない")
    if not sandbox_cpm.exists():
        errors.append("sandbox/Directory.Packages.props が存在しない (Unity 自動生成 .csproj の NU1008 防止に必須)")
    nested = sorted(p.relative_to(ROOT).as_posix() for p in (ROOT / "packages").glob("**/Directory.Packages.props"))
    if nested:
        errors.append(f"packages/ 配下に個別の Directory.Packages.props が残存: {nested}")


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
    asmdef_count = check_layer_boundaries(errors)

    if errors:
        for err in errors:
            print(f"ERROR: {err}", file=sys.stderr)
        return 1

    print(
        f"check-repo-consistency: OK ({csproj_count} プロジェクト収録一致 / "
        f"{ver_count} キット版数一致 / {tf_count} 非SGプロジェクト TFM 適合 / "
        f"CPM 構成正常 / {asmdef_count} asmdef 3層境界適合)"
    )
    return 0


if __name__ == "__main__":
    sys.exit(main())
