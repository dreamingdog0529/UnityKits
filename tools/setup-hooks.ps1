# clone ごとに一度だけ実行する: Git フック（pre-commit・commit-msg）を有効化する。
$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot "..")
git config core.hooksPath .githooks
if ($LASTEXITCODE -ne 0) {
    Write-Host "git config に失敗しました。Git がインストールされているか確認してください。"
    exit 1
}
$hooksPath = git config --get core.hooksPath
if ($LASTEXITCODE -ne 0 -or $hooksPath -ne ".githooks") {
    Write-Host "core.hooksPath の設定を確認できませんでした。"
    exit 1
}
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    Write-Host "dotnet が PATH にありません。.NET SDK をインストールし、PATH を通してからコミットしてください。"
    exit 1
}
Write-Host "hooks を有効化しました (core.hooksPath=.githooks)"
