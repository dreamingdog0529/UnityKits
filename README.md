# UnityKits

Unity / C# 向けの自作ライブラリをまとめたリポジトリです。
ライブラリごとにフォルダが分かれているので、使いたいものだけを取り込めます。

## Movement（0.4.3）

カプセル型キャラクターの移動パッケージです（接地・坂・段差・動く床・押し）。
走りやジャンプなどの挙動はアビリティとして差し替えられます。

```json
"com.dreamingdog0529.movement": "https://github.com/dreamingdog0529/UnityKits.git?path=/Movement/src/Movement.Unity/Assets/UnityKits.Movement"
```

## SignalRouter（Unity adapter 0.3.0）

UI 操作を構造化コマンドとしてシミュレート・リプレイするライブラリです（Pure C# + Unity）。
操作を記録してそのまま再生できるので、デバッグが再現可能になります。

コアは NuGet の `SignalRouter.Contracts` / `SignalRouter.Kernel` / `SignalRouter.AdapterSdk` などから参照します。Unity adapter は UPM で入れます。

```json
"com.dreamingdog0529.signalrouter.unity": "https://github.com/dreamingdog0529/UnityKits.git?path=/SignalRouter/src/SignalRouter.Unity/Assets/SignalRouter.Adapter.Unity"
```

## PlayerData（0.6.1）

.NET と Unity 向けの、セッション単位で扱うプレイヤーのセーブデータです。
型付きのドキュメントを 1 つのセーブとしてまとめてコミットします。

```bash
dotnet add package PlayerData.Core
```

Unity では NuGetForUnity などで Core を先に入れてから、UPM パッケージを足します。

```json
"com.dreamingdog0529.playerdata": "https://github.com/dreamingdog0529/UnityKits.git?path=/PlayerData/src/PlayerData.Unity/Assets/PlayerData.Unity"
```

## SceneScope（0.9.0）

Unity でシーン遷移を Push / Pop で扱うための、小さなライブラリです。
「前の画面に戻る」「ポーズ画面を上に重ねる」といったことを、VContainer と Addressables の上で扱います。

```json
"com.dreamingdog0529.scenescope": "https://github.com/dreamingdog0529/UnityKits.git?path=/SceneScope/src/SceneScope.Unity/Assets/SceneScope.Unity"
```

```csharp
// 画面を進める
await navigator.PushAsync(new BuiltinSceneReference("Assets/Scenes/Gameplay.unity"));
// 1つ戻る
await navigator.PopAsync();
```

## MasterSheet（0.1.2）

MasterMemory 向けのマスタデータ用ツールです。
スキーマは C# で定義し、値は Google Sheets や CSV で編集します。取り込むときに検証し、型付きのバイナリを作ります。

試すだけなら Google も Unity もいりません。

```bash
dotnet run --project MasterSheet/samples/CsvQuickstart
```

NuGet は `MasterSheet.Core`（必須）と、使うストアに合わせて `MasterSheet.Csv` / `MasterSheet.GoogleSync` など。Unity 連携は UPM で入れます（NuGet の DLL が先、UPM は後）。

```json
"com.dreamingdog0529.mastersheet": "https://github.com/dreamingdog0529/UnityKits.git?path=/MasterSheet/src/MasterSheet.Unity/Assets/MasterSheet.Unity"
```

## DebugContracts（0.2.0）

機能ごとのデバッグ状態、操作できる要素、エンティティを、デバッグ用スナップショットへ同じ形で出すための契約（インターフェースと DTO）です。

```json
"com.dreamingdog0529.debug-contracts": "https://github.com/dreamingdog0529/UnityKits.git?path=/DebugContracts/src/DebugContracts.Unity/Assets/DebugContracts.Unity"
```

System.Text.Json 8.0.5（NuGet）を、プロジェクトを開く前に NuGetForUnity で復元しておく必要があります。

## EaseChain（0.1.0）

値を時間で動かすための、小さなトゥイーンライブラリです。
イージング31種、遅延、ループ、相対トゥイーン、競合の自動キャンセルに対応し、毎フレームの更新では割り当てが発生しません。

.NET では NuGet の `EaseChain.Core`（UniTask で完了を待ちたい場合は `EaseChain.UniTask`、R3 は `EaseChain.R3`）。Unity では NuGetForUnity で Core を入れてから UPM を足します。

```json
"com.dreamingdog0529.easechain": "https://github.com/dreamingdog0529/UnityKits.git?path=/EaseChain/src/EaseChain.Unity/Assets/EaseChain.Unity"
```

```csharp
// 2秒かけて (3, 0, 0) へ
transform.TweenPosition(new Vector3(3f, 0f, 0f), 2f, Ease.OutCubic);
```

## Logging（0.1.0）

ログの実装側パッケージです。ZLogger によるファイル＋コンソール出力、カテゴリ別のレベル切り替え（`LogLevelController`）、直近ログのリングバッファ（`LogBuffer`）と、それを見るための簡易ビューア（別パッケージ `com.dreamingdog0529.logging.ui`）が入っています。

```json
"com.dreamingdog0529.logging": "https://github.com/dreamingdog0529/UnityKits.git?path=/Logging/src/Logging.Unity/Assets/Logging"
```

ファイル出力には NuGet の ZLogger などを使うため、導入先では NuGetForUnity で対象パッケージを入れておく前提です。Unity コンソールへの出力は ZLogger の UPM パッケージがある環境でのみ有効になり、その場合は UnityKitsLoggerFactoryWithUnityDebug を使います。

各ライブラリは Logging に依存せず、Microsoft.Extensions.Logging の `ILogger` / `ILoggerFactory` で直接ログを出します。ホストが `ILoggerFactory` を渡したときだけ出力され、渡さなければ Unity 側も .NET 側も無出力です。Logging は出力側（プロバイダ、レベル切り替え、ビューア）だけを担います。

## Assets（0.1.0）

Addressables の上に、参照カウントつきのリースでアセットを共有するローダを置くパッケージです。同じアドレスは1回だけ読み込んで使い回し、リースが全部手放された時点で解放します。シーン単位のまとまり（ISceneAssetLoader）もあり、シーンを閉じるときにそのシーンの分をまとめて手放せます。読み込みの実体は IAssetBackend の受け口越しで、標準では Addressables 用の実装が付いています。

```json
"com.dreamingdog0529.assets": "https://github.com/dreamingdog0529/UnityKits.git?path=/Assets/src/Assets.Unity/Assets/UnityKits.Assets"
```

## Input（0.1.0）

キーバインド変更を担うパッケージです。InputActionAsset に対してバインディングの上書きを適用し、対話的リバインドと競合・デバイスの判定を行います。保存は IInputBindingStore の受け口越しで、上書き JSON の置き場所はホストが決めます。アクションの定義そのものはホスト側に置きます。

```json
"com.dreamingdog0529.input": "https://github.com/dreamingdog0529/UnityKits.git?path=/Input/src/Input.Unity/Assets/UnityKits.Input"
```

## Audio（0.1.0）

BGM と SE の再生と音量を担うパッケージです。BGM は1つのソースで差し替えながら再生し、SE はプールしたソースで同時再生を捌きます。音量と再生状態は R3 のストリームで流れます。クリップの読み込みは IAudioAssetSource の受け口越しで、読み込み先には依存しません。Assets パッケージがある環境では、付属のアダプタ（UnityKits.Audio.Adapters.Assets）で共有ローダをつなげます。

```json
"com.dreamingdog0529.audio": "https://github.com/dreamingdog0529/UnityKits.git?path=/Audio/src/Audio.Unity/Assets/UnityKits.Audio"
```

## Foundation（0.1.0）

共通部品をまとめたパッケージです。.NET 側はコンポーネントごとに NuGet が分かれていて、全パッケージが依存してよい土台の Foundation.Base、進捗の合成を担う Foundation.Progress、階層つきステートマシンの Foundation.StateMachines、CancellationTokenSource の使い回しを担う Foundation.Threading、オブジェクトプールの Foundation.Pooling、アセットパスと Addressables 識別子の値オブジェクトを担う Foundation.Assets があります。

```bash
dotnet add package Foundation.Base
```

Unity 側は UPM で入れます。時間の流れをチャンネルごとに調整する Time と、グラフィック設定の保持と適用をする Graphics が、それぞれ Foundation.Time / Foundation.Graphics アセンブリで入っています。UI コントロールを自前実装する RefinedUGUI も Foundation の UI として入っていて、アセンブリは Foundation.RefinedUGUI です。今はボタンだけで、操作可否の状態管理とポインタイベントの土台は他のコントロールにも使える形にしてあります。R3 / UniTask への連携は、任意アセンブリ Foundation.RefinedUGUI.R3 / Foundation.RefinedUGUI.UniTask が担います（本体はどちらにも依存しません）。

```json
"com.dreamingdog0529.foundation": "https://github.com/dreamingdog0529/UnityKits.git?path=/Foundation/src/Foundation.Unity/Assets/Foundation"
```

```csharp
using RefinedUGUI;

[SerializeField]
private RefinedButton _button;

private void Start()
{
    _button.Clicked += _ => Debug.Log("clicked");
}
```

旧パッケージ `com.dreamingdog0529.refinedugui` を使っていた場合は、先にそちらを外してから Foundation を入れてください（両方を同時に入れると型と GUID が重複します）。アセンブリ参照の名前は `Foundation.RefinedUGUI` / `Foundation.RefinedUGUI.R3` / `Foundation.RefinedUGUI.UniTask` に読み替えてください。名前空間と公開 API、スクリプトと asmdef の GUID は従来通りなので、コードの書き換えとシリアライズ済みコンポーネントの付け替えは要りません。

部品をここに入れるかの基準は、(1) 特定のドメインに属さない汎用の仕組みか、ドメインの基本型（値オブジェクト）までで、ドメインの振る舞い自体は入れない、(2) 実装とアダプタと運用面を持つサブシステムではなく、小さく自己完結した部品である、(3) 一番下の層で、自分の他のパッケージに依存しない（Unity と標準スタック（R3 / UniTask / VContainer）への依存は可）、の3つをすべて満たすことです。Foundation の中でも、アセンブリはコンポーネントごとに分けています。

## 開発者向け

clone したら一度だけ、コミット時チェック（フォーマット検査と影響する .NET ソリューションのビルド）を有効化してください。

- Linux / macOS: `sh tools/setup-hooks.sh`
- Windows: `powershell -File tools/setup-hooks.ps1`

チェック内容は `tools/lint.sh` を参照。テストはコミット時には実行しません。

### Unity 側のテストとサンドボックス

Unity 側のテストと動作確認は、リポジトリ直下の `UnityKits.Unity` プロジェクトに集約しています。各ライブラリの UPM パッケージ（場所は従来どおり各ライブラリの `src/` 以下）をまとめて参照するプロジェクトで、開けば全ライブラリを同時に試せます。NuGet の DLL は、プロジェクトを開く前に NuGetForUnity で復元しておいてください。

ライブラリを1つだけテストしたいときは、Test Runner でそのライブラリのテストアセンブリを選ぶか、コマンドラインで名前を指定します。

```bash
Unity -batchmode -nographics -projectPath UnityKits.Unity -runTests -testPlatform EditMode -testFilter "SceneScope" -testResults test-results.xml
```

MasterSheet の Unity 連携だけはこのプロジェクトに入れていません（単体では警告なしにコンパイルできない既存の事情があるためで、利用側プロジェクトでの確認に委ねています）。
