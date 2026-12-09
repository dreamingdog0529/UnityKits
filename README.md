# UnityKits

Unity / C# 向けの自作ライブラリをまとめたモノレポ。
自分一人で使う想定のものなので、管理は割と雑です。

## パッケージ一覧

全 22 キット（23 UPM パッケージ）。`UnityKits.SaveData` はランタイム（`packages/SaveData/Unity`）に加えてエディタ拡張（`packages/SaveData/Unity.Editor`）を同梱しています。

UPM の Git URL は `https://github.com/dreamingdog0529/UnityKits.git?path=/packages/<Kit>/Unity` の形式で導入できます（詳細は各パッケージの README を参照）。

| パッケージ | 説明 | README |
| --- | --- | --- |
| UnityKits.AssetLoading | アセット読み込みの基盤を担うパッケージ | [README](packages/AssetLoading/README.md) |
| UnityKits.Audio | 音源定義による再生とチャンネルの音量を担うパッケージ | [README](packages/Audio/README.md) |
| UnityKits.Debug | 動的ハブ・リモート HTTP 制御・各パッケージ標準アダプタによるライブ観測基盤 | [README](packages/Debug/README.md) |
| UnityKits.Firebase.Core | Firebase の初期化を担う共通基盤パッケージ | [README](packages/Firebase.Core/README.md) |
| UnityKits.Firebase.Crashlytics | Firebase Crashlytics の取り扱いを担うパッケージ | [README](packages/Firebase.Crashlytics/README.md) |
| UnityKits.Foundation | 汎用プリミティブを提供する最下層パッケージ | [README](packages/Foundation/README.md) |
| UnityKits.Graphics | 解像度・フルスクリーン・画質・VSync・フレームレートを管理するパッケージ | [README](packages/Graphics/README.md) |
| UnityKits.Input | Unity Input System のアセット管理、マップ切替、ポーリング読み取り、イベント購読、リバインド、オンスクリーン操作を統合するパッケージ | [README](packages/Input/README.md) |
| UnityKits.Inspector | UI Toolkit ベースの Inspector 拡張属性・SerializeReference 型セレクタ・カスタムエディタ補助を担うパッケージ | [README](packages/Inspector/README.md) |
| UnityKits.Lifecycle | アプリのポーズ・フォーカス・終了状態を扱うパッケージ | [README](packages/Lifecycle/README.md) |
| UnityKits.Logging | ログの出力側を担うパッケージ | [README](packages/Logging/README.md) |
| UnityKits.MasterSerializer | マスタデータの管理を担うパッケージ | [README](packages/MasterSerializer/README.md) |
| UnityKits.Movement | キネマティック・キャラクターモーターを担うパッケージ | [README](packages/Movement/README.md) |
| UnityKits.Navigation | シーン遷移とシーン内の画面遷移をスタックで扱うパッケージ | [README](packages/Navigation/README.md) |
| UnityKits.Pathfinding | 地面・壁面・空中を共通ボリュームで探索する 3D 経路探索パッケージ | [README](packages/Pathfinding/README.md) |
| UnityKits.Pooling | 世代番号付きハンドルで二重返却を防ぐオブジェクトプールを担うパッケージ | [README](packages/Pooling/README.md) |
| UnityKits.Projectiles | DOTS ベースの発射物（直進・放物線・追尾・即着レーザー・反射・貫通・起爆）管理パッケージ | [README](packages/Projectiles/README.md) |
| UnityKits.SaveData | プレイヤーのセーブデータを担うパッケージ（エディタ拡張 `packages/SaveData/Unity.Editor` を同梱） | [README](packages/SaveData/README.md) |
| UnityKits.SignalRouter | UI 操作のシミュレーションとリプレイを担うパッケージ | [README](packages/SignalRouter/README.md) |
| UnityKits.Time | 階層チャネルによる倍率・停止状態の伝播と時間進行を担うパッケージ | [README](packages/Time/README.md) |
| UnityKits.Tween | Transform・UI Toolkit・マテリアル・任意プロパティの補間アニメーションを担うパッケージ | [README](packages/Tween/README.md) |
| UnityKits.UI | UI Toolkit 向けリアクティブ拡張・入力遮断・フォーカス境界・画面 DI スコープを担うパッケージ | [README](packages/UI/README.md) |

## リポジトリ構成

```text
UnityKits/
├── packages/        # 各キットの本体・テスト・UPM パッケージ（packages/<Kit>/Unity 等）
├── sandbox/         # 全 UPM パッケージをローカル参照する動作確認・Unity テスト用プロジェクト
├── eng/             # 共通ビルド設定・Roslyn アナライザ配置
├── tools/           # Git フック設定、リント・USS 検査、NuGet 復元、プレイヤービルド確認スクリプト
└── UnityKits.slnx   # 全 .NET プロジェクトを束ねるルート統合ソリューション
```

## 開発者向け

### Git フックの有効化

clone したら一度だけ、コミット時フックを有効化する。

- Linux / macOS: `sh tools/setup-hooks.sh`
- Windows: `powershell -File tools/setup-hooks.ps1`

有効化されるフックは次の 2 つ（テストはコミット時には実行しない）。

- `pre-commit`（`tools/lint.sh`）: CSharpier フォーマット検査、USS 検査（`tools/check-uss.py`）、`.slnx` 収録検査、影響する `.slnx` のビルド
- `commit-msg`: 日本語件名検証（`<prefix>: <日本語の要約>` 形式）

### Unity 側のテストとサンドボックス

Unity 側のテストと動作確認は、リポジトリ直下の `sandbox` プロジェクトに集約している。各ライブラリの UPM パッケージをまとめてローカル参照しており、開けば全ライブラリを同時に試せる。NuGet の DLL は、プロジェクトを開く前に次のスクリプトで復元しておく（`NuGetForUnity.Cli` を使用）。

```bash
sh tools/restore-unity-packages.sh
```

ライブラリを 1 つだけテストしたいときは、Test Runner で対象のテストアセンブリを選ぶか、コマンドラインで `-testFilter`（名前空間・テスト名フィルタ）や `-assemblyNames`（テストアセンブリ名指定）を使う。

```bash
# 名前空間・テスト名で絞り込む場合
Unity -batchmode -nographics -projectPath sandbox -runTests -testPlatform EditMode -testFilter "UnityKits.Navigation" -testResults test-results.xml

# テストアセンブリ名で絞り込む場合
Unity -batchmode -nographics -projectPath sandbox -runTests -testPlatform EditMode -assemblyNames "UnityKits.Navigation.Tests.EditMode" -testResults test-results.xml
```

### プレイヤービルドの確認

エディタ内テストではプレイヤー向けのコンパイルを確認できない。全パッケージがプレイヤービルドで通ることは、次のスクリプトで確認する。プロジェクトを開く段階でエディタ向けアセンブリのコンパイルも同時に確認される。

```bash
sh tools/check-player-build.sh
```

## ライセンス

[LICENSE](LICENSE) を参照。
