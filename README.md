# UnityKits

Unity / C# 向けの自作ライブラリをまとめたリポジトリ。
自分一人で使う想定のものなので、管理は割と雑です。

## パッケージ

| パッケージ | 説明 | README |
| --- | --- | --- |
| UnityKits.Movement | キネマティック・キャラクターモーターを担うパッケージ | [README](Movement/README.md) |
| UnityKits.Inspector | UI Toolkit ベースの Inspector 拡張属性・SerializeReference 型セレクタ・カスタムエディタ補助を担うパッケージ | [README](Inspector/README.md) |
| UnityKits.Pathfinding | 地面・壁面・空中を共通ボリュームで探索する 3D 経路探索パッケージ | [README](Pathfinding/README.md) |
| UnityKits.Projectiles | DOTS ベースの発射物（直進・放物線・追尾・即着レーザー・反射・貫通・起爆）管理パッケージ | [README](Projectiles/README.md) |
| UnityKits.SignalRouter | UI操作のシミュレーションとリプレイを担うパッケージ | [README](SignalRouter/README.md) |
| UnityKits.SaveData | プレイヤーのセーブデータを担うパッケージ | [README](SaveData/README.md) |
| UnityKits.Navigation | シーン遷移とシーン内の画面遷移をスタックで扱うパッケージ | [README](Navigation/README.md) |
| UnityKits.MasterSerializer | マスタデータの管理を担うパッケージ | [README](MasterSerializer/README.md) |
| UnityKits.Debug | 動的ハブ・リモート HTTP 制御・各パッケージ標準アダプタによるライブ観測基盤 | [README](Debug/README.md) |
| UnityKits.Firebase.Crashlytics | Firebase Crashlytics の取り扱いを担うパッケージ | [README](Firebase.Crashlytics/README.md) |
| UnityKits.Firebase.Core | Firebase の初期化を担う共通基盤パッケージ | [README](Firebase.Core/README.md) |
| UnityKits.Tween | Transform・UI Toolkit・マテリアル・任意プロパティの補間アニメーションを担うパッケージ | [README](Tween/README.md) |
| UnityKits.Logging | ログの出力側を担うパッケージ | [README](Logging/README.md) |
| UnityKits.AssetLoading | アセット読み込みの基盤を担うパッケージ | [README](AssetLoading/README.md) |
| UnityKits.Input | Unity Input System のアセット管理、マップ切替、ポーリング読み取り、イベント購読、リバインド、オンスクリーン操作を統合するパッケージ | [README](Input/README.md) |
| UnityKits.Audio | 音源定義による再生とチャンネルの音量を担うパッケージ | [README](Audio/README.md) |
| UnityKits.UI | UI Toolkit 向けリアクティブ拡張・入力遮断・フォーカス境界・画面 DI スコープを担うパッケージ | [README](UI/README.md) |
| UnityKits.Foundation | 汎用プリミティブを提供する最下層パッケージ | [README](Foundation/README.md) |
| UnityKits.Time | 階層チャネルによる倍率・停止状態の伝播と時間進行を担うパッケージ | [README](Time/README.md) |
| UnityKits.Graphics | 解像度・フルスクリーン・画質・VSync・フレームレートを管理するパッケージ | [README](Graphics/README.md) |
| UnityKits.Pooling | 世代番号付きハンドルで二重返却を防ぐオブジェクトプールを担うパッケージ | [README](Pooling/README.md) |
| UnityKits.Lifecycle | アプリのポーズ・フォーカス・終了状態を扱うパッケージ | [README](Lifecycle/README.md) |

## 開発者向け

clone したら一度だけ、コミット時チェック（フォーマット検査と影響する .NET ソリューションのビルド）を有効化する。

- Linux / macOS: `sh tools/setup-hooks.sh`
- Windows: `powershell -File tools/setup-hooks.ps1`

チェック内容は `tools/lint.sh` を参照。テストはコミット時には実行しない。

### Unity 側のテストとサンドボックス

Unity 側のテストと動作確認は、リポジトリ直下の `UnityKits.Unity` プロジェクトに集約している。各ライブラリの UPM パッケージをまとめて参照するプロジェクトで、開けば全ライブラリを同時に試せる。NuGet の DLL は、プロジェクトを開く前に次のスクリプトで復元しておく（`NuGetForUnity.Cli` を使用）。

```bash
sh tools/restore-unity-packages.sh
```

ライブラリを1つだけテストしたいときは、Test Runner でそのライブラリのテストアセンブリを選ぶか、コマンドラインで名前を指定する。

```bash
Unity -batchmode -nographics -projectPath UnityKits.Unity -runTests -testPlatform EditMode -testFilter "UnityKits.Navigation" -testResults test-results.xml
```

### プレイヤービルドの確認

エディタ内テストではプレイヤー向けのコンパイルを確認できない。全パッケージがプレイヤービルドで通ることは、次のスクリプトで確認する。プロジェクトを開く段階でエディタ向けアセンブリのコンパイルも同時に確認される。

```bash
sh tools/check-player-build.sh
```
