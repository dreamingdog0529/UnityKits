#!/usr/bin/env python3
"""USS 静的ルール検査。

検査ルール:
1. タイプセレクタ禁止（Button / Label / VisualElement 等の型名セレクタを禁止し、クラスまたは :root を使う）
2. 色と文字サイズは CSS 変数のみ（通常プロパティおよび --unity-* 組み込み変数への直書きを禁止し、var(--...) を必須とする）
"""

import re
import sys
from pathlib import Path

COLOR_PROPERTIES = {
    "color",
    "background-color",
    "border-color",
    "border-top-color",
    "border-right-color",
    "border-bottom-color",
    "border-left-color",
    "-unity-background-image-tint-color",
    "-unity-text-outline-color",
    "--unity-cursor-color",
    "--unity-selection-color",
}

FONT_SIZE_PROPERTIES = {
    "font-size",
}

VAR_ONLY_RE = re.compile(r"^var\(\s*--[a-zA-Z0-9_-]+\s*\)$")
ALLOWED_KEYWORDS = {"initial", "inherit", "none"}

# セレクタ内の型名（先頭が英字で、直前が . # : - でない識別子）を検出する
TYPE_SELECTOR_RE = re.compile(r"(?:^|[\s,>+~])([A-Za-z][A-Za-z0-9_-]*)")


def strip_comments_preserve_lines(text: str) -> str:
    def repl(match: re.Match[str]) -> str:
        return "\n" * match.group(0).count("\n")

    return re.sub(r"/\*.*?\*/", repl, text, flags=re.DOTALL)


def check_uss_text(path_label: str, text: str) -> list[str]:
    violations: list[str] = []
    cleaned = strip_comments_preserve_lines(text)

    # ルールブロックを { ... } で走査（USS はネストなし、@import 等の行文を飛ばす）
    pos = 0
    length = len(cleaned)
    while pos < length:
        brace_open = cleaned.find("{", pos)
        if brace_open == -1:
            break
        brace_close = cleaned.find("}", brace_open + 1)
        if brace_close == -1:
            line = cleaned.count("\n", 0, brace_open) + 1
            violations.append(f"{path_label}:{line}: 閉じ括弧 '}}' が見つかりません")
            break

        header = cleaned[pos:brace_open]
        # @import ...; などの先行文を除外してセレクタ部分だけ取る
        last_semi = header.rfind(";")
        selector_raw = header[last_semi + 1 :] if last_semi != -1 else header
        selector_start_offset = pos + (last_semi + 1 if last_semi != -1 else 0)
        selector_line = cleaned.count("\n", 0, selector_start_offset) + 1

        selector_trimmed = selector_raw.strip()
        if selector_trimmed and not selector_trimmed.startswith("@"):
            for sel_part in selector_trimmed.split(","):
                part = sel_part.strip()
                if not part:
                    continue
                for match in TYPE_SELECTOR_RE.finditer(part):
                    type_name = match.group(1)
                    violations.append(
                        f"{path_label}:{selector_line}: タイプセレクタ '{type_name}' は禁止です（クラスセレクタを使用してください）"
                    )

        body = cleaned[brace_open + 1 : brace_close]
        body_offset = brace_open + 1
        cur = 0
        for raw_decl in body.split(";"):
            decl = raw_decl.strip()
            decl_line = cleaned.count("\n", 0, body_offset + cur) + 1
            cur += len(raw_decl) + 1
            if not decl or ":" not in decl:
                continue
            prop, val = decl.split(":", 1)
            prop = prop.strip().lower()
            val = val.strip()

            if prop in COLOR_PROPERTIES:
                if val not in ALLOWED_KEYWORDS and not VAR_ONLY_RE.match(val):
                    violations.append(
                        f"{path_label}:{decl_line}: '{prop}: {val}' に色値を直書きしています（var(--...) を使用してください）"
                    )
            elif prop in FONT_SIZE_PROPERTIES:
                if val not in ALLOWED_KEYWORDS and not VAR_ONLY_RE.match(val):
                    violations.append(
                        f"{path_label}:{decl_line}: '{prop}: {val}' に文字サイズを直書きしています（var(--...) を使用してください）"
                    )

        pos = brace_close + 1

    return violations


def main(argv: list[str]) -> int:
    if argv:
        paths = [Path(p) for p in argv]
    else:
        root = Path(__file__).resolve().parent.parent
        paths = [
            p
            for p in sorted(root.rglob("*.uss"))
            if "Library" not in p.parts
            and "Temp" not in p.parts
            and "obj" not in p.parts
            and "bin" not in p.parts
        ]

    all_violations: list[str] = []
    for path in paths:
        if not path.is_file():
            continue
        text = path.read_text(encoding="utf-8")
        all_violations.extend(check_uss_text(str(path), text))

    if all_violations:
        for v in all_violations:
            print(v, file=sys.stderr)
        print(f"check-uss: {len(all_violations)} 件のルール違反が見つかりました", file=sys.stderr)
        return 1

    print(f"check-uss: OK（{len(paths)} ファイル検査、違反 0 件）")
    return 0


if __name__ == "__main__":
    raise SystemExit(main(sys.argv[1:]))
