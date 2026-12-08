using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.SignalRouter
{
    /// <summary>
    /// シグナルノードの対話モデルを分類する。
    /// </summary>
    public enum SignalNodeKind
    {
        /// <summary>呼び出し可能なボタンコントロール。</summary>
        Button = 0,

        /// <summary>ブール値のトグルコントロール。</summary>
        Toggle = 1,

        /// <summary>範囲のある数値スライダーコントロール。</summary>
        Slider = 2,

        /// <summary>テキスト入力コントロール。</summary>
        Input = 3,

        /// <summary>選択肢の選択コントロール。</summary>
        Select = 4,

        /// <summary>ダイアログまたはモーダルのコンテナーコントロール。</summary>
        Dialog = 5,

        /// <summary>カスタムコントロール。</summary>
        Custom = 6,
    }

    /// <summary>
    /// 登録された <see cref="ISignalNode"/> の不変の時点スナップショット。
    /// </summary>
    public sealed class SignalNodeSnapshot
    {
        private static readonly IReadOnlyDictionary<string, SignalValue> _emptyAttributes = new ReadOnlyDictionary<
            string,
            SignalValue
        >(new Dictionary<string, SignalValue>(0, StringComparer.Ordinal));

        /// <summary>
        /// <see cref="SignalNodeSnapshot"/> の新しいインスタンスを初期化する。
        /// </summary>
        public SignalNodeSnapshot(
            string id,
            SignalNodeKind kind,
            bool isEnabled,
            IReadOnlyList<string> actions,
            SignalValue value = default,
            string? label = null,
            string? parentId = null,
            IReadOnlyDictionary<string, SignalValue>? attributes = null,
            SignalRange? range = null,
            SignalOptions? options = null
        )
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                throw new ArgumentException("Node id must not be empty.", nameof(id));
            }

            if (actions is null)
            {
                throw new ArgumentNullException(nameof(actions));
            }

            Id = id;
            Kind = kind;
            IsEnabled = isEnabled;
            Value = value;
            Label = label;
            ParentId = parentId;
            Range = range;
            Options = options;

            var sortedActions = new List<string>(actions.Count);
            var seenActions = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < actions.Count; i++)
            {
                var action = actions[i];
                if (!string.IsNullOrWhiteSpace(action) && seenActions.Add(action))
                {
                    sortedActions.Add(action);
                }
            }

            sortedActions.Sort(StringComparer.Ordinal);
            Actions = sortedActions.AsReadOnly();

            if (attributes is null || attributes.Count == 0)
            {
                Attributes = _emptyAttributes;
            }
            else
            {
                var copy = new SortedDictionary<string, SignalValue>(StringComparer.Ordinal);
                foreach (var pair in attributes)
                {
                    if (!string.IsNullOrWhiteSpace(pair.Key))
                    {
                        copy[pair.Key] = pair.Value;
                    }
                }

                Attributes = new ReadOnlyDictionary<string, SignalValue>(copy);
            }
        }

        internal SignalNodeSnapshot(
            string id,
            SignalNodeKind kind,
            bool isEnabled,
            string[] preSortedActions,
            SignalValue value = default,
            string? label = null,
            string? parentId = null,
            IReadOnlyDictionary<string, SignalValue>? attributes = null,
            SignalRange? range = null,
            SignalOptions? options = null
        )
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                throw new ArgumentException("Node id must not be empty.", nameof(id));
            }

            if (preSortedActions is null)
            {
                throw new ArgumentNullException(nameof(preSortedActions));
            }

            Id = id;
            Kind = kind;
            IsEnabled = isEnabled;
            Value = value;
            Label = label;
            ParentId = parentId;
            Range = range;
            Options = options;
            Actions = Array.AsReadOnly(preSortedActions);

            if (attributes is null || attributes.Count == 0)
            {
                Attributes = _emptyAttributes;
            }
            else
            {
                var copy = new SortedDictionary<string, SignalValue>(StringComparer.Ordinal);
                foreach (var pair in attributes)
                {
                    if (!string.IsNullOrWhiteSpace(pair.Key))
                    {
                        copy[pair.Key] = pair.Value;
                    }
                }

                Attributes = new ReadOnlyDictionary<string, SignalValue>(copy);
            }
        }

        /// <summary>一意のノード識別子を取得する。</summary>
        public string Id { get; }

        /// <summary>ノードの種類を取得する。</summary>
        public SignalNodeKind Kind { get; }

        /// <summary>ノードが現在対話のために有効かどうかを示す値を取得する。</summary>
        public bool IsEnabled { get; }

        /// <summary>ノードの現在のスカラー値を取得する。</summary>
        public SignalValue Value { get; }

        /// <summary>任意の人間可読ラベルを取得する。</summary>
        public string? Label { get; }

        /// <summary>任意の親ノード識別子を取得する。</summary>
        public string? ParentId { get; }

        /// <summary>サポートされるアクション名のソート済みリストを取得する。</summary>
        public IReadOnlyList<string> Actions { get; }

        /// <summary>ノードに関連付けられた追加のメタデータ属性を取得する。</summary>
        public IReadOnlyDictionary<string, SignalValue> Attributes { get; }

        /// <summary>任意の数値範囲制約を取得する。</summary>
        public SignalRange? Range { get; }

        /// <summary>任意の離散選択肢制約を取得する。</summary>
        public SignalOptions? Options { get; }
    }

    /// <summary>
    /// <see cref="SignalHost"/> に登録された、制御可能な UI またはアプリケーションノードを表す。
    /// </summary>
    public interface ISignalNode
    {
        /// <summary>このノードの一意の識別子を取得する。</summary>
        string Id { get; }

        /// <summary>ノードの現在の状態の不変スナップショットを取得する。</summary>
        SignalNodeSnapshot CaptureSnapshot();

        /// <summary>このノードを対象とするコマンドを実行する。</summary>
        ValueTask<SignalResult> ExecuteAsync(SignalCommand command, CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// 標準アクションを仮想ハンドラーへディスパッチする <see cref="ISignalNode"/> 実装の基底クラス。
    /// </summary>
    public abstract class SignalNodeBase : ISignalNode
    {
        /// <summary>指定したノード識別子で <see cref="SignalNodeBase"/> の新しいインスタンスを初期化する。</summary>
        protected SignalNodeBase(string id)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                throw new ArgumentException("Node id must not be empty.", nameof(id));
            }

            Id = id;
        }

        /// <inheritdoc />
        public string Id { get; }

        /// <inheritdoc />
        public abstract SignalNodeSnapshot CaptureSnapshot();

        /// <inheritdoc />
        public virtual ValueTask<SignalResult> ExecuteAsync(
            SignalCommand command,
            CancellationToken cancellationToken = default
        )
        {
            if (command is null)
            {
                throw new ArgumentNullException(nameof(command));
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return new ValueTask<SignalResult>(SignalResult.Cancelled());
            }

            return command.Action switch
            {
                SignalActions.Invoke => new ValueTask<SignalResult>(OnInvoke()),
                SignalActions.SetValue => new ValueTask<SignalResult>(ExecuteSetValue(command)),
                SignalActions.Close => new ValueTask<SignalResult>(OnClose()),
                _ => new ValueTask<SignalResult>(OnCustomAction(command)),
            };
        }

        /// <summary>標準の <see cref="SignalActions.Invoke"/> アクションを処理する。</summary>
        protected virtual SignalResult OnInvoke() =>
            SignalResult.Rejected("UnsupportedAction", "Node '" + Id + "' does not support invoke.");

        /// <summary>標準の <see cref="SignalActions.SetValue"/> アクションを処理する。</summary>
        protected virtual SignalResult OnSetValue(SignalValue value) =>
            SignalResult.Rejected("UnsupportedAction", "Node '" + Id + "' does not support set-value.");

        /// <summary>標準の <see cref="SignalActions.Close"/> アクションを処理する。</summary>
        protected virtual SignalResult OnClose() =>
            SignalResult.Rejected("UnsupportedAction", "Node '" + Id + "' does not support close.");

        /// <summary>標準ハンドラーで扱われないアクションを処理する。</summary>
        protected virtual SignalResult OnCustomAction(SignalCommand command) =>
            SignalResult.Rejected(
                "UnsupportedAction",
                "Node '" + Id + "' does not support action '" + command.Action + "'."
            );

        private SignalResult ExecuteSetValue(SignalCommand command)
        {
            if (!command.TryGetArgument(SignalActions.ValueArgument, out var value))
            {
                return SignalResult.Rejected("MissingArgument", "Action 'set-value' requires a 'value' argument.");
            }

            return OnSetValue(value);
        }
    }
}
