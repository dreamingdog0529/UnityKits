# UnityKits

Unity / C# 向けの自作ライブラリをまとめたリポジトリ。
ライブラリごとにフォルダが分かれているので、使いたいものだけを取り込める。

## パッケージ

### Movement

バックエンド非依存のキネマティック・キャラクターモーターを担うパッケージ

[MovementのREADME](Packages/UnityKits.Movement/README.md)

### UnityKits.SignalRouter

UI操作のシミュレーションとリプレイを担うパッケージ

[SignalRouterのREADME](SignalRouter/README.md)

### UnityKits.PlayerData

プレイヤーのセーブデータを担うパッケージ

[PlayerDataのREADME](PlayerData/README.md)

### UnityKits.SceneScope

シーン遷移とシーン内の画面遷移をスタックで扱うパッケージ

[SceneScopeのREADME](Packages/UnityKits.SceneScope/README.md)

### UnityKits.MasterSerializer

マスタデータの管理を担うパッケージ

[MasterSerializerのREADME](MasterSerializer/README.md)

### UnityKits.Debug

デバッグ情報の登録と取得を担うパッケージ

[DebugのREADME](Debug/README.md)

### UnityKits.Debug.UI

デバッグ状態と操作要素をゲーム内のパネルに表示するパッケージ

[DebugのREADME](Debug/README.md)

### UnityKits.LitMotion

LitMotion 向け拡張を担うパッケージ

[UnityKits.LitMotionのREADME](Packages/UnityKits.LitMotion/README.md)

### Logging

ログの出力側を担うパッケージ

[LoggingのREADME](Logging/README.md)

### Logging.UI

ログのゲーム内ビューアを担うパッケージ

[LoggingのREADME](Logging/README.md)

### Assets

アセット読み込みの基盤を担うパッケージ

[AssetsのREADME](Assets/README.md)

### Input

Unity Input System のアセット管理、マップ切替、ポーリング読み取り、イベント購読、リバインドを統合するパッケージ

[InputのREADME](Input/README.md)

### Audio

音源定義による再生とチャンネルの音量を担うパッケージ

[AudioのREADME](Audio/README.md)

### UnityKits.RefinedUGUI

uGUI の上に置く UI コンポーネント群と画面単位の DI スコープを担うパッケージ

[RefinedUGUIのREADME](Packages/UnityKits.RefinedUGUI/README.md)

### UnityKits.Foundation

汎用プリミティブを提供する最下層パッケージ

[FoundationのREADME](Foundation/README.md)

### UnityKits.Time

階層チャネルによる倍率・停止状態の伝播と時間進行を担うパッケージ

[TimeのREADME](Time/README.md)

### UnityKits.Graphics

解像度・フルスクリーン・画質・VSync・フレームレートを管理するパッケージ

[UnityKits.GraphicsのREADME](Packages/UnityKits.Graphics/README.md)

## 開発者向け

clone したら一度だけ、コミット時チェック（フォーマット検査と影響する .NET ソリューションのビルド）を有効化する。

- Linux / macOS: `sh tools/setup-hooks.sh`
- Windows: `powershell -File tools/setup-hooks.ps1`

チェック内容は `tools/lint.sh` を参照。テストはコミット時には実行しない。

### Unity 側のテストとサンドボックス

Unity 側のテストと動作確認は、リポジトリ直下の `UnityKits.Unity` プロジェクトに集約している。各ライブラリの UPM パッケージをまとめて参照するプロジェクトで、開けば全ライブラリを同時に試せる。NuGet の DLL は、プロジェクトを開く前に NuGetForUnity で復元しておく。

ライブラリを1つだけテストしたいときは、Test Runner でそのライブラリのテストアセンブリを選ぶか、コマンドラインで名前を指定する。

```bash
Unity -batchmode -nographics -projectPath UnityKits.Unity -runTests -testPlatform EditMode -testFilter "UnityKits.SceneScope" -testResults test-results.xml
```

### プレイヤービルドの確認

エディタ内テストではプレイヤー向けのコンパイルを確認できない。全パッケージがプレイヤービルドで通ることは、次のスクリプトで確認する。プロジェクトを開く段階でエディタ向けアセンブリのコンパイルも同時に確認される。

```bash
sh tools/check-player-build.sh
```
