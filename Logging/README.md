# Logging

ログの出力側を担うパッケージ

## 概要

ログの実装側。ZLogger によるファイルとコンソールへの出力、カテゴリ別のレベル切り替え、直近ログのリングバッファを担う。各ライブラリは Logging に依存せず、Microsoft.Extensions.Logging の `ILogger` / `ILoggerFactory` で直接ログを出す。ホストが `ILoggerFactory` を渡したときだけ出力され、渡さなければ Unity 側も .NET 側も無出力になる。

## 入れ方

UPM で入れる。

```json
"com.dreamingdog0529.logging": "https://github.com/dreamingdog0529/UnityKits.git?path=/Logging/src/Logging.Unity/Assets/Logging"
```

ファイル出力には NuGet の ZLogger などを使うため、導入先では NuGetForUnity で対象パッケージを入れておく前提。Unity コンソールへの出力は ZLogger の UPM パッケージがある環境でのみ有効になり、その場合は UnityKitsLoggerFactoryWithUnityDebug を使う。

## Logging.UI

リングバッファのログをゲーム内で見るためのビューア。別パッケージで入れる。

```json
"com.dreamingdog0529.logging.ui": "https://github.com/dreamingdog0529/UnityKits.git?path=/Logging/src/Logging.Unity/Assets/Logging.UI"
```
