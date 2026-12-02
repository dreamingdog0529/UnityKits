# SignalRouter

UI操作のシミュレーションとリプレイを担うパッケージ

## 概要

UI 操作を構造化コマンドとして扱うライブラリ。操作を記録してそのまま再生できるので、デバッグが再現可能になる。主な入り口は CLI で、コアは Pure C# で書かれている。

## 入れ方

コアは NuGet の `SignalRouter.Contracts` / `SignalRouter.Kernel` / `SignalRouter.AdapterSdk` などから参照する。Unity adapter は UPM で入れる。

```json
"com.dreamingdog0529.signalrouter.unity": "https://github.com/dreamingdog0529/UnityKits.git?path=/SignalRouter/src/SignalRouter.Unity/Assets/SignalRouter.Adapter.Unity"
```
