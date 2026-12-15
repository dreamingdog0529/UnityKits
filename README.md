# UnityKits

Unity・Godot・Pure C# 向けの自作ライブラリ群をまとめたモノレポ。個人開発用途の軽量な運用構成を取る。

## パッケージ一覧

全 20 キット・21 UPM パッケージを収録する。`UnityKits.SaveData` はランタイムの `packages/SaveData/Unity` に加えてエディタ拡張の `packages/SaveData/Unity.Editor` を同梱する。

Unity 向け UPM の Git URL は `https://github.com/dreamingdog0529/UnityKits.git?path=/packages/<Kit>/Unity` の形式で導入する。Godot 向けアダプタの参照方法や詳細な導入手順は各パッケージの README を参照する。

| パッケージ | Godot アダプタ | 説明 | README |
| --- | --- | --- | --- |
| UnityKits.AssetLoading | - | アセット読み込み基盤パッケージ | [README](packages/AssetLoading/README.md) |
| UnityKits.Audio | 対応 | 音源定義による再生とチャンネル音量管理パッケージ | [README](packages/Audio/README.md) |
| UnityKits.Core | 対応 | 汎用プリミティブ・ライフサイクル・時間管理・ログ・プール統合の共通基盤パッケージ | [README](packages/Core/README.md) |
| UnityKits.Debug | - | SignalHost ベースの観測と遠隔制御を担うデバッグ基盤パッケージ | [README](packages/Debug/README.md) |
| UnityKits.Destruction | - | DOTS ベースの事前破砕・クラスタ分離型メッシュ破壊パッケージ | [README](packages/Destruction/README.md) |
| UnityKits.Firebase.Core | - | Firebase 初期化を担う共通基盤パッケージ | [README](packages/Firebase.Core/README.md) |
| UnityKits.Firebase.Crashlytics | - | Firebase Crashlytics 連携パッケージ | [README](packages/Firebase.Crashlytics/README.md) |
| UnityKits.Graphics | - | 解像度・画面モード・品質設定の管理パッケージ | [README](packages/Graphics/README.md) |
| UnityKits.Health | - | DOTS ベースの体力と生存ライフサイクル基盤パッケージ | [README](packages/Health/README.md) |
| UnityKits.Input | - | Unity Input System の操作統合パッケージ | [README](packages/Input/README.md) |
| UnityKits.Inspector | - | UI Toolkit ベースの Inspector 拡張パッケージ | [README](packages/Inspector/README.md) |
| UnityKits.Localization | 対応 | ICU MessageFormat 対応の汎用ローカライズ基盤パッケージ | [README](packages/Localization/README.md) |
| UnityKits.MasterSerializer | - | マスタデータのスキーマ管理・バイナリ構築・ランタイム提供パッケージ | [README](packages/MasterSerializer/README.md) |
| UnityKits.Movement | - | キネマティック・キャラクターモーターパッケージ | [README](packages/Movement/README.md) |
| UnityKits.Navigation | 対応 | シーン遷移と画面遷移のスタック管理パッケージ | [README](packages/Navigation/README.md) |
| UnityKits.Pathfinding | 対応 | 疎ボクセルボリュームと Godot 連携に対応する 3D 経路探索パッケージ | [README](packages/Pathfinding/README.md) |
| UnityKits.Projectiles | - | DOTS ベースの発射物シミュレーションパッケージ | [README](packages/Projectiles/README.md) |
| UnityKits.SaveData | 対応 | セッション中心のプレイヤーセーブデータ基盤とエディタ拡張パッケージ | [README](packages/SaveData/README.md) |
| UnityKits.Tween | 対応 | 汎用補間アニメーションパッケージ | [README](packages/Tween/README.md) |
| UnityKits.UI | - | UI Toolkit 向けリアクティブ拡張と画面制御パッケージ | [README](packages/UI/README.md) |

## リポジトリ構成

```text
UnityKits/
├── packages/        # 各キットの Pure C# 本体・テスト・Unity UPM パッケージ・Godot アダプタ
├── sandbox/         # 全 UPM パッケージをローカル参照する動作確認・Unity テスト用プロジェクト
├── sandbox-godot/   # Godot アダプタ対応キットをローカル参照する動作確認・Godot ヘッドレステスト用プロジェクト
├── eng/             # Roslyn アナライザ配置
├── tools/           # 環境セットアップ・リント・整合性検査・テスト・UI キャプチャスクリプト群
├── Directory.Build.props / Directory.Packages.props / .editorconfig  # 共通ビルド設定
└── UnityKits.slnx   # 全 .NET プロジェクトを束ねるルート統合ソリューション
```

## 開発者向け

### CI とローカル検証の実範囲

GitHub Actions CI（`build-and-test`）が実走する範囲は **.NET（`UnityKits.slnx` 収録 14 キット）・静的チェック・検証判定器の単体テスト・要求一覧（`plan.json`）生成のみ** に限定される。`UnityKits.slnx` に含まれない 6 キット（`Destruction`, `Health`, `Inspector`, `Movement`, `Projectiles`, `UI`）は Unity 専用キットであり、CI の `.NET` ビルド・テスト対象外となる。

| 検証領域 | 対象範囲 | GitHub Actions CI (`build-and-test`) | ローカル実行コマンド |
| --- | --- | --- | --- |
| 静的チェック・判定器試験 | CSharpier / USS / リポジトリ整合性 / `test_engine_evidence.py` / `test_candidate.py` | 実走（`verified`） | `bash tools/lint.sh`, `python3 -m unittest tools/tests/test_engine_evidence.py tools/tests/test_candidate.py` |
| .NET ビルド・テスト | `UnityKits.slnx` 収録 14 キット（プロジェクト別 TRX 出力） | 実走（`verified`） | `dotnet build UnityKits.slnx && dotnet test UnityKits.slnx` |
| Unity EditMode / PlayMode | `sandbox` 経由の全 20 キット（`Destruction`, `Health`, `Inspector`, `Movement`, `Projectiles`, `UI` を含む） | 未実走（`required/unverified`） | `tools/check-unity-tests.sh [--platform <EditMode\|PlayMode>] [--assembly <name>]` |
| Unity プレイヤービルド | `sandbox` 全 UPM パッケージのプレイヤー向けコンパイル | 未実走（`required/unverified`） | `bash tools/check-player-build.sh` |
| Godot ヘッドレステスト | `sandbox-godot`（Godot アダプタ対応 7 キット） | 未実走（`required/unverified`） | `bash tools/check-godot-tests.sh` |

Unity / Godot の未実走要件は `required/unverified` 扱いとなり、CI の job 成功だけで候補全体の PASS とはみなさない。最終検証では `tools/check-candidate.py plan` で変更差分から要求一覧（`plan.json`）を生成し、各エンジン検証スクリプトに `UK_PLAN` / `UK_REQUIREMENT` / `UK_EVIDENCE` を渡して証跡を保全したうえで、`tools/check-candidate.py verify` で全要件の合格を確認する。

### Git フックの有効化

clone 後に一度だけコミット時フックを有効化する。テストはコミット時には実行しない。

- Linux / macOS: `sh tools/setup-hooks.sh`
- Windows: `powershell -File tools/setup-hooks.ps1`

有効化されるフックは次の 2 つ。

- `pre-commit`: `tools/lint.sh` による CSharpier フォーマット検査、USS 静的検査、`.slnx` 収録検査、リポジトリ整合性検査、影響プロジェクトのビルド
- `commit-msg`: `<prefix>: <日本語の要約>` 形式の件名検証

### `tools/` スクリプト一覧

| スクリプト | 役割と主な使い方 |
| --- | --- |
| `tools/setup-hooks.sh` / `tools/setup-hooks.ps1` | Git フックの有効化。clone 後に 1 回実行 |
| `tools/lint.sh` | ステージ済み変更に対する CSharpier 検査・USS 検査・`.slnx` 網羅検査・リポジトリ整合性検査・影響範囲ビルドを実行。`bash tools/lint.sh` |
| `tools/check-uss.py` | `.uss` ファイルの静的ルール違反を検査。`python3 tools/check-uss.py <file.uss>...` |
| `tools/check-repo-consistency.py` | `UnityKits.slnx` 網羅性・版数一致・TFM・CPM 構成・3 層依存境界を検査。`python3 tools/check-repo-consistency.py` |
| `tools/sync-analyzers.sh` | Roslyn SourceGenerator を Release ビルドし各キットの `Unity/Analyzers/*.dll` へ同期。差分検査のみは `--check` |
| `tools/setup-unity.sh` | Unity 開発環境の冪等セットアップ・無変更診断・btrfs プールベース更新を実行。`bash tools/setup-unity.sh [--check \| --no-import \| --update-pool-base]` |
| `tools/install-unity-analyzers.sh` | `eng/analyzers/Microsoft.Unity.Analyzers.dll` を `sandbox/Assets/RoslynAnalyzers/` へ配置。`sh tools/install-unity-analyzers.sh` |
| `tools/restore-unity-packages.sh` | `NuGetForUnity.Cli` で `sandbox` の NuGet パッケージを `Assets/Packages/` へ復元。`sh tools/restore-unity-packages.sh` |
| `tools/check-unity-tests.sh` | `sandbox` で Unity EditMode / PlayMode テストを実行しコンパイルエラー・終了コード・NUnit XML を検証。既定は EditMode。`tools/check-unity-tests.sh [--platform <EditMode\|PlayMode>] [--assembly <name>] [--filter <expr>]` |
| `tools/check-player-build.sh` | `sandbox` でプレイヤービルドを実行し実行時・エディタ向けアセンブリのコンパイルを検証。`bash tools/check-player-build.sh` |
| `tools/build-android-apk.sh` | `sandbox` デモの Android 署名済み APK をビルドし `apksigner` で署名を検証。署名情報はリポジトリ外のプロパティファイルで渡す。`--app-id` で applicationId を上書きでき、`--skip-verify` で署名検証を省略できる。`bash tools/build-android-apk.sh [--output <path>] [--signing-properties <path>] [--app-id <id>] [--skip-verify]` |
| `tools/setup-godot.sh` | ピン留めされた Godot .NET バイナリの取得・ハッシュ検証・キャッシュ展開・`sandbox-godot` ビルド確認を実行。`bash tools/setup-godot.sh [--check \| --no-build]` |
| `tools/check-godot-tests.sh` | `sandbox-godot` の警告ゼロビルドと `Godot --headless` 結合テストを実行し結果 JSON 再集計・フィルタ一致・ランタイムエラー・0 件実行を検証。`UK_PLAN` / `UK_REQUIREMENT` / `UK_EVIDENCE` 指定時はログ・結果 JSON・`attempt.json` を保全。`bash tools/check-godot-tests.sh [--filter <expr>] [--timeout <sec>] [--quit-after <frames>]` |
| `tools/check-engine-evidence.py` | Unity テスト・プレイヤービルドの実行証跡（NUnit XML・BuildReport・警告・許可 skip・`attempt.json`）を検証。`python3 tools/check-engine-evidence.py <validate-allowed-skips\|verify-unity-test\|verify-player-build> ...` |
| `tools/check-candidate.py` | 変更差分から要求一覧 `plan.json` を導出し（`plan`）、保全された証跡束全体の SHA・ハッシュ・要件網羅性を検証（`verify`）。`python3 tools/check-candidate.py <plan\|verify> ...` |
| `tools/verification-allowed-skips.json` | Unity テストで許可する明示的 skip（完全一致 leaf と理由）の正本定義 |
| `tools/godot-version.txt` | Godot .NET のピン留めバージョン・ダウンロード URL・SHA256 / SHA512 チェックサム定義 |
| `tools/lib/resolve-unity.sh` | Unity 実行ファイル解決・バージョン一致確認・`UnityLockfile` 検査の共通ライブラリ。各スクリプトから `source` して利用 |
| `tools/lib/resolve-godot.sh` | Godot .NET 実行ファイル解決とバージョン定義検証の共通ライブラリ。各スクリプトから `source` して利用 |
| `tools/run-ui-captures.sh` | `LogViewer`・`DebugPanel`・`UiShowcase` を指定解像度で撮影し検証を実行。`tools/run-ui-captures.sh [-t <target>] [-r <WxH>] [-o <dir>] [--verify]` |
| `tools/check-ui-captures.py` | UI キャプチャ画像の決定論的検査を実行し後段 VLM 検査向けの JSON を出力。Python 3 と Pillow が必要。`python3 tools/check-ui-captures.py --capture-dir <dir>` |
| `tools/tests/test_check_ui_captures.py` | `tools/check-ui-captures.py` と `tools/run-ui-captures.sh --verify` の自動テストスイート。`python3 -m unittest tools/tests/test_check_ui_captures.py` |
| `tools/tests/test_engine_evidence.py` | `tools/check-engine-evidence.py` の単体テストスイート。`python3 -m unittest tools/tests/test_engine_evidence.py` |
| `tools/tests/test_candidate.py` | `tools/check-candidate.py` の `plan` / `verify` 正常系・陰性系単体テストスイート。`python3 -m unittest tools/tests/test_candidate.py` |

### Unity 側のテストとサンドボックス

Unity 側のテストと動作確認はリポジトリ直下の `sandbox` プロジェクトに集約している。各ライブラリの UPM パッケージをまとめてローカル参照しており、開けば全ライブラリを同時に試せる。初回セットアップ時はプロジェクトを開く前に次のスクリプトで NuGet DLL とアナライザを準備し、Unity エディタでインポートして `.meta` を確定させる。

```bash
sh tools/restore-unity-packages.sh
sh tools/install-unity-analyzers.sh
```

`git worktree` で作業用ワークツリーを作成する場合は、`nugetforunity` CLI 単体復元では Roslyn アナライザ DLL の Editor 無効化 `.meta` が欠落し Editor アセンブリ全体がロード失敗する。そのため `tools/restore-unity-packages.sh` 単体復元を代替にせず、メインリポジトリ側の正常インポート済み `sandbox/Assets/Packages` を `.meta` ごと補完コピーする。正本スクリプト `/home/user/work/_shared/scripts/init-worktree.sh` は既定で元リポジトリから自動同期する。

EditMode と PlayMode のテストは標準ゲートスクリプト `tools/check-unity-tests.sh` で実行・結果検証する。既定は EditMode で、PlayMode は `--platform PlayMode` を指定する。特定のテストアセンブリや名前空間・テスト名だけを実行する場合は `--assembly` または `--filter` を指定する。

```bash
# 全 EditMode テストを実行する場合
tools/check-unity-tests.sh

# 名前空間・テスト名で絞り込む場合
tools/check-unity-tests.sh --filter "UnityKits.Navigation"

# テストアセンブリ名で絞り込む場合
tools/check-unity-tests.sh --assembly "UnityKits.Navigation.Tests.EditMode"

# PlayMode テストを実行する場合
tools/check-unity-tests.sh --platform PlayMode
```

### Godot 側のテストとサンドボックス

Godot 側のテストと動作確認はリポジトリ直下の `sandbox-godot/` プロジェクトに集約している。`SandboxGodot.csproj` から Godot アダプタ対応の 7 キットをローカル参照し、`Godot --headless` 上でフレームループ結合テストを実行できる。

初回セットアップや環境診断は `tools/setup-godot.sh` を使う。ピン留めバージョンは `tools/godot-version.txt` で管理する。

```bash
# Godot (.NET) バイナリの取得・検証と sandbox-godot の初回ビルド確認
bash tools/setup-godot.sh

# 変更を加えずに前提と整合性のみ診断
bash tools/setup-godot.sh --check
```

ヘッドレス結合テストは `tools/check-godot-tests.sh` で実行する。

```bash
# 全 Godot 結合テストを実行する場合
bash tools/check-godot-tests.sh

# テストケース名の部分一致で絞り込む場合
bash tools/check-godot-tests.sh --filter "Navigation"
```

### プレイヤービルドの確認

エディタ内テストではプレイヤー向けのコンパイルを確認できない。全パッケージがプレイヤービルドで通ることは次のスクリプトで確認する。プロジェクトを開く段階でエディタ向けアセンブリのコンパイルも同時に確認される。

```bash
bash tools/check-player-build.sh
```

### SourceGenerator 同期と UI キャプチャ

Roslyn SourceGenerator を変更した場合は、UPM パッケージ内の DLL を再ビルドして同期する。CI などでの差分確認には `--check` を使う。

```bash
bash tools/sync-analyzers.sh
bash tools/sync-analyzers.sh --check
```

`LogViewer`・`DebugPanel`・`UiShowcase` のレイアウトと描画確認は `tools/run-ui-captures.sh` で実行する。実行には X ディスプレイが必要。

```bash
tools/run-ui-captures.sh
tools/run-ui-captures.sh -t LogViewer -r 1920x1080
```

Pathfinding デモの UI 込みキャプチャは `PathfindingDemoCaptureTool` で撮る。PlayMode へ入って画面そのものを撮影するため IMGUI が写り、X ディスプレイが必要で `-nographics` と `-quit` は付けない。撮影が終わると自ら終了する。保存先は `-captureOutputDir` で指定し、省略時は `../pathfinding-captures` になる。

```bash
"$UNITY_BIN" -batchmode -projectPath sandbox \
  -executeMethod UnityKits.Sandbox.PathfindingDemo.Editor.PathfindingDemoCaptureTool.CaptureBatch \
  -captureOutputDir /path/to/output -logFile /tmp/pathfinding-capture.log
```

Unity の batchmode 実行や APK ビルドは、作業と無関係な設定資産を書き換えることがある。コミット前に `git status` で `sandbox/Assets/AddressableAssetsData/AddressableAssetSettings.asset` と `sandbox/Assets/Settings/URP-Asset.asset` と `sandbox/Assets/UniversalRenderPipelineGlobalSettings.asset` と `sandbox/ProjectSettings/ProjectSettings.asset` の差分と未追跡ファイルを確認し、自分の変更でないものはステージしない。

## ライセンス

[LICENSE](LICENSE) を参照。
