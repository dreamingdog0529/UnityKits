# UnityKits

Unity / C# 向けの自作ライブラリをまとめたモノレポ。
自分一人で使う想定のものなので、管理は割と雑です。

## パッケージ一覧

全 20 キット（21 UPM パッケージ）。`UnityKits.SaveData` はランタイム（`packages/SaveData/Unity`）に加えてエディタ拡張（`packages/SaveData/Unity.Editor`）を同梱しています。

UPM の Git URL は `https://github.com/dreamingdog0529/UnityKits.git?path=/packages/<Kit>/Unity` の形式で導入できます（詳細は各パッケージの README を参照）。

| パッケージ | 説明 | README |
| --- | --- | --- |
| UnityKits.AssetLoading | アセット読み込みの基盤を担うパッケージ | [README](packages/AssetLoading/README.md) |
| UnityKits.Audio | 音源定義による再生とチャンネルの音量を担うパッケージ | [README](packages/Audio/README.md) |
| UnityKits.Core | 汎用プリミティブ・ライフサイクル・階層時間管理・構造化ログ・オブジェクトプールを提供する共通基盤パッケージ | [README](packages/Core/README.md) |
| UnityKits.Debug | SignalHost ベースの観測・シグナル操作と録画リプレイ・統合 HTTP/CLI 遠隔制御・各パッケージ標準アダプタによるデバッグ基盤 | [README](packages/Debug/README.md) |
| UnityKits.Destruction | DOTS ベースの事前破砕・クラスタ分離型メッシュ破壊パッケージ | [README](packages/Destruction/README.md) |
| UnityKits.Firebase.Core | Firebase の初期化を担う共通基盤パッケージ | [README](packages/Firebase.Core/README.md) |
| UnityKits.Firebase.Crashlytics | Firebase Crashlytics の取り扱いを担うパッケージ | [README](packages/Firebase.Crashlytics/README.md) |
| UnityKits.Graphics | 解像度・フルスクリーン・画質・VSync・フレームレートを管理するパッケージ | [README](packages/Graphics/README.md) |
| UnityKits.Health | DOTS ベースの体力・ダメージ・回復・シールド・無敵・死亡および蘇生ライフサイクル基盤パッケージ | [README](packages/Health/README.md) |
| UnityKits.Input | Unity Input System のアセット管理、マップ切替、ポーリング読み取り、イベント購読、リバインド、オンスクリーン操作を統合するパッケージ | [README](packages/Input/README.md) |
| UnityKits.Inspector | UI Toolkit ベースの Inspector 拡張属性・SerializeReference 型セレクタ・カスタムエディタ補助を担うパッケージ | [README](packages/Inspector/README.md) |
| UnityKits.Localization | ICU MessageFormat・テーブル分割ロード・キー定数自動生成・言語別フォント選択を担う汎用ローカライズ基盤パッケージ | [README](packages/Localization/README.md) |
| UnityKits.MasterSerializer | マスタデータの管理を担うパッケージ | [README](packages/MasterSerializer/README.md) |
| UnityKits.Movement | キネマティック・キャラクターモーターを担うパッケージ | [README](packages/Movement/README.md) |
| UnityKits.Navigation | シーン遷移とシーン内の画面遷移をスタックで扱うパッケージ | [README](packages/Navigation/README.md) |
| UnityKits.Pathfinding | 地面・壁面・空中を共通ボリュームで探索する 3D 経路探索パッケージ | [README](packages/Pathfinding/README.md) |
| UnityKits.Projectiles | DOTS ベースの発射物（直進・放物線・追尾・即着レーザー・反射・貫通・起爆）管理パッケージ | [README](packages/Projectiles/README.md) |
| UnityKits.SaveData | プレイヤーのセーブデータを担うパッケージ（エディタ拡張 `packages/SaveData/Unity.Editor` を同梱） | [README](packages/SaveData/README.md) |
| UnityKits.Tween | Transform・UI Toolkit・マテリアル・任意プロパティの補間アニメーションを担うパッケージ | [README](packages/Tween/README.md) |
| UnityKits.UI | UI Toolkit 向けリアクティブ拡張・入力遮断・フォーカス境界・画面 DI スコープを担うパッケージ | [README](packages/UI/README.md) |

## リポジトリ構成

```text
UnityKits/
├── packages/        # 各キットの本体・テスト・UPM パッケージ（packages/<Kit>/Unity 等）
├── sandbox/         # 全 UPM パッケージをローカル参照する動作確認・Unity テスト用プロジェクト
├── eng/             # 共通ビルド設定・Roslyn アナライザ配置
├── tools/           # Git フック設定、リント・整合性検査、アナライザ同期、Unity テスト・ビルド・UI キャプチャスクリプト
└── UnityKits.slnx   # 全 .NET プロジェクトを束ねるルート統合ソリューション
```

## 開発者向け

### Git フックの有効化

clone したら一度だけ、コミット時フックを有効化する。

- Linux / macOS: `sh tools/setup-hooks.sh`
- Windows: `powershell -File tools/setup-hooks.ps1`

有効化されるフックは次の 2 つ（テストはコミット時には実行しない）。

- `pre-commit`（`tools/lint.sh`）: CSharpier フォーマット検査、USS 検査（`tools/check-uss.py`）、`.slnx` 収録検査、リポジトリ整合性検査（`tools/check-repo-consistency.py`）、影響する `.slnx` / `.csproj` のビルド
- `commit-msg`: 日本語件名検証（`<prefix>: <日本語の要約>` 形式）

### `tools/` スクリプト一覧

| スクリプト | 役割と主な使い方 |
| --- | --- |
| `tools/setup-hooks.sh` / `tools/setup-hooks.ps1` | Git フック（`pre-commit`・`commit-msg`）を有効化する（clone 後に 1 回実行） |
| `tools/lint.sh` | ステージ済み変更に対する CSharpier 検査、`tools/check-uss.py`、`.slnx` カバレッジ検査、`tools/check-repo-consistency.py`、影響範囲の `dotnet build` を実行する（`bash tools/lint.sh`） |
| `tools/check-uss.py` | `.uss` ファイルの静的ルール（タイプセレクタ禁止・色/文字サイズの CSS 変数使用）を検査する（`python3 tools/check-uss.py <file.uss>...`） |
| `tools/check-repo-consistency.py` | `UnityKits.slnx` 網羅性・`Directory.Build.props` と `package.json` の版数一致・非 SourceGenerator の TFM・CPM 構成・3 層依存境界（Layer 1 独立性・Layer 2 の Debug 任意参照ガード・廃止パッケージ不在）を検査する（`python3 tools/check-repo-consistency.py`） |
| `tools/sync-analyzers.sh` | 4 つの Roslyn SourceGenerator を Release ビルドし、各キットの `Unity/Analyzers/*.dll` へ同期する（`--check` で差分検査のみ） |
| `tools/install-unity-analyzers.sh` | `eng/analyzers/Microsoft.Unity.Analyzers.dll` を `sandbox/Assets/RoslynAnalyzers/` へ配置する（`sh tools/install-unity-analyzers.sh`） |
| `tools/restore-unity-packages.sh` | `NuGetForUnity.Cli` で `sandbox` の NuGet パッケージを `Assets/Packages/` へ復元する（`sh tools/restore-unity-packages.sh`） |
| `tools/check-unity-tests.sh` | `sandbox` で Unity EditMode テストを実行し、コンパイルエラー・終了コード・NUnit XML の失敗件数を検証する（`tools/check-unity-tests.sh [--assembly <name>] [--filter <expr>]`） |
| `tools/check-player-build.sh` | `sandbox` でプレイヤービルドを実行し、実行時・エディタ向けアセンブリのコンパイルを通しで確認する（`bash tools/check-player-build.sh`） |
| `tools/run-ui-captures.sh` | `Core` の `LogViewer`、`Debug.UI` の `DebugPanel`、`UnityKits.UI` の `UiShowcase` を指定解像度で撮影・検証する（`tools/run-ui-captures.sh [-t <target>] [-r <WxH>] [-o <dir>] [--verify]`） |
| `tools/check-ui-captures.py` | UI キャプチャ画像の第 1 段（決定論的）検査（破損・解像度不一致・完全透明・単色・基準画像差分率）を実行し、後段 VLM 検査向けの JSON 境界を出力する（Python 3 + Pillow、`python3 tools/check-ui-captures.py --capture-dir <dir>`） |

### Unity 側のテストとサンドボックス

Unity 側のテストと動作確認は、リポジトリ直下の `sandbox` プロジェクトに集約している。各ライブラリの UPM パッケージをまとめてローカル参照しており、開けば全ライブラリを同時に試せる。初回セットアップ時はプロジェクトを開く前に次のスクリプトで NuGet DLL とアナライザを準備し、Unity エディタでインポートして `.meta` を確定させる。

```bash
sh tools/restore-unity-packages.sh
sh tools/install-unity-analyzers.sh
```

`git worktree` で作業用ワークツリーを作成する場合は、`nugetforunity` CLI 単体復元では Roslyn アナライザ DLL の Editor 無効化 `.meta` が欠落し Editor アセンブリ全体がロード失敗するため、`tools/restore-unity-packages.sh` 単体復元を代替にせず、メインリポジトリ側の正常インポート済み `sandbox/Assets/Packages` を `.meta` ごと補完コピーする（正本 `/home/user/work/_shared/scripts/init-worktree.sh` は既定で元リポジトリから自動同期する）。

EditMode テストは標準ゲートスクリプト `tools/check-unity-tests.sh` で実行・結果検証できる。特定のテストアセンブリや名前空間・テスト名だけを実行したい場合は `--assembly` / `--filter`（または Unity の `-assemblyNames` / `-testFilter`）を指定する。

```bash
# 全 EditMode テストを実行する場合
tools/check-unity-tests.sh

# 名前空間・テスト名で絞り込む場合
tools/check-unity-tests.sh --filter "UnityKits.Navigation"

# テストアセンブリ名で絞り込む場合
tools/check-unity-tests.sh --assembly "UnityKits.Navigation.Tests.EditMode"
```

### プレイヤービルドの確認

エディタ内テストではプレイヤー向けのコンパイルを確認できない。全パッケージがプレイヤービルドで通ることは、次のスクリプトで確認する。プロジェクトを開く段階でエディタ向けアセンブリのコンパイルも同時に確認される。

```bash
bash tools/check-player-build.sh
```

### SourceGenerator 同期と UI キャプチャ

Roslyn SourceGenerator を変更した場合は、UPM パッケージ内の DLL を再ビルド・同期する（CI 等での差分確認には `--check` を使う）。

```bash
bash tools/sync-analyzers.sh
bash tools/sync-analyzers.sh --check
```

UI 画面（`LogViewer`・`DebugPanel`・`UiShowcase`）のレイアウト・描画確認は `tools/run-ui-captures.sh` で実行できる（X ディスプレイが必要）。

```bash
tools/run-ui-captures.sh
tools/run-ui-captures.sh -t LogViewer -r 1920x1080
```

## ライセンス

[LICENSE](LICENSE) を参照。
