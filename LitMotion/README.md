# LitMotion

Unity のトゥイーンは LitMotion を使う。このフォルダは、LitMotion へ移行した理由と、自前で残した置き換え拡張の置き場を記録する。

## 採用

トゥイーンのエンジンは LitMotion の v2 系を使う。自前のトゥイーンエンジンは持たない。以前の自前パッケージ EaseChain は廃止し、.NET 側のコアも残していない。

## ReplacePrevious 拡張

LitMotion には、同じ対象とプロパティで動いているトゥイーンを新しいトゥイーンで置き換える機能が無い。その意味論だけを薄い拡張として `Packages/LitMotion.ReplacePrevious` に残す。

```csharp
using LitMotion;
using UnityKits.LitMotion;

MotionHandle handle = LMotion
    .Create(transform.position, new Vector3(3f, 0f, 0f), 2f)
    .WithEase(Ease.OutCubic)
    .ReplacePrevious(transform, MotionProperty.Position)
    .BindToPosition(transform);
```

新しいトゥイーンの開始時に、登録表にある前回のハンドルを Cancel する。対象とプロパティの組が違えば置き換えは起きない。相対トゥイーンは置き換えの対象にしない。相対の動きが要る場合は、この拡張を通さず LitMotion のまま使う。

ループの指定は LitMotion の語彙を使う。以前の PingPong は `LoopType.Yoyo`、Restart は `LoopType.Restart` に対応する。

## 再検討の条件

Unity 外の .NET 消費側が実際に現れた時点でだけ、最小のコアを再び切り出すかを改めて判断する。現れていない需要では再検討しない。
