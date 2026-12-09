using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Debug.Signals
{
    /// <summary>
    /// <see cref="SignalCommand"/> の実行ライフサイクルの状態
    /// </summary>
    public enum SignalStatus
    {
        /// <summary>コマンドがキューに入り、実行を待っている状態</summary>
        Pending = 0,

        /// <summary>コマンドが実行され、成功した状態</summary>
        Succeeded = 1,

        /// <summary>検証または状態の制約によりコマンドが拒否された状態</summary>
        Rejected = 2,

        /// <summary>予期しないエラーまたは無効なノード結果によりコマンドが失敗した状態</summary>
        Failed = 3,

        /// <summary>実行前または実行中にコマンドがキャンセルされた状態</summary>
        Cancelled = 4,
    }

    /// <summary>
    /// 登録済みのシグナルノードを対象とする不変コマンド
    /// </summary>
    public sealed class SignalCommand
    {
        private static readonly IReadOnlyDictionary<string, SignalValue> _emptyArguments = new ReadOnlyDictionary<
            string,
            SignalValue
        >(new Dictionary<string, SignalValue>(0, StringComparer.Ordinal));

        /// <summary><see cref="SignalCommand"/> の新しいインスタンスの初期化</summary>
        public SignalCommand(
            string nodeId,
            string action,
            IReadOnlyDictionary<string, SignalValue>? arguments = null,
            string? correlationId = null
        )
        {
            if (string.IsNullOrWhiteSpace(nodeId))
            {
                throw new ArgumentException("NodeId must not be empty.", nameof(nodeId));
            }

            if (string.IsNullOrWhiteSpace(action))
            {
                throw new ArgumentException("Action must not be empty.", nameof(action));
            }

            NodeId = nodeId;
            Action = action;
            CorrelationId = string.IsNullOrWhiteSpace(correlationId) ? null : correlationId;

            if (arguments is null || arguments.Count == 0)
            {
                Arguments = _emptyArguments;
            }
            else
            {
                var copy = new Dictionary<string, SignalValue>(arguments.Count, StringComparer.Ordinal);
                foreach (var pair in arguments)
                {
                    if (string.IsNullOrWhiteSpace(pair.Key))
                    {
                        throw new ArgumentException("Argument names must not be empty.", nameof(arguments));
                    }

                    copy[pair.Key] = pair.Value;
                }

                Arguments = new ReadOnlyDictionary<string, SignalValue>(copy);
            }
        }

        /// <summary>対象ノードの識別子の取得</summary>
        public string NodeId { get; }

        /// <summary>実行するアクション名の取得</summary>
        public string Action { get; }

        /// <summary>コマンド引数の読み取り専用ディクショナリの取得</summary>
        public IReadOnlyDictionary<string, SignalValue> Arguments { get; }

        /// <summary>任意の相関識別子の取得</summary>
        public string? CorrelationId { get; }

        /// <summary><see cref="Arguments"/> からの名前付き引数の取得の試行</summary>
        public bool TryGetArgument(string name, out SignalValue value) => Arguments.TryGetValue(name, out value);

        /// <summary>指定した引数を追加または更新した、このコマンドのコピー</summary>
        public SignalCommand WithArg(string name, SignalValue value)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("Argument name must not be empty.", nameof(name));
            }

            var next = new Dictionary<string, SignalValue>(Arguments.Count + 1, StringComparer.Ordinal);
            foreach (var pair in Arguments)
            {
                next[pair.Key] = pair.Value;
            }

            next[name] = value;
            return new SignalCommand(NodeId, Action, next, CorrelationId);
        }

        /// <summary>真偽値引数を持つ、このコマンドのコピー</summary>
        public SignalCommand WithArg(string name, bool value) => WithArg(name, SignalValue.From(value));

        /// <summary>32 ビット整数引数を持つ、このコマンドのコピー</summary>
        public SignalCommand WithArg(string name, int value) => WithArg(name, SignalValue.From(value));

        /// <summary>64 ビット整数引数を持つ、このコマンドのコピー</summary>
        public SignalCommand WithArg(string name, long value) => WithArg(name, SignalValue.From(value));

        /// <summary>倍精度浮動小数点引数を持つ、このコマンドのコピー</summary>
        public SignalCommand WithArg(string name, double value) => WithArg(name, SignalValue.From(value));

        /// <summary>文字列引数を持つ、このコマンドのコピー</summary>
        public SignalCommand WithArg(string name, string? value) => WithArg(name, SignalValue.From(value));

        /// <summary>指定した相関識別子を持つ、このコマンドのコピー</summary>
        public SignalCommand WithCorrelationId(string? correlationId) =>
            new SignalCommand(NodeId, Action, Arguments, correlationId);

        /// <summary>指定したノードとアクションに対する <see cref="SignalCommand"/> の作成</summary>
        public static SignalCommand For(string nodeId, string action) => new SignalCommand(nodeId, action);

        /// <summary>標準の <see cref="SignalActions.Invoke"/> コマンドの作成</summary>
        public static SignalCommand Invoke(string nodeId, string? correlationId = null) =>
            new SignalCommand(nodeId, SignalActions.Invoke, null, correlationId);

        /// <summary>標準の <see cref="SignalActions.SetValue"/> コマンドの作成</summary>
        public static SignalCommand SetValue(string nodeId, SignalValue value, string? correlationId = null) =>
            new SignalCommand(
                nodeId,
                SignalActions.SetValue,
                new Dictionary<string, SignalValue>(1, StringComparer.Ordinal)
                {
                    [SignalActions.ValueArgument] = value,
                },
                correlationId
            );

        /// <summary>標準の <see cref="SignalActions.Close"/> コマンドの作成</summary>
        public static SignalCommand Close(string nodeId, string? correlationId = null) =>
            new SignalCommand(nodeId, SignalActions.Close, null, correlationId);
    }

    /// <summary>
    /// <see cref="SignalHost"/> 上で <see cref="SignalCommand"/> を構成しディスパッチするための Fluent ビルダー
    /// </summary>
    public readonly struct SignalCommandRequest
    {
        private readonly SignalHost _host;
        private readonly SignalCommand _command;

        internal SignalCommandRequest(SignalHost host, SignalCommand command)
        {
            _host = host;
            _command = command;
        }

        /// <summary>内包する <see cref="SignalCommand"/> の取得</summary>
        public SignalCommand Command
        {
            get
            {
                EnsureValid();
                return _command;
            }
        }

        /// <summary>指定した引数を追加または更新したリクエスト</summary>
        public SignalCommandRequest WithArg(string name, SignalValue value)
        {
            EnsureValid();
            return new SignalCommandRequest(_host, _command.WithArg(name, value));
        }

        /// <summary>真偽値引数を持つリクエスト</summary>
        public SignalCommandRequest WithArg(string name, bool value) => WithArg(name, SignalValue.From(value));

        /// <summary>32 ビット整数引数を持つリクエスト</summary>
        public SignalCommandRequest WithArg(string name, int value) => WithArg(name, SignalValue.From(value));

        /// <summary>64 ビット整数引数を持つリクエスト</summary>
        public SignalCommandRequest WithArg(string name, long value) => WithArg(name, SignalValue.From(value));

        /// <summary>倍精度浮動小数点引数を持つリクエスト</summary>
        public SignalCommandRequest WithArg(string name, double value) => WithArg(name, SignalValue.From(value));

        /// <summary>文字列引数を持つリクエスト</summary>
        public SignalCommandRequest WithArg(string name, string? value) => WithArg(name, SignalValue.From(value));

        /// <summary>指定した相関識別子を持つリクエスト</summary>
        public SignalCommandRequest WithCorrelationId(string? correlationId)
        {
            EnsureValid();
            return new SignalCommandRequest(_host, _command.WithCorrelationId(correlationId));
        }

        /// <summary>対象の <see cref="SignalHost"/> へのコマンドのキュー登録</summary>
        public SignalCommandHandle Enqueue(CancellationToken cancellationToken = default)
        {
            EnsureValid();
            return _host.Enqueue(_command, cancellationToken);
        }

        /// <summary>コマンドをキューに入れ、コマンド結果で完了するタスク</summary>
        public Task<SignalCommandResult> ExecuteAsync(CancellationToken cancellationToken = default)
        {
            EnsureValid();
            return _host.SendAsync(_command, cancellationToken);
        }

        private void EnsureValid()
        {
            if (_host is null || _command is null)
            {
                throw new InvalidOperationException("SignalCommandRequest is not initialized.");
            }
        }
    }

    /// <summary>
    /// <see cref="SignalCommand"/> の実行後にノードが返す結果
    /// </summary>
    public readonly struct SignalResult : IEquatable<SignalResult>
    {
        private SignalResult(SignalStatus status, string? errorCode, string? errorMessage)
        {
            Status = status;
            ErrorCode = errorCode;
            ErrorMessage = errorMessage;
        }

        /// <summary>実行状態の取得</summary>
        public SignalStatus Status { get; }

        /// <summary>任意の機械可読エラーコードの取得</summary>
        public string? ErrorCode { get; }

        /// <summary>任意の人間可読エラーメッセージの取得</summary>
        public string? ErrorMessage { get; }

        /// <summary><see cref="Status"/> が <see cref="SignalStatus.Succeeded"/> かどうかを示す値の取得</summary>
        public bool IsSuccess => Status == SignalStatus.Succeeded;

        /// <summary>成功結果の作成</summary>
        public static SignalResult Succeeded() => new SignalResult(SignalStatus.Succeeded, null, null);

        /// <summary>指定したエラーコードと任意のメッセージを持つ拒否結果の作成</summary>
        public static SignalResult Rejected(string errorCode, string? errorMessage = null)
        {
            if (string.IsNullOrWhiteSpace(errorCode))
            {
                throw new ArgumentException("ErrorCode must not be empty.", nameof(errorCode));
            }

            return new SignalResult(SignalStatus.Rejected, errorCode, errorMessage);
        }

        /// <summary>指定したエラーコードと任意のメッセージを持つ失敗結果の作成</summary>
        public static SignalResult Failed(string errorCode, string? errorMessage = null)
        {
            if (string.IsNullOrWhiteSpace(errorCode))
            {
                throw new ArgumentException("ErrorCode must not be empty.", nameof(errorCode));
            }

            return new SignalResult(SignalStatus.Failed, errorCode, errorMessage);
        }

        /// <summary>任意のメッセージを持つキャンセル結果の作成</summary>
        public static SignalResult Cancelled(string? errorMessage = null) =>
            new SignalResult(SignalStatus.Cancelled, "Cancelled", errorMessage);

        /// <inheritdoc />
        public bool Equals(SignalResult other) =>
            Status == other.Status
            && string.Equals(ErrorCode, other.ErrorCode, StringComparison.Ordinal)
            && string.Equals(ErrorMessage, other.ErrorMessage, StringComparison.Ordinal);

        /// <inheritdoc />
        public override bool Equals(object? obj) => obj is SignalResult other && Equals(other);

        /// <inheritdoc />
        public override int GetHashCode() => HashCode.Combine(Status, ErrorCode, ErrorMessage);

        /// <summary>2 つの <see cref="SignalResult"/> 値が等しいかどうかの判定</summary>
        public static bool operator ==(SignalResult left, SignalResult right) => left.Equals(right);

        /// <summary>2 つの <see cref="SignalResult"/> 値が等しくないかどうかの判定</summary>
        public static bool operator !=(SignalResult left, SignalResult right) => !left.Equals(right);

        /// <inheritdoc />
        public override string ToString() => ErrorCode is null ? Status.ToString() : Status + " (" + ErrorCode + ")";
    }

    /// <summary>
    /// ルーティングされた <see cref="SignalCommand"/> の完了結果
    /// </summary>
    public sealed class SignalCommandResult
    {
        /// <summary><see cref="SignalCommandResult"/> の新しいインスタンスの初期化</summary>
        public SignalCommandResult(
            string commandId,
            SignalCommand command,
            SignalStatus status,
            string? errorCode,
            string? errorMessage,
            DateTimeOffset completedAtUtc
        )
        {
            CommandId = commandId ?? throw new ArgumentNullException(nameof(commandId));
            Command = command ?? throw new ArgumentNullException(nameof(command));
            Status = status;
            ErrorCode = errorCode;
            ErrorMessage = errorMessage;
            CompletedAtUtc = completedAtUtc;
        }

        /// <summary>ホストが割り当てたコマンド識別子の取得</summary>
        public string CommandId { get; }

        /// <summary>実行されたコマンドの取得</summary>
        public SignalCommand Command { get; }

        /// <summary>コマンドの実行状態の取得</summary>
        public SignalStatus Status { get; }

        /// <summary><see cref="Status"/> が <see cref="SignalStatus.Succeeded"/> かどうかを示す値の取得</summary>
        public bool IsSuccess => Status == SignalStatus.Succeeded;

        /// <summary>任意のエラーコードの取得</summary>
        public string? ErrorCode { get; }

        /// <summary>任意のエラーメッセージの取得</summary>
        public string? ErrorMessage { get; }

        /// <summary>コマンド実行が完了した UTC タイムスタンプの取得</summary>
        public DateTimeOffset CompletedAtUtc { get; }
    }

    /// <summary>
    /// キューに入れられた <see cref="SignalCommand"/> とその完了タスクへのハンドル
    /// </summary>
    public sealed class SignalCommandHandle
    {
        /// <summary><see cref="SignalCommandHandle"/> の新しいインスタンスの初期化</summary>
        public SignalCommandHandle(string commandId, Task<SignalCommandResult> completion)
        {
            CommandId = commandId ?? throw new ArgumentNullException(nameof(commandId));
            Completion = completion ?? throw new ArgumentNullException(nameof(completion));
        }

        /// <summary>ホストが割り当てたコマンド識別子の取得</summary>
        public string CommandId { get; }

        /// <summary>コマンドの実行が終わると完了するタスクの取得</summary>
        public Task<SignalCommandResult> Completion { get; }
    }
}
