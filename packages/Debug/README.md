# UnityKits.Debug

UnityKits モノレポの統合観測・遠隔制御レイヤー（UPM パッケージ `com.dreamingdog0529.debug` 0.6.0）

状態スナップショット（`ISignalSection`）と遠隔操作ノード（`ISignalNode`）を単一ホスト **`SignalHost`** に一本化し、**Signals**・**DebugHttpServer**・**CLI（`unitykits-debug`）** の 3 面と **DebugPanelView（UI Toolkit）** を提供する。

## 入れ方

UPM で導入する。

```json
"com.dreamingdog0529.debug": "https://github.com/dreamingdog0529/UnityKits.git?path=/packages/Debug/Unity"
```

## 構成

| コンポーネント | 役割 | ターゲット |
| --- | --- | --- |
| `UnityKits.Debug` (`UnityKits.Debug.Signals`) | 単一ホスト `SignalHost`、セクション・ノード登録、コマンド実行・キュー、状態待機、記録・リプレイ・差分比較 | `netstandard2.1` |
| `UnityKits.Debug.Http` (`UnityKits.Debug.Http`) | ローカルループバック既定の HTTP/JSON サーバー `DebugHttpServer`（明示 HTTPS での遠隔接続設定あり）、クライアント `DebugHttpClient`、接続ファイル `DebugConnectionFile` | `netstandard2.1` / `net10.0` |
| `UnityKits.Debug.Cli` (`unitykits-debug`) | `DebugHttpServer` を操作する .NET ツール CLI | `net10.0` |
| `UnityKits.Debug.R3` | `SignalHost` 向けの R3 `Observable<T>` 拡張 | `netstandard2.1` |
| `UnityKits.Debug.Unity` | フレーム駆動ホスト `UnityDebugHost`、`DebugHostBehaviour` | Unity Runtime |
| `UnityKits.Debug.UI` | UI Toolkit オーバーレイ `DebugPanelView`・`DebugPanelModel` | Unity Runtime |
| `UnityKits.Debug.VContainer` | `RegisterDebug` DI 拡張 | Unity Runtime |
| `UnityKits.Debug.Core` | `UnityKits.Core` の Time・Lifecycle・Pooling・Logging 向けアダプタ | Unity Runtime |

## クイックスタート

### 1. SignalHost にセクションとノードを登録する

```csharp
using UnityKits.Debug.Signals;

using var host = SignalHost.Create().Build();

var paused = false;
var scale = 1.0;

using var scope = host.Scope()
    .AddSection("game", () => new { paused, scale })
    .AddButton("game.reset", () => { paused = false; scale = 1.0; }, "Reset")
    .AddToggle("game.paused", () => paused, v => paused = v, "Paused")
    .AddSlider("game.scale", 0, 4, () => scale, v => scale = v, step: 0.5, label: "Scale")
    .Build();

await host.SetValueAsync("game.scale", 0.5);
var snapshot = host.CaptureSnapshot();
```

### 2. HTTP サーバーを起動する

```csharp
using UnityKits.Debug.Http;

using var server = DebugHttpServer
    .Create(host)
    .WithAutoDispatch()
    .WithDefaultConnectionFile()
    .Build()
    .Start();
```

`WithDefaultConnectionFile()` はユーザー専用の安全なディレクトリ配下（`DebugConnectionFile.GetDefaultFilePath()`、例: Linux/macOS の `~/.local/share/unitykits-debug/unitykits-debug.json`、Windows の `%LOCALAPPDATA%\unitykits-debug\unitykits-debug.json`）へ接続ファイルを出力する。任意のパスを `WithConnectionFile(...)` へ渡す場合も、親ディレクトリは本人専用権限（Unix は `0700` かつ本人所有、Windows は本人アクセスのみの保護 DACL）を満たす必要がある。通常のプロジェクト直下や共有 `/tmp` 直下は権限要件を満たさないため使用できない。

Unity では `UnityDebugHost.Create().WithHttpServer().Build().Start()` と `DebugHostBehaviour`（または VContainer の `builder.RegisterDebug(...)`）でメインスレッド駆動のポンプを行う。

### 3. CLI (`unitykits-debug`) で操作する

既定の接続ファイル（`DebugConnectionFile.GetDefaultFilePath()`）を使う場合、`--connection-file` を省略できる。

```bash
unitykits-debug status
unitykits-debug snapshot
unitykits-debug sections
unitykits-debug section game
unitykits-debug nodes --prefix game.
unitykits-debug invoke game.reset
unitykits-debug set game.paused true
unitykits-debug wait game.paused --value true --timeout 3000
unitykits-debug record start --id smoke
unitykits-debug record stop
unitykits-debug replay --id smoke
```

接続先は「`--url` + (`--token` / `--token-stdin`) → `--connection-file` → `UNITYKITS_DEBUG_URL` + `UNITYKITS_DEBUG_TOKEN` → `UNITYKITS_DEBUG_CONNECTION_FILE` → 既定のユーザー専用接続ファイル（`DebugConnectionFile.GetDefaultFilePath()`）」の順で同一出所から解決する（片側のみの指定や異出所からの補完はエラー）。

`--token <token>` はコマンドライン引数としてプロセス一覧（`ps` 等）へ露出するため、ローカル接続では接続ファイルを利用し、明示指定が必要な場合は `--token-stdin` または環境変数 `UNITYKITS_DEBUG_TOKEN` の使用を推奨する。

```bash
printf '%s\n' "$TOKEN" | unitykits-debug --url https://192.168.1.10:8443/ --token-stdin --allow-remote status
```

## セキュリティと接続契約

### 接続ファイル（`DebugConnectionFile`）

- ローカルループバック接続専用であり、非ループバックサーバーでは作成できない。CLI 側で `--allow-remote` を指定しても、接続ファイルから解決した非ループバック URL は拒否される。
- 書き込み・読み取りともに最大 64 KiB を上限とし、シンボリックリンク・リパースポイント・特殊ファイル（FIFO 等）を拒否する。
- 所有者・権限検証のサポート対象は **Windows、Linux（x64 / arm64）、macOS（x64 / arm64）** のみである。Android / iOS などのモバイル環境や未対応アーキテクチャでは安全側（fail-closed）で `UnauthorizedAccessException` を送出するため、接続ファイルを使用しないこと。

### ループバック・トークン・バインド・レート制限・`HttpClient` 注入

- **ループバック許容範囲と正規化**: サーバー・クライアント共通で `127.0.0.1`・`::1`・`localhost` のみをループバックとして扱う（`127.0.0.2` 等の他アドレスは非ループバック扱い）。平文 HTTP の `localhost` は `127.0.0.1` へ正規化され、HTTPS の `localhost` は TLS 証明書名検証のためそのまま維持される。
- **ワイルドカードバインド拒否**: `*`・`+`・`0.0.0.0`・`[::]` へのバインドは拒否される。非ループバックで待ち受ける場合は具体的な IP アドレスまたはホスト名を指定すること。
- **ループバックでの Bearer トークン運用**: ループバックでは `WithBearerToken` 未指定時の暗号学的自動生成（64 桁 hex）を基本とする。ループバックで明示トークンを指定する場合は強度下限を強制しないため、利用者の責任で十分な強度のトークンを設定すること（非ループバックでは 64 桁 hex かつ 4 種以上の文字を含む明示指定が必須）。
- **認証失敗制限（`WithAuthFailureLimit`）の単位**: 制限は送信元ごとではなく **リスナー全体単位** でカウントされる。第三者による連続した認証失敗で上限に達した場合、制限窓が経過するまでは正規利用者に対しても `429 Too Many Requests` が返る。
- **注入 `HttpClient` の信頼契約**: `DebugHttpClient(Uri, ...)` は内部生成する `HttpClientHandler` でプロキシ無効化（`UseProxy = false`）と自動リダイレクト無効化（`AllowAutoRedirect = false`）を強制する。一方、`DebugHttpClient(HttpClient, ...)` へ外部から注入された `HttpClient` は呼び出し側が構成した信頼済みトランスポートとして扱うため、プロキシ無効化と自動リダイレクト無効化は呼び出し側の責任で設定すること。

## 遠隔 HTTPS 接続と OS レベルの証明書バインド

非ループバック接続では平文 HTTP を使用できない。サーバー側で `WithAllowNonLoopback(true)`・明示 HTTPS・固定ポート・64 桁 hex の Bearer トークン・`WithAuthFailureLimit(...)` をすべて設定し、CLI 側で `--allow-remote` と明示 HTTPS の資格組（`--url` + `--token-stdin` / `--token`、または `UNITYKITS_DEBUG_URL` + `UNITYKITS_DEBUG_TOKEN`）を指定する。

> **重要（未検証）**: 実環境でのリモート HTTPS 接続は **未検証（untested）** である。本番運用や実機遠隔接続に用いる場合は、対象環境で事前に接続・証明書検証・エラー挙動を確認すること。

`DebugHttpServer` は .NET の `System.Net.HttpListener` を使用しており、ライブラリ側に証明書・秘密鍵の直接入力 API は持たない。非ループバック HTTPS を使う場合は OS レベルでの証明書バインドが必要となる。

- 参考ドキュメント（Microsoft Learn）:
  - [HttpListener Class (System.Net)](https://learn.microsoft.com/en-us/dotnet/api/system.net.httplistener?view=net-11.0)
  - [方法: ポートを SSL 証明書で構成する](https://learn.microsoft.com/ja-jp/dotnet/framework/wcf/feature-details/how-to-configure-a-port-with-an-ssl-certificate)

### サポート対象環境と前提条件（Windows HTTP.sys）

- 直接の非ループバック HTTPS バインドは **Windows（HTTP.sys）** のみ対象とする。
- 前提条件:
  - `netsh http` による証明書バインドおよび URL ACL 登録には **管理者権限**（昇格したコマンドプロンプト / PowerShell）が必要。
  - 使用するサーバー証明書（秘密鍵付き）をローカルコンピューター証明書ストア（`LocalMachine\My`）へ事前にインポートしておくこと。

```powershell
# 1. 証明書を特定の IP:ポートへバインド（管理者権限）
netsh http add sslcert ipport=<IP>:<port> certhash=<thumbprint> appid={<guid>}

# 2. 非管理者アカウントでサーバーを実行する場合は URL ACL も登録（管理者権限）
netsh http add urlacl url=https://<IP>:<port>/ user=<domain\user>

# バインド状態の確認
netsh http show sslcert ipport=<IP>:<port>

# バインド解除
netsh http delete sslcert ipport=<IP>:<port>
```

### Linux / macOS / モバイルでの制約

Linux・macOS・モバイル（Android / iOS）では .NET `HttpListener` のマネージド実装が Windows の `netsh` による OS 証明書バインドに対応しないため、**`DebugHttpServer` 単体での直接の非ループバック HTTPS は非対応**である。これらの環境で遠隔接続が必要な場合は、`DebugHttpServer` をローカルループバック（`http://127.0.0.1:<port>/`）へバインドした上で、nginx・Caddy・SSH ポートフォワーディング等の TLS 終端を行うリバースプロキシやトンネルを介して接続する構成をとること。

## HTTP API (`/v1/*`)

すべてのエンドポイントは `Authorization: Bearer <token>` を必須とし、`Origin` 拒否・`Host` 検証・`Cache-Control: no-store`・ボディサイズ上限・キュー上限・リクエストタイムアウトを強制する。平文 HTTP はループバック限定で、非ループバックでは明示 HTTPS・64 桁 hex トークン・リスナー全体単位の認証失敗回数制限（超過時は `429 Too Many Requests`）が必須となる。

| メソッド | パス | 用途 |
| --- | --- | --- |
| `GET` | `/v1/health` | 稼働状態・リビジョン・件数・記録状態 |
| `GET` | `/v1/snapshot[?section=<name>]` | セクション・ノード統合スナップショット |
| `GET` | `/v1/sections` | セクション一覧 |
| `GET` | `/v1/sections/<name>` | 単一セクション取得 |
| `GET` | `/v1/nodes[?kind=&prefix=&enabledOnly=]` | ノード一覧とフィルタ |
| `GET` | `/v1/nodes/<id>` | 単一ノード取得 |
| `POST` | `/v1/commands` | コマンド投入・実行（`wait: true/false`） |
| `GET` | `/v1/commands/<id>` | コマンド実行結果取得 |
| `POST` | `/v1/commands/<id>/cancel` | 待機コマンドのキャンセル |
| `POST` | `/v1/wait` | ノード値・有効状態の条件待機 |
| `GET` | `/v1/recordings` | 記録 ID 一覧 |
| `POST` | `/v1/recordings/start` | 記録開始 |
| `POST` | `/v1/recordings/stop` | 記録停止・保存 |
| `POST` | `/v1/replay` | 記録のリプレイと最終スナップショット比較 |

## 依存関係

- `System.Text.Json` 8.0.6（.NET 側は `Directory.Packages.props` で一元管理、Unity sandbox 側は `sandbox/Assets/packages.config` の 8.0.5）
- `Microsoft.Extensions.Logging.Abstractions`
- `R3`（`UnityKits.Debug.R3`）
- `VContainer`（`UnityKits.Debug.VContainer`）
