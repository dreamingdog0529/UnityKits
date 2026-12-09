#!/usr/bin/env python3
"""リポジトリ横断の整合性検証スクリプト。

以下を静的検証する:
1. UnityKits.slnx と packages/**/*.csproj の収録網羅性
2. 各キットの Directory.Build.props の <Version> と Unity/package.json の version の一致
3. SourceGenerator 以外の全プロジェクトで netstandard2.0 が混入していないこと
4. ルートおよび sandbox/ の Directory.Packages.props の存在と packages/ 配下での重複禁止
"""

import json
import pathlib
import sys
import xml.etree.ElementTree as ET

ROOT = pathlib.Path(__file__).resolve().parent.parent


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
        if "ReadAllText" in dbp_ver and (kit_dir / "VERSION").exists():
            dbp_ver = (kit_dir / "VERSION").read_text(encoding="utf-8").strip()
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


def main() -> int:
    errors: list[str] = []
    csproj_count = check_slnx_coverage(errors)
    ver_count = check_versions(errors)
    tf_count = check_target_frameworks(errors)
    check_cpm_layout(errors)

    if errors:
        for err in errors:
            print(f"ERROR: {err}", file=sys.stderr)
        return 1

    print(
        f"check-repo-consistency: OK ({csproj_count} プロジェクト収録一致 / "
        f"{ver_count} キット版数一致 / {tf_count} 非SGプロジェクト TFM 適合 / CPM 構成正常)"
    )
    return 0


if __name__ == "__main__":
    sys.exit(main())
