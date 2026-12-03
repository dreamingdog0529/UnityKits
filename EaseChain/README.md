# UnityKits.EaseChain

値を時間で動かすトゥイーンを担うパッケージ

## 概要

値を時間で動かすための、小さなトゥイーンライブラリ。遅延やループ、相対トゥイーンに対応し、先に動いているトゥイーンをキャンセルして置き換える指定もできる。毎フレームの更新では割り当てが発生しない。

トゥイーンを並べて再生するシーケンスの API は持たない。直列や並行の組み立ては、ホスト側でハンドルをつないで行う。

## できること

- 開始値から終了値までを、イージングを指定して時間で動かす
- 遅延、ループ、相対トゥイーン、スケールされない時間での駆動
- 先に動いているトゥイーンをキャンセルして置き換える再生
- Unity の Transform と CanvasGroup への拡張メソッド
- UniTask での完了待ちと、R3 での進捗の購読

## 入れ方

.NET では NuGet の `UnityKits.EaseChain.Core` を使う。UniTask で完了を待ちたい場合は `UnityKits.EaseChain.UniTask`、R3 は `UnityKits.EaseChain.R3`。Unity では UPM を足すだけ。Core の DLL は UPM 側に同梱されている。

```json
"com.dreamingdog0529.easechain": "https://github.com/dreamingdog0529/UnityKits.git?path=/Packages/EaseChain.Unity"
```

## 主な型

名前空間は UnityKits.EaseChain。

- Tween — トゥイーンの入口。Create でビルダーを作る
- TweenBuilder — 絶対トゥイーンの組み立て。ReplacePrevious で置き換えを指定し、Start で開始する
- RelativeTweenBuilder — 相対トゥイーンの組み立て。Tween.CreateRelative で作り、置き換えの指定は持たない
- LoopMode — 繰り返しの形。Restart は先頭から再生し直し、PingPong は往復する
- TweenHandle — 開始済みトゥイーンのハンドル。完了とキャンセルの通知登録と、キャンセルを行う
- TweenEngine — 駆動側。Update と UpdateUnscaled が静的メソッド
- Ease — イージングの列挙。31種の値を持つ
- Easing — Ease と進捗から値を計算する

## 使い方

### .NET で動かす

```csharp
var handle = Tween.Create(0f, 10f, 1f)
    .SetEase(Ease.OutCubic)
    .SetLoops(2)
    .Start(state, (value, s) => s.Apply(value));
handle.OnComplete(state, s => s.OnFinished());
```

.NET では駆動はホストの責任になる。毎ティック、通常のデルタ時間とスケールされないデルタ時間を TweenDriver.Tick へ渡す。

```csharp
TweenDriver.Tick(deltaTime, unscaledDeltaTime);
```

### 完了を待つ、進捗を購読する

```csharp
await handle.ToUniTask();

handle.ObserveProgress().Subscribe(progress => Apply(progress));
```

ToUniTask は UnityKits.EaseChain.UniTask、ObserveProgress は UnityKits.EaseChain.R3 の拡張。

### Unity で動かす

```csharp
// 2秒かけて (3, 0, 0) へ
transform.TweenPosition(new Vector3(3f, 0f, 0f), 2f, Ease.OutCubic);
```

拡張メソッドは名前空間 UnityKits.EaseChain.Unity にある。対象は Transform の位置・回転・スケール、RectTransform のアンカー位置とサイズ、CanvasGroup の不透明度。イージングは Ease のほか、SetCurve で AnimationCurve も渡せる。補間は Vector2、Vector3、Color、Quaternion に対応する。

Unity ではドライバが自動で組み込まれ、PlayerLoop から駆動する。ホスト側の配線は要らない。

## 振る舞い

- ReplacePrevious を指定した絶対トゥイーンを開始すると、同じ対象とプロパティで動いているトゥイーンはキャンセルされ、新しいトゥイーンに置き換わる。相対トゥイーンは置き換えの対象にならず、置き換える側にもならない
- ループの Restart は繰り返しのたびに先頭から再生し直す。相対トゥイーンでは繰り返すたびに変化量が加算され続ける。PingPong は往復し、相対トゥイーンでは開始値を中心に往復する
- 遅延の間は値の更新がなく、進捗は 0 のままになる
- Cancel での OnCancel 通知は1回だけ。完了したハンドルへの操作は世代チェックで無効になる
- 更新経路で割り当てが発生しないことはテストで固定されている
