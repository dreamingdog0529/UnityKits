# UnityKits.RefinedUGUI

UIコンポーネントと画面のスコープを担うパッケージ

## 概要

uGUI の上に置く UI コンポーネント群と、画面単位の DI スコープ。名前空間は UnityKits.RefinedUGUI。状態と通知は R3 を前提にし、イベントは Observable、状態は ReadOnlyReactiveProperty で出す。前提は標準スタックで、R3、UniTask、VContainer を使う。

## 入れ方

Unity 側は UPM で入れる。

```json
"com.dreamingdog0529.refinedugui": "https://github.com/dreamingdog0529/UnityKits.git?path=/Packages/UnityKits.RefinedUGUI"
```

## コンポーネント

- Interactable — 操作可否の土台。階層で合成した操作可否を IsInteractableInHierarchy、入力遮断を IsInputBlockedInHierarchy で出す
- Pressable — 押下の土台。Pressed、Released、Clicked、Entered、Exited、FocusChanged、Cancelled を持ち、PerformClick でプログラムからクリックできる。フォーカスの移動は FocusNavigation で指定する
- RefinedButton — ボタン
- RefinedToggle / RefinedToggleGroup — トグルと、その排他グループ。選択は SelectedToggle で出し、AllowEmptySelection が空の選択を許すかを決める
- RefinedSlider / RefinedScrollbar — スライダーとスクロールバー。値は Value で出す
- RefinedScrollView — スクロールビュー。正規化位置は NormalizedPosition で出し、動き方は ScrollMovementType で選ぶ
- RefinedGroup — 階層の状態合成。不透明度と操作可否とレイキャスト可否を子へ効かせる
- PressableAnimatorDriver — Pressable の状態を Animator へ渡す
- PressableUniTaskExtensions — 押下やクリックやフォーカス変化を UniTask で待つ拡張

状態の公開は読み取り専用の ReactiveProperty 1系統だけで、現在の値は CurrentValue で読み、変更は購読で受け取る。値の書き込みは SetValue や SetIsOn や SetNormalizedPosition で行う。

購読は通常の R3 の形で行う。

```csharp
button.Clicked.Subscribe(_ => OnClicked());
toggle.IsOn.Subscribe(isOn => Apply(isOn));
```

待つ形では UniTask の拡張を使う。

```csharp
await button.WaitUntilClickAsync(cancellationToken);
```

RefinedGroup の合成規則は、不透明度は乗算、操作可否とレイキャスト可否は論理積で効く。IgnoreParentGroups が有効なグループで上への遡りが止まる。無効なグループは合成に影響しない。

UnityKits.SignalRouter 連携は任意のアダプタで、UnityKits.SignalRouter の UPM パッケージがある環境でのみアセンブリが有効になる。連携は SignalRouterBinder が担い、Bind したコントロールをノードとしてカーネルへ動的に登録し、操作の実行と状態の公開を引き受ける。コントロールの値と操作可否は状態ドキュメント ui で観測でき、操作できないコントロールへの実行は Refused で返る。バインダが担当しないノードには NotCovered を返すため、ゲーム側の Executor と合成して使える。トグルグループの選択肢は、そのグループに属するトグルのうち Bind 済みのものになる。

```csharp
var binder = new SignalRouterBinder();
var kernel = new SignalKernelBuilder()
    .AddRefinedUguiState()
    .Build();
kernel.Start(binder);
binder.Attach(kernel);
using var binding = binder.BindButton("ok-button", button);
```

## スコープと構造

画面の単位は2つの部品で表す。

- RefinedScope — UI の DI スコープ。VContainer の LifetimeScope を継承し、配下の MonoBehaviour への注入と、親スコープへの接続を担う
- RefinedStructure — 画面の構造。配下の Interactable、RefinedGroup、RefinedToggleGroup をメンバーとして集め、グループの所属更新と Pressable のフォーカス移動候補を担う通常のコンポーネント

ホストは RefinedScope を継承し、ConfigureScope で自スコープの登録を書く。スコープは自身を RefinedScope として自コンテナへ登録する。

```csharp
private sealed class ScreenScope : RefinedScope
{
    protected override void ConfigureScope(IContainerBuilder builder)
    {
        builder.Register<ScreenService>(Lifetime.Singleton);
    }
}
```

構造が要る画面では、スコープと同じ GameObject に RefinedStructure を付ける。Members でメンバーを読み、StructureChanged はメンバーの集合が実際に変わったときだけ流れる。構造の再構築では、まだ注入されていない配下の MonoBehaviour へ注入してからメンバーを取り直す。実行時に足した UI は、所属するコンポーネントの有効化で自動的に取り込まれる。

親スコープは、階層で最も近い祖先の LifetimeScope になる。祖先に無い場合はシーンルートにある RefinedScope でない LifetimeScope を取る。兄弟の RefinedScope 同士が親子になることはない。構造に属する Pressable のフォーカス移動候補は、その構造のメンバーから選ばれる。

## UnityKits.Foundation からの移行

以前は UnityKits.Foundation パッケージに含まれていた。UnityKits.Foundation から使う場合は、先に UnityKits.Foundation 側を外してからこのパッケージを入れる。両方を同時に入れると型と GUID が重複する。名前空間と公開 API、スクリプトと asmdef の GUID は従来通りなので、コードの書き換えとシリアライズ済みコンポーネントの付け替えは要らない。変わるのはアセンブリ参照の名前だけで、参照側の asmdef は UnityKits.Foundation.RefinedUGUI から UnityKits.RefinedUGUI へ読み替える。
