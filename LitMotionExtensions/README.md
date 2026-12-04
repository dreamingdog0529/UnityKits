# UnityKits.LitMotionExtensions

LitMotion 向け拡張を担うパッケージ

## 概要

トゥイーンのエンジンには LitMotion の v2 系を使い、自前のトゥイーンエンジンは持たない。LitMotion 本体は UPM の依存として引き、このパッケージには同じ対象とプロパティで動いている前回のモーションを置き換える薄い拡張だけを置く。

## 入れ方

UPM で入れる。バージョンは `0.3.0`。

```json
"com.dreamingdog0529.litmotionextensions": "https://github.com/dreamingdog0529/UnityKits.git?path=/LitMotionExtensions/Unity"
```

ランタイムのアセンブリ名は `UnityKits.LitMotionExtensions` で、依存アセンブリは `LitMotion` のみ。`BindToPosition` や `BindToLocalScale` などの標準バインドを使う場合は利用側で `LitMotion.Extensions` を参照する。

## 公開型

名前空間は `UnityKits.LitMotionExtensions`。公開型は次の 2 型のみ。

- `MotionProperty` — 操作対象のプロパティを識別する値型。組み込みの標準プロパティと、一意な識別子を発行する `Create` を備える
- `ReplacePreviousExtensions` — 開始済みの `MotionHandle` に対して前回のモーションを置き換える拡張メソッド `ReplacePrevious` を提供する静的クラス

## 型の関係

```mermaid
classDiagram
    class ReplacePreviousExtensions {
        +ReplacePrevious(handle, target, property)$ MotionHandle
    }
    class MotionProperty {
        +Position$ MotionProperty
        +LocalScale$ MotionProperty
        +Alpha$ MotionProperty
        +Create(name)$ MotionProperty
    }
    class MotionHandle["MotionHandle (LitMotion)"]
    ReplacePreviousExtensions ..> MotionHandle : 拡張対象
    ReplacePreviousExtensions ..> MotionProperty : 置き換えの単位
```

`ReplacePreviousExtensions` が LitMotion の `MotionHandle` へ後置で働き、置き換えの単位は `MotionProperty` で識別する。

## 使い方

### 標準バインドと組み合わせて使う

LitMotion 標準の `Bind*` や `RunWithoutBinding` で開始した `MotionHandle` に対し、後置で `ReplacePrevious` を呼ぶ。`AddTo` との順序は問わない。

```csharp
using LitMotion;
using LitMotion.Extensions;
using UnityEngine;
using UnityKits.LitMotionExtensions;

MotionHandle handle = LMotion
    .Create(transform.localScale, Vector3.one * 1.2f, 0.3f)
    .WithEase(Ease.OutQuad)
    .BindToLocalScale(transform)
    // 同じ対象とプロパティで動いている前回モーションを、ここで同期的にキャンセルして置き換える
    .ReplacePrevious(transform, MotionProperty.LocalScale)
    .AddTo(transform);
```

組み込みの `MotionProperty` は次の 8 つを用意している。

- `MotionProperty.Position` — ワールド座標の位置
- `MotionProperty.LocalPosition` — ローカル座標の位置
- `MotionProperty.Rotation` — ワールド空間の回転
- `MotionProperty.LocalRotation` — ローカル空間の回転
- `MotionProperty.LocalScale` — ローカルスケール
- `MotionProperty.AnchoredPosition` — `RectTransform` のアンカー位置
- `MotionProperty.SizeDelta` — `RectTransform` のサイズ差分
- `MotionProperty.Alpha` — 透明度

### カスタムプロパティを使う

組み込み以外のプロパティを扱う場合は、`MotionProperty.Create` で識別子を発行して `static readonly` フィールドに保持する。同じ名前を指定しても呼び出しごとに別の識別子になるため、無関係な機能同士で衝突しない。

```csharp
// Create の識別子は呼び出しごとに一意になるため、発行したものを保持して使い回す
private static readonly MotionProperty Dissolve = MotionProperty.Create(nameof(Dissolve));

MotionHandle handle = LMotion
    .Create(0f, 1f, 0.4f)
    .Bind(material, (value, target) => target.SetFloat("_Dissolve", value))
    .ReplacePrevious(material, Dissolve);
```

## 振る舞いと契約

- `ReplacePrevious` は、同じ対象とプロパティに登録されているアクティブな前回モーションを同期的にキャンセルし、新しいハンドルを登録する
- 対象またはプロパティが違えば置き換えは起きない。`ReplacePrevious` を通していないモーションとも干渉しない
- 相対モーションは置き換えの対象にしない。相対的な変化を重ねるモーションでは本拡張を使わず、LitMotion をそのまま使う
- `WithBindOnSchedule(true)` を併用した場合、新しいモーションの初期値が即時適用された後に前回モーションの `OnCancel` が走る
- `target` が `null` の場合は `ArgumentNullException`、`property` が既定値の場合は `ArgumentException` を送出する
- `target` がネイティブ破棄済みの場合、または渡したハンドルがすでに非アクティブな場合は、既存の登録エントリをキャンセルして削除し、新しいハンドルは登録せずにそのまま返す
- 同一のハンドルを同じ対象とプロパティへ再度登録した場合は何もしない
- `OnCancel` からの再入開始があった場合は最も外側の最新呼び出しが優先され、再入の連鎖が上限を超えると `InvalidOperationException` を送出する
- 完了済みやキャンセル済みのエントリは登録時に遅延回収し、プレイモード開始時の `SubsystemRegistration` でレジストリを初期化する。`MotionProperty` の採番と名前テーブルは Domain Reload Disabled 環境との整合のためリセットしない
