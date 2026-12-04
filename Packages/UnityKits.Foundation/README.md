# UnityKits.Foundation

汎用プリミティブと階層時間管理を提供する最下層 UPM パッケージ。バージョンは `0.2.0`。

## 構成

- `UnityKits.Foundation` — 外部依存ゼロのプリミティブ層。`CompositeProgress` と `ReusableCancellationTokenSource` を公開する
- `UnityKits.Foundation.Time` — R3 のみに依存する階層時間管理層。`Time<TChannels>`、`TimeChannel`、`TimeChannelsAttribute` を公開する
- `Analyzers/UnityKits.Foundation.Time.SourceGenerator.dll` — `[TimeChannels]` を補完する Roslyn 増分ソースジェネレータ

## 入れ方

```json
"com.dreamingdog0529.foundation": "https://github.com/dreamingdog0529/UnityKits.git?path=/Packages/UnityKits.Foundation"
```

外部依存は `com.cysharp.r3` のみ。詳細は [FoundationのREADME](../../Foundation/README.md) を参照。
