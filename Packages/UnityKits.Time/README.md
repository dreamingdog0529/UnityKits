# UnityKits.Time

外部依存ゼロの階層時間管理とソースジェネレータを提供する UPM パッケージ。バージョンは `0.1.0`。

## 構成

- `UnityKits.Time` — エンジン非依存・外部依存ゼロのコアアセンブリ
- `UnityKits.Time.Unity` — Unity `PlayerLoop` へ差し込む駆動拡張アセンブリ
- `UnityKits.Time.R3` — `com.cysharp.r3` 導入時に自動有効化される R3 購読アダプタ
- `UnityKits.Time.VContainer` — `jp.hadashikick.vcontainer` 導入時に自動有効化される VContainer 登録アダプタ
- `Analyzers/UnityKits.Time.SourceGenerator.dll` — `[TimeChannels]` 階層を生成する Roslyn 増分ソースジェネレータ

## 入れ方

```json
"com.dreamingdog0529.time": "https://github.com/dreamingdog0529/UnityKits.git?path=/Packages/UnityKits.Time"
```

必須の外部依存はない。R3・VContainer 向けアダプタは対象パッケージの存在に応じて自動で有効化される。詳細は [TimeのREADME](../../Time/README.md) を参照。
