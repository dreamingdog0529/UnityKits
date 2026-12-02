# Input

キーバインド変更の仕組みを担うパッケージ

## 概要

Unity の Input System に対して、キーバインドの変更を持続化する仕組み。保存済みのバインディング上書きを読み込んで InputActionAsset へ適用し、対話的リバインドで次の入力へ付け替え、結果を持ち帰らせる。

このパッケージが持つのは保存の受け口までで、アクションの定義と保存先の実体はホスト側に置く。アクション定義そのものはパッケージに含まれない。

## できること

- 保存済みのバインディング上書きを読み込んで InputActionAsset へ適用する
- 次に入力されたキーやボタンへ付け替える対話的リバインド
- 競合する入力と、コントロールスキームで使えないデバイスの入力は適用せず、結果で知らせる
- バインディング単位と全体の既定リセット
- 設定画面向けの表示文字列の取得と、競合の事前検出

## 入れ方

UPM で入れる。

```json
"com.dreamingdog0529.input": "https://github.com/dreamingdog0529/UnityKits.git?path=/Input/src/Input.Unity/Assets/UnityKits.Input"
```

依存は UniTask と Input System。アセンブリ UnityKits.Input は自動参照が無効なので、使う側の asmdef から参照を足す。ログは必須で、ILogger<InputConfigService> をコンストラクタで渡す。

## 主な型

名前空間は UnityKits.Input。

- IInputBindingStore — 保存の受け口。Load、Save、Clear の3つで、上書きの JSON 文字列を受け渡しする
- IInputConfigService — 読み込み、リバインド、リセット、表示文字列の取得を行うサービスの受け口
- InputConfigService — 唯一の実装。コンストラクタで InputActionAsset と IInputBindingStore と ILogger を受け取る
- RebindResult — リバインドの結果。状態を表す RebindStatus と、新しいパスと競合情報をあわせて持つ
- InputBindingConflict — 競合先のアクションとバインディングとパスを持つ競合情報

RebindStatus の値は、完了を表す Completed、キャンセルの Canceled、競合の Conflict、デバイス不一致の DeviceMismatch の4つ。

## 使い方

### 生成と読み込み

```csharp
using UnityKits.Input;

var config = new InputConfigService(asset, store, NullLogger<InputConfigService>.Instance);
config.Load();
```

Load は保存先から JSON を読み、空でなければアセットへ上書きとして適用する。起動時は入力を有効化する前に Load を呼ぶ。M4U ではルートのエントリポイントがこの順序で呼んでいる。

保存は Save で行い、アセットの上書きを JSON 化して保存先へ渡す。リバインドやリセットは内部で保存まで行う。

### 対話的リバインド

```csharp
var result = await config.RebindAsync(action, bindingIndex, cancellation);
```

リバインド中は対象のアクションを無効化し、次に入力されたコントロールへ付け替える。ポインタの位置や移動量のような、キーやボタンでない入力は対象から外れている。キャンセルキーは Escape 固定で、押すと元のバインディングのままキャンセルになる。

結果の扱いは RebindResult の Status で分ける。

- Completed — 付け替えが適用され、保存された。NewPath に新しいパスが入る
- Canceled — 元のバインディングのまま。何も保存されない
- Conflict — 付け替え先が他のバインディングと競合したため、元のバインディングに戻した。Conflict に競合先が入る
- DeviceMismatch — 対象のコントロールスキームで使えないデバイスの入力だったため、元のバインディングのまま終えた。NewPath に押されたコントロールのパスが入る

同じパスへの付け替えは競合ではなく Completed になる。複合バインディングの見出し位置を指定すると ArgumentException、範囲外の位置では ArgumentOutOfRangeException になる。リバインドの実行中にもう1つ始めると InvalidOperationException になる。

### リセットと表示

```csharp
config.ResetBinding(action, bindingIndex);
config.ResetAll();

var label = config.GetDisplayString(action, bindingIndex);
var conflict = config.FindConflict(action, bindingIndex);
```

ResetBinding は対象の上書きを外して保存し、ResetAll は全ての上書きを外して保存先も消す。FindConflict は、対象の現在のパスが他のバインディングと競合しているかを事前に調べるためのもので、競合が無ければ null が返る。

## 振る舞い

テストで固定している契約。

- 保存データが無い状態で Load しても、既定のバインディングは変わらない
- ResetBinding は上書きを外すだけでなく保存まで行い、新しく作ったサービスが読み込むと既定に戻っている
- DeviceMismatch の判定は、対象バインディングのグループに対応するコントロールスキームから決まる。グループが無いバインディングと、対応するスキームが無いグループでは、どのデバイスの入力でも許可される
- DeviceMismatch は待機中の入力の監視でも判定する。スキーム外のボタン入力が来た時点で、操作はキャンセルではなく DeviceMismatch として終える
- Escape はスキーム外のデバイスのキーでも DeviceMismatch にはならず、常に Canceled になる
- 競合の検出では、複合バインディングの見出しは無視し、部品側は検出する。グループが空のバインディングは全てのグループと重なるものとして扱う

## ホスト側の作業

- アクションの定義を用意する。M4U では InputMaster という生成コードと、その元になる inputactions ファイルをアプリ側に置いている
- IInputBindingStore を実装する。置き場所はホストが決める。M4U の実装は PlayerPrefs に JSON をそのまま保存する形で、クラス全体は次の通り

```csharp
public sealed class PlayerPrefsInputBindingStore : IInputBindingStore
{
    public const string Key = "M4U.Input.BindingOverrides";

    public string? Load() => PlayerPrefs.HasKey(Key) ? PlayerPrefs.GetString(Key) : null;

    public void Save(string json)
    {
        PlayerPrefs.SetString(Key, json);
        PlayerPrefs.Save();
    }

    public void Clear()
    {
        PlayerPrefs.DeleteKey(Key);
        PlayerPrefs.Save();
    }
}
```

- サービスを登録し、起動時に入力の有効化より前に Load を呼ぶ。M4U ではルートの LifetimeScope で保存先とサービスを単一で登録している

```csharp
builder.Register<IInputBindingStore, PlayerPrefsInputBindingStore>(Lifetime.Singleton);
builder.Register<IInputConfigService>(container => new InputConfigService(
    inputService.Asset,
    container.Resolve<IInputBindingStore>(),
    container.Resolve<ILoggerFactory>().CreateLogger<InputConfigService>()), Lifetime.Singleton);
```

- 設定画面の UI から RebindAsync や GetDisplayString やリセットを呼ぶ配線はホストの担当
