# Input

キーバインド変更を担う、Unity 向けの小さなパッケージです。

## できること

- 保存済みのバインディング上書きを読み込んで InputActionAsset へ適用する
- 次に入力されたキーやボタンへ付け替える対話的リバインド
- 競合する入力と、コントロールスキームで使えないデバイスの入力は適用せず、結果で知らせる
- バインディング単位と全体の既定リセット、設定画面向けの表示文字列の取得

## 使い方

```csharp
using UnityKits.Input;

var config = new InputConfigService(asset, store);
config.Load();

var result = await config.RebindAsync(action, bindingIndex, cancellation);
```

保存先は `IInputBindingStore` の実装をホストが渡します。上書きは JSON 文字列で受け渡しされ、置き場所はホストが決めます。アクションの定義そのものはホスト側に置きます。

ログは任意で、`ILogger<InputConfigService>` を渡したときだけ出力されます。
