# clone ごとに一度だけ実行する: pre-commit フック（tools/lint.sh）を有効化する。
Set-Location (Join-Path $PSScriptRoot "..")
git config core.hooksPath .githooks
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    Write-Host "dotnet が PATH にありません。.NET SDK をインストールし、PATH を通してからコミットしてください。"
    exit 1
}
Write-Host "hooks を有効化しました (core.hooksPath=.githooks)"
