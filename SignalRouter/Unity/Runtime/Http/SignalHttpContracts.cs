using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace UnityKits.SignalRouter.Http
{
    /// <summary>
    /// SignalRouter v1 API の HTTP ルートパスと URL ビルダーの定義
    /// </summary>
    public static class SignalHttpRoutes
    {
        /// <summary>
        /// サーバーとホストの状態取得のルート
        /// </summary>
        public const string Status = "/v1/status";

        /// <summary>
        /// 登録済みシグナルノードの一覧表示または照会のルート
        /// </summary>
        public const string Nodes = "/v1/nodes";

        /// <summary>
        /// ホストの完全な状態スナップショット取得のルート
        /// </summary>
        public const string Snapshot = "/v1/snapshot";

        /// <summary>
        /// シグナルコマンドの送信または照会のルート
        /// </summary>
        public const string Commands = "/v1/commands";

        /// <summary>
        /// シグナルノードが条件に一致するまで待機するためのルート
        /// </summary>
        public const string Wait = "/v1/wait";

        /// <summary>
        /// 保存済み記録の一覧表示のルート
        /// </summary>
        public const string Recordings = "/v1/recordings";

        /// <summary>
        /// 新しいコマンド記録の開始のルート
        /// </summary>
        public const string RecordingStart = "/v1/recordings/start";

        /// <summary>
        /// アクティブなコマンド記録の停止のルート
        /// </summary>
        public const string RecordingStop = "/v1/recordings/stop";

        /// <summary>
        /// 保存済み記録を再生して状態を比較するためのルート
        /// </summary>
        public const string Replay = "/v1/replay";

        /// <summary>
        /// 特定のシグナルノードのルートパスの構築
        /// </summary>
        /// <param name="nodeId">ノード識別子</param>
        /// <returns>エスケープされたノードのルートパス</returns>
        public static string NodeById(string nodeId)
        {
            if (string.IsNullOrWhiteSpace(nodeId))
            {
                throw new ArgumentException("Node id must not be empty.", nameof(nodeId));
            }

            return Nodes + "/" + Uri.EscapeDataString(nodeId);
        }

        /// <summary>
        /// 特定のコマンドを照会するためのルートパスの構築
        /// </summary>
        /// <param name="commandId">コマンド識別子</param>
        /// <returns>エスケープされたコマンドのルートパス</returns>
        public static string CommandById(string commandId)
        {
            if (string.IsNullOrWhiteSpace(commandId))
            {
                throw new ArgumentException("Command id must not be empty.", nameof(commandId));
            }

            return Commands + "/" + Uri.EscapeDataString(commandId);
        }

        /// <summary>
        /// 保留中コマンドをキャンセルするためのルートパスの構築
        /// </summary>
        /// <param name="commandId">コマンド識別子</param>
        /// <returns>エスケープされたコマンドキャンセルのルートパス</returns>
        public static string CancelCommandById(string commandId) => CommandById(commandId) + "/cancel";
    }

    /// <summary>
    /// SignalRouter HTTP コントラクト用の共有 JSON シリアル化オプション
    /// </summary>
    public static class SignalHttpJson
    {
        /// <summary>
        /// HTTP サーバーとクライアントが使う共有の <see cref="JsonSerializerOptions"/> の取得
        /// </summary>
        public static JsonSerializerOptions Options { get; } =
            new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                PropertyNameCaseInsensitive = true,
                DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            };
    }

    /// <summary>
    /// <see cref="SignalHttpRoutes.Status"/> が返す応答ペイロード
    /// </summary>
    public sealed class SignalStatusDto
    {
        /// <summary>
        /// HTTP プロトコルバージョンの取得と設定
        /// </summary>
        public int ProtocolVersion { get; set; }

        /// <summary>
        /// 現在のホスト状態リビジョンの取得と設定
        /// </summary>
        public long Revision { get; set; }

        /// <summary>
        /// 現在登録されているシグナルノード数の取得と設定
        /// </summary>
        public int NodeCount { get; set; }

        /// <summary>
        /// ホストキュー内の保留中コマンド数の取得と設定
        /// </summary>
        public int PendingCommandCount { get; set; }

        /// <summary>
        /// コマンド記録が現在アクティブかどうかを示す値の取得と設定
        /// </summary>
        public bool IsRecording { get; set; }

        /// <summary>
        /// アクティブな記録の識別子の取得と設定（存在する場合）
        /// </summary>
        public string? CurrentRecordingId { get; set; }

        /// <summary>
        /// 最も最近完了した記録の識別子の取得と設定（存在する場合）
        /// </summary>
        public string? LastRecordingId { get; set; }
    }

    /// <summary>
    /// 範囲付きシグナルノードの数値範囲メタデータ
    /// </summary>
    public sealed class SignalRangeDto
    {
        /// <summary>
        /// 許容される最小値の取得と設定
        /// </summary>
        public double Min { get; set; }

        /// <summary>
        /// 許容される最大値の取得と設定
        /// </summary>
        public double Max { get; set; }

        /// <summary>
        /// 値の間の任意のステップ増分の取得と設定
        /// </summary>
        public double? Step { get; set; }
    }

    /// <summary>
    /// 単一シグナルノードのシリアル化済みスナップショット
    /// </summary>
    public sealed class SignalNodeDto
    {
        /// <summary>
        /// 一意なノード識別子の取得と設定
        /// </summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>
        /// ノード種別の文字列表現の取得と設定
        /// </summary>
        public string Kind { get; set; } = string.Empty;

        /// <summary>
        /// ノードが現在有効かどうかを示す値の取得と設定
        /// </summary>
        public bool IsEnabled { get; set; }

        /// <summary>
        /// ノードの現在の値の取得と設定
        /// </summary>
        public SignalValue Value { get; set; }

        /// <summary>
        /// ノードの任意の人間可読なラベルの取得と設定
        /// </summary>
        public string? Label { get; set; }

        /// <summary>
        /// 任意の親ノード識別子の取得と設定
        /// </summary>
        public string? ParentId { get; set; }

        /// <summary>
        /// ノードがサポートするアクション名の一覧の取得と設定
        /// </summary>
        public List<string> Actions { get; set; } = new List<string>();

        /// <summary>
        /// ノードに関連付けられた任意のカスタム属性の取得と設定
        /// </summary>
        public Dictionary<string, SignalValue>? Attributes { get; set; }

        /// <summary>
        /// ノードの任意の数値範囲制約の取得と設定
        /// </summary>
        public SignalRangeDto? Range { get; set; }

        /// <summary>
        /// ノードの任意の選択可能なオプション値の取得と設定
        /// </summary>
        public List<string>? Options { get; set; }
    }

    /// <summary>
    /// <see cref="SignalHttpRoutes.Nodes"/> が返す応答ペイロード
    /// </summary>
    public sealed class SignalNodesResponseDto
    {
        /// <summary>
        /// 一致するシグナルノードの一覧の取得と設定
        /// </summary>
        public List<SignalNodeDto> Nodes { get; set; } = new List<SignalNodeDto>();
    }

    /// <summary>
    /// <see cref="SignalHttpRoutes.Snapshot"/> が返す応答ペイロード
    /// </summary>
    public sealed class SignalSnapshotResponseDto
    {
        /// <summary>
        /// スナップショット取得時点のホストリビジョンの取得と設定
        /// </summary>
        public long Revision { get; set; }

        /// <summary>
        /// スナップショットが取得された UTC タイムスタンプの取得と設定
        /// </summary>
        public DateTimeOffset CapturedAtUtc { get; set; }

        /// <summary>
        /// スナップショットの決定的なダイジェストハッシュの取得と設定
        /// </summary>
        public string Digest { get; set; } = string.Empty;

        /// <summary>
        /// スナップショットに含まれる登録済みの全ノードの取得と設定
        /// </summary>
        public List<SignalNodeDto> Nodes { get; set; } = new List<SignalNodeDto>();

        /// <summary>
        /// スナップショットに取得された任意のカスタム状態プロバイダーエントリの取得と設定
        /// </summary>
        public Dictionary<string, Dictionary<string, SignalValue>>? States { get; set; }
    }

    /// <summary>
    /// <see cref="SignalHttpRoutes.Commands"/> へコマンドを送信するための要求ペイロード
    /// </summary>
    public sealed class SignalCommandRequestDto
    {
        /// <summary>
        /// 対象シグナルノード識別子の取得と設定
        /// </summary>
        public string NodeId { get; set; } = string.Empty;

        /// <summary>
        /// ノードで実行するアクション名の取得と設定
        /// </summary>
        public string Action { get; set; } = string.Empty;

        /// <summary>
        /// アクション用の任意の名前付き引数の取得と設定
        /// </summary>
        public Dictionary<string, SignalValue>? Arguments { get; set; }

        /// <summary>
        /// トレース用の任意の相関識別子の取得と設定
        /// </summary>
        public string? CorrelationId { get; set; }

        /// <summary>
        /// HTTP 要求が応答前にコマンドの完了を待つかどうかを示す値の取得と設定
        /// </summary>
        public bool WaitForCompletion { get; set; } = true;
    }

    /// <summary>
    /// 送信済みまたは完了済みのコマンドを表す応答ペイロード
    /// </summary>
    public sealed class SignalCommandResponseDto
    {
        /// <summary>
        /// 一意なコマンド識別子の取得と設定
        /// </summary>
        public string CommandId { get; set; } = string.Empty;

        /// <summary>
        /// 対象ノード識別子の取得と設定
        /// </summary>
        public string NodeId { get; set; } = string.Empty;

        /// <summary>
        /// 要求されたアクション名の取得と設定
        /// </summary>
        public string Action { get; set; } = string.Empty;

        /// <summary>
        /// コマンド状態の文字列表現の取得と設定
        /// </summary>
        public string Status { get; set; } = string.Empty;

        /// <summary>
        /// コマンドが失敗または拒否された場合の機械可読なエラーコードの取得と設定
        /// </summary>
        public string? ErrorCode { get; set; }

        /// <summary>
        /// コマンドが失敗または拒否された場合の人間可読なエラーメッセージの取得と設定
        /// </summary>
        public string? ErrorMessage { get; set; }
    }

    /// <summary>
    /// コマンドのキャンセルを試みたときに返される応答ペイロード
    /// </summary>
    public sealed class SignalCancelCommandResponseDto
    {
        /// <summary>
        /// キャンセルが要求されたコマンドの識別子の取得と設定
        /// </summary>
        public string CommandId { get; set; } = string.Empty;

        /// <summary>
        /// コマンドがキャンセルされたかどうかを示す値の取得と設定
        /// </summary>
        public bool Cancelled { get; set; }
    }

    /// <summary>
    /// <see cref="SignalHttpRoutes.Wait"/> 経由でシグナルノードを待機するための要求ペイロード
    /// </summary>
    public sealed class SignalWaitRequestDto
    {
        /// <summary>
        /// 観察するノードの識別子の取得と設定
        /// </summary>
        public string NodeId { get; set; } = string.Empty;

        /// <summary>
        /// <see cref="ExpectedValue"/> を照合対象とするかどうかを示す値の取得と設定
        /// </summary>
        public bool HasExpectedValue { get; set; }

        /// <summary>
        /// <see cref="HasExpectedValue"/> が <see langword="true"/> の場合の期待されるノード値の取得と設定
        /// </summary>
        public SignalValue ExpectedValue { get; set; }

        /// <summary>
        /// ノードの任意の期待される有効状態の取得と設定
        /// </summary>
        public bool? ExpectedEnabled { get; set; }

        /// <summary>
        /// 最大待機時間（ミリ秒単位）の取得と設定
        /// </summary>
        public int TimeoutMs { get; set; } = 5000;
    }

    /// <summary>
    /// <see cref="SignalHttpRoutes.Wait"/> が返す応答ペイロード
    /// </summary>
    public sealed class SignalWaitResponseDto
    {
        /// <summary>
        /// 観察されたノードの識別子の取得と設定
        /// </summary>
        public string NodeId { get; set; } = string.Empty;

        /// <summary>
        /// 待機条件がタイムアウト前に満たされたかどうかを示す値の取得と設定
        /// </summary>
        public bool Matched { get; set; }

        /// <summary>
        /// ノードの最新のスナップショットの取得と設定（存在する場合）
        /// </summary>
        public SignalNodeDto? Node { get; set; }
    }

    /// <summary>
    /// <see cref="SignalHttpRoutes.RecordingStart"/> 経由で記録を開始するための要求ペイロード
    /// </summary>
    public sealed class SignalRecordingStartRequestDto
    {
        /// <summary>
        /// 任意の明示的な記録識別子の取得と設定
        /// </summary>
        public string? RecordingId { get; set; }
    }

    /// <summary>
    /// 記録の開始時または停止時に返される応答ペイロード
    /// </summary>
    public sealed class SignalRecordingResponseDto
    {
        /// <summary>
        /// 記録識別子の取得と設定
        /// </summary>
        public string RecordingId { get; set; } = string.Empty;

        /// <summary>
        /// 記録が現在アクティブかどうかを示す値の取得と設定
        /// </summary>
        public bool IsRecording { get; set; }

        /// <summary>
        /// 記録されたステップ数の取得と設定
        /// </summary>
        public int StepCount { get; set; }
    }

    /// <summary>
    /// <see cref="SignalHttpRoutes.Recordings"/> が返す応答ペイロード
    /// </summary>
    public sealed class SignalRecordingsResponseDto
    {
        /// <summary>
        /// 保存された記録識別子の一覧の取得と設定
        /// </summary>
        public List<string> Recordings { get; set; } = new List<string>();
    }

    /// <summary>
    /// <see cref="SignalHttpRoutes.Replay"/> 経由で記録を再生するための要求ペイロード
    /// </summary>
    public sealed class SignalReplayRequestDto
    {
        /// <summary>
        /// 再生する任意の記録識別子の取得と設定（省略した場合は最後に完了した記録を使用）
        /// </summary>
        public string? RecordingId { get; set; }
    }

    /// <summary>
    /// 記録の再生中に検出された単一の状態差分
    /// </summary>
    public sealed class SignalDiffEntryDto
    {
        /// <summary>
        /// 差分が発生した状態パスの取得と設定
        /// </summary>
        public string Path { get; set; } = string.Empty;

        /// <summary>
        /// 差分の種類の文字列表現の取得と設定
        /// </summary>
        public string Kind { get; set; } = string.Empty;

        /// <summary>
        /// 期待されるシリアル化された値の取得と設定（該当する場合）
        /// </summary>
        public string? Expected { get; set; }

        /// <summary>
        /// 実際のシリアル化された値の取得と設定（該当する場合）
        /// </summary>
        public string? Actual { get; set; }
    }

    /// <summary>
    /// <see cref="SignalHttpRoutes.Replay"/> が返す応答ペイロード
    /// </summary>
    public sealed class SignalReplayResponseDto
    {
        /// <summary>
        /// 再生された記録の識別子の取得と設定
        /// </summary>
        public string RecordingId { get; set; } = string.Empty;

        /// <summary>
        /// 再生状態の文字列表現の取得と設定
        /// </summary>
        public string Status { get; set; } = string.Empty;

        /// <summary>
        /// 再生中に完了したステップ数の取得と設定
        /// </summary>
        public int CompletedSteps { get; set; }

        /// <summary>
        /// 記録内の総ステップ数の取得と設定
        /// </summary>
        public int TotalSteps { get; set; }

        /// <summary>
        /// 再生が失敗した場合の失敗したステップのシーケンス番号の取得と設定
        /// </summary>
        public int? FailedStepSequence { get; set; }

        /// <summary>
        /// 再生が失敗した場合のエラーメッセージの取得と設定
        /// </summary>
        public string? Error { get; set; }

        /// <summary>
        /// 再生後に検出された状態差分の一覧の取得と設定（存在する場合）
        /// </summary>
        public List<SignalDiffEntryDto>? Differences { get; set; }
    }

    /// <summary>
    /// HTTP サーバーが返す構造化エラーペイロード
    /// </summary>
    public sealed class SignalErrorResponseDto
    {
        /// <summary>
        /// 機械可読なエラーコードの取得と設定
        /// </summary>
        public string Code { get; set; } = string.Empty;

        /// <summary>
        /// 人間可読なエラーメッセージの取得と設定
        /// </summary>
        public string Error { get; set; } = string.Empty;
    }
}
