# EaseChain

値を時間で動かすトゥイーンを担うパッケージ

## 概要

値を時間で動かすための、小さなトゥイーンライブラリ。遅延やループ、相対トゥイーンに対応し、競合するトゥイーンは自動でキャンセルされる。毎フレームの更新では割り当てが発生しない。

## 入れ方

.NET では NuGet の `EaseChain.Core` を使う。UniTask で完了を待ちたい場合は `EaseChain.UniTask`、R3 は `EaseChain.R3`。Unity では NuGetForUnity で Core を入れてから UPM を足す。

```json
"com.dreamingdog0529.easechain": "https://github.com/dreamingdog0529/UnityKits.git?path=/EaseChain/src/EaseChain.Unity/Assets/EaseChain.Unity"
```

## 使い方

```csharp
// 2秒かけて (3, 0, 0) へ
transform.TweenPosition(new Vector3(3f, 0f, 0f), 2f, Ease.OutCubic);
```
