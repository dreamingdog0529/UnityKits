# DebugContracts

デバッグ情報の公開契約を担うパッケージ

## 概要

機能ごとのデバッグ状態、操作できる要素、エンティティを、デバッグ用スナップショットへ同じ形で出すための契約。ホストは状態の出し手と操作要素を DI に登録し、スナップショット側は登録済みのものをまとめて受け取る。

## 入れ方

UPM で入れる。

```json
"com.dreamingdog0529.debug-contracts": "https://github.com/dreamingdog0529/UnityKits.git?path=/DebugContracts/src/DebugContracts.Unity/Assets/DebugContracts.Unity"
```

System.Text.Json 8.0.5（NuGet）を、プロジェクトを開く前に NuGetForUnity で復元しておく必要がある。

## DebugContracts.UI

登録済みの状態と操作要素をゲーム内のパネルで表示・操作するためのビューア。別パッケージで入れる。

```json
"com.dreamingdog0529.debug-contracts.ui": "https://github.com/dreamingdog0529/UnityKits.git?path=/DebugContracts/src/DebugContracts.Unity/Assets/DebugContracts.UI"
```
