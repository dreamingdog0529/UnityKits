# Input

キーバインド変更の仕組みを担うパッケージ

## 概要

Unity の Input System に対して、キーバインドの変更を持続化する仕組み。保存済みのバインディング上書きを読み込んで `InputActionAsset` へ適用し、対話的リバインドで次の入力へ付け替え、結果を判別可能なレコード型で返す。

保存先は `PlayerPrefs` への標準実装を同梱する。アクションの定義はホスト側に置き、アクション定義そのものはパッケージに含まれない。

## できること

- 保存済みのバインディング上書きを読み込んで `InputActionAsset` へ適用する
- 次に入力されたキーやボタンへ付け替える対話的リバインド
- キャンセル入力、除外コントロール、操作構成フックによるリバインド挙動の調整
- 競合する入力と、コントロールスキームで使えないデバイスの入力を拒否し、元のバインディングを保つ
- バインディング単位と全体の既定リセット、および競合の事前検出

## 入れ方

UPM で入れる。

```json
"com.dreamingdog0529.input": "https://github.com/dreamingdog0529/UnityKits.git?path=/Packages/UnityKits.Input"
```

依存は UniTask と Input System と `Microsoft.Extensions.Logging.Abstractions`。アセンブリ `UnityKits.Input` は自動参照が無効なので、使う側の asmdef から参照を足す。ロガーはコンストラクタで任意に注入でき、省略または `null` を渡した場合は無出力になる。

## 主な型

名前空間は `UnityKits.Input`。

- `InputBindingService` — 読み込み、保存、対話的リバインド、競合検出、リセットを担う具象サービス。`IDisposable` を実装し、破棄時に待機中のリバインド操作と入力監視の購読を解放する
- `IInputBindingStore` — 上書き JSON 文字列の永続化境界。`LoadOverridesJson`、`SaveOverridesJson`、`Clear` を定義する
- `PlayerPrefsInputBindingStore` — `IInputBindingStore` の標準実装。`PlayerPrefs` へ保存し、書き込みと消去のたびに即座に `PlayerPrefs.Save` を呼ぶ。キーの既定は `DefaultKey` で、コンストラクタから任意のキーへ変更できる
- `RebindOptions` — リバインド時の挙動を定めるレコード。キャンセル入力パス `CancelControlPath`、除外コントロール一覧 `ExcludedControls`、操作構成デリゲート `ConfigureOperation` を持ち、既定値として `Default` と `DefaultExcludedControls` を提供する
- `RebindResult` — リバインド結果を表す閉じた抽象レコード階層。派生レコードとして `Completed`、`Canceled`、`Conflicted`、`DeviceMismatch` を持つ
- `InputBindingConflict` — 競合先のアクション `Action`、位置 `BindingIndex`、パス `Path` を保持する読み取り専用レコード構造体

## 使い方

### 生成と読み込み

```csharp
using UnityKits.Input;

using var bindings = new InputBindingService(asset, new PlayerPrefsInputBindingStore(), logger);
bindings.Load();
```

`Load` は保存先から上書き JSON を読み、空でなければアセットへ適用する。起動時は入力を有効化する前に `Load` を呼ぶ。`Save` はアセットの上書きを JSON 化して保存先へ渡す。リバインド完了時と `Reset` 時は自動で保存し、`ResetAll` 時は全ての上書きを外して保存先を消去する。

### 対話的リバインド

```csharp
try
{
    var result = await bindings.RebindAsync(action, bindingIndex, destroyCancellationToken);
    switch (result)
    {
        case RebindResult.Completed(var path):
            break;
        case RebindResult.Canceled:
            break;
        case RebindResult.Conflicted(var conflict):
            break;
        case RebindResult.DeviceMismatch(var controlPath):
            break;
    }
}
catch (OperationCanceledException)
{
    // 画面破棄など呼び出し側のキャンセル時は UI を触らず終える
}
```

リバインド中は対象アクションを一時無効化し、終了時に開始前の有効状態へ戻す。既定の `RebindOptions.Default` ではポインタ位置・移動量・マウスホイールを除外し、キャンセルキーへ `<Keyboard>/escape` を割り当てている。挙動を変える場合は `RebindOptions` を渡すオーバーロードを使う。

```csharp
var options = new RebindOptions
{
    CancelControlPath = "<Gamepad>/start",
    ExcludedControls = Array.Empty<string>(),
    ConfigureOperation = op => op.WithMagnitudeHavingToBeGreaterThan(0.5f),
};

var result = await bindings.RebindAsync(action, bindingIndex, options, destroyCancellationToken);
```

`CancelControlPath` に `null` を指定すると、入力によるキャンセルを無効化できる。`ConfigureOperation` は除外コントロールとキャンセル入力の適用後、完了・キャンセルコールバックの配線前に呼ばれる。

結果の分岐は次の 4 種類になる。

- `RebindResult.Completed` — 付け替えが適用され保存された。`Path` に新しいパスが入る
- `RebindResult.Canceled` — プレイヤーがキャンセル入力を押して中断した。元のバインディングのままで保存されない
- `RebindResult.Conflicted` — 他のバインディングと競合したため元のバインディングへ戻した。`Conflict` に競合先が入る
- `RebindResult.DeviceMismatch` — 対象のコントロールスキームで使えないデバイスの入力だったため元のバインディングへ戻した。`ControlPath` に押されたコントロールのパスが入る

呼び出し側が渡した `CancellationToken` がキャンセルされた場合、または待機中にサービスが `Dispose` された場合は `RebindResult.Canceled` を返さず、`OperationCanceledException` を送出しつつ操作と購読を解放する。

同じパスへの付け替えは競合ではなく `Completed` になる。サービスのアセットに属さないアクションや複合バインディングの見出しを指定すると `ArgumentException`、範囲外の位置では `ArgumentOutOfRangeException`、リバインドの多重実行では `InvalidOperationException` を送出する。

### リセット・競合確認・表示文字列

```csharp
bindings.Reset(action, bindingIndex);
bindings.ResetAll();

var conflict = bindings.FindConflict(action, bindingIndex);
var label = action.GetBindingDisplayString(bindingIndex, InputBinding.DisplayStringOptions.DontUseShortDisplayNames);
```

表示文字列の生成は Unity Input System 標準の `GetBindingDisplayString` を直接呼び出す。`FindConflict` は対象の現在のパスが他のバインディングと競合しているかを事前に調べ、競合が無ければ `null` を返す。

## 振る舞い

テストで固定している契約。

- 保存データが無い状態で `Load` しても、既定のバインディングは変わらない
- `Reset` は上書きを外して保存まで行い、新しく作ったサービスが読み込むと既定に戻っている
- `ResetAll` は全バインディングの上書きを外し、ストアの保存データも消去する
- `DeviceMismatch` の判定は対象バインディングのグループに対応するコントロールスキームから決まる。グループが無いバインディングと、対応するスキームが無いグループではどのデバイス入力も許可される
- 待機中のボタン入力監視でも `DeviceMismatch` を判定し、スキーム外のボタン入力が来た時点で `DeviceMismatch` として終える。`RebindOptions.CancelControlPath` に一致する入力だけはスキーム外であってもキャンセルとして扱い、`null` のときは除外しない
- 競合の検出では複合バインディングの見出しを無視し、構成要素を検出する。グループが空のバインディングは全てのグループと重なるものとして扱う
- リバインド終了後、対象アクションの有効状態は開始前の状態へ復元される
- `CancellationToken` によるキャンセルと `Dispose` は `OperationCanceledException` を送出し、待機中の操作と入力監視を解放して次のリバインドを受け付けられる状態へ戻す

## ホスト側の作業

- アクション定義をアプリ側に用意する
- 保存先は標準実装の `PlayerPrefsInputBindingStore` を使う。独自セーブデータへ統合する場合だけ `IInputBindingStore` を実装する
- サービスを DI コンテナへ登録し、起動時に入力の有効化より前に `Load` を呼ぶ。コンテナ破棄時に `Dispose` されるようライフタイムを管理する

```csharp
builder.Register<IInputBindingStore, PlayerPrefsInputBindingStore>(Lifetime.Singleton);
builder.Register(container => new InputBindingService(
    asset,
    container.Resolve<IInputBindingStore>(),
    container.Resolve<ILoggerFactory>().CreateLogger<InputBindingService>()), Lifetime.Singleton);
```

- 設定画面の UI から `RebindAsync`、`FindConflict`、`Reset`、`ResetAll`、および Unity 標準の `GetBindingDisplayString` を呼ぶ配線はホストが担う
