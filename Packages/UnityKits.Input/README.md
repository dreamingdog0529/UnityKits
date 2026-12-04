# UnityKits.Input

Unity Input System のアセット管理、マップ切替、ポーリング読み取り、イベント購読、永続化付きリバインドを `InputService` を中心に統合する UPM パッケージ。バージョンは `0.3.0`。

## 構成

- `UnityKits.Input` — ライフサイクル管理、マップスタック、読み取りハンドル、イベント購読、リバインドを提供するコアアセンブリ
- `UnityKits.Input.R3` — `com.cysharp.r3` 導入時に自動有効化される R3 購読アダプタ

## 入れ方

```json
"com.dreamingdog0529.input": "https://github.com/dreamingdog0529/UnityKits.git?path=/Packages/UnityKits.Input"
```

必須依存は UniTask、Unity Input System、および `Microsoft.Extensions.Logging.Abstractions`。R3 アダプタは `com.cysharp.r3` の存在に応じて自動で有効化される。詳細は [InputのREADME](../../Input/README.md) を参照。
