using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Debug.Signals
{
    [JsonConverter(typeof(CamelCaseEnumJsonConverter))]
    public enum SignalNodeKind
    {
        Button = 0,
        Toggle = 1,
        Slider = 2,
        Input = 3,
        Select = 4,
        Dialog = 5,
        Custom = 6,
    }

    public sealed class SignalNodeSnapshot
    {
        private static readonly IReadOnlyDictionary<string, SignalValue> _emptyAttributes = new ReadOnlyDictionary<
            string,
            SignalValue
        >(new Dictionary<string, SignalValue>(0, StringComparer.Ordinal));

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
            SignalOptions? options = null,
            string? error = null
        )
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                throw new ArgumentException("Node id must not be empty or whitespace.", nameof(id));
            }

            if (actions is null)
            {
                throw new ArgumentNullException(nameof(actions));
            }

            Id = id;
            Kind = kind;
            IsEnabled = isEnabled;
            Value = value;
            Label = string.IsNullOrWhiteSpace(label) ? id : label;
            ParentId = parentId;
            Range = range;
            Options = options;
            Error = error;

            var sortedActions = new List<string>(actions.Count);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < actions.Count; i++)
            {
                var action = actions[i];
                if (!string.IsNullOrWhiteSpace(action) && seen.Add(action))
                {
                    sortedActions.Add(action);
                }
            }

            sortedActions.Sort(StringComparer.Ordinal);
            Actions = sortedActions.AsReadOnly();
            Attributes = CopyAttributes(attributes);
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
            SignalOptions? options = null,
            string? error = null
        )
        {
            Id = id;
            Kind = kind;
            IsEnabled = isEnabled;
            Value = value;
            Label = string.IsNullOrWhiteSpace(label) ? id : label;
            ParentId = parentId;
            Range = range;
            Options = options;
            Error = error;
            Actions = Array.AsReadOnly(preSortedActions);
            Attributes = CopyAttributes(attributes);
        }

        public string Id { get; }

        public SignalNodeKind Kind { get; }

        public bool IsEnabled { get; }

        public SignalValue Value { get; }

        public string Label { get; }

        public string? ParentId { get; }

        public IReadOnlyList<string> Actions { get; }

        public IReadOnlyDictionary<string, SignalValue> Attributes { get; }

        public SignalRange? Range { get; }

        public SignalOptions? Options { get; }

        public string? Error { get; }

        public bool IsError => Error is not null;

        public bool SupportsAction(string action)
        {
            for (var i = 0; i < Actions.Count; i++)
            {
                if (string.Equals(Actions[i], action, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static IReadOnlyDictionary<string, SignalValue> CopyAttributes(
            IReadOnlyDictionary<string, SignalValue>? attributes
        )
        {
            if (attributes is null || attributes.Count == 0)
            {
                return _emptyAttributes;
            }

            var copy = new SortedDictionary<string, SignalValue>(StringComparer.Ordinal);
            foreach (var pair in attributes)
            {
                if (!string.IsNullOrWhiteSpace(pair.Key))
                {
                    copy[pair.Key] = pair.Value;
                }
            }

            return new ReadOnlyDictionary<string, SignalValue>(copy);
        }
    }

    public interface ISignalNode
    {
        string Id { get; }

        SignalNodeSnapshot CaptureSnapshot();

        ValueTask<SignalResult> ExecuteAsync(SignalCommand command, CancellationToken cancellationToken = default);
    }

    public abstract class SignalNodeBase : ISignalNode
    {
        protected SignalNodeBase(string id)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                throw new ArgumentException("Node id must not be empty or whitespace.", nameof(id));
            }

            Id = id;
        }

        public string Id { get; }

        public abstract SignalNodeSnapshot CaptureSnapshot();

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

        protected virtual SignalResult OnInvoke() =>
            SignalResult.Rejected("UnsupportedAction", $"Node '{Id}' does not support invoke.");

        protected virtual SignalResult OnSetValue(SignalValue value) =>
            SignalResult.Rejected("UnsupportedAction", $"Node '{Id}' does not support set-value.");

        protected virtual SignalResult OnClose() =>
            SignalResult.Rejected("UnsupportedAction", $"Node '{Id}' does not support close.");

        protected virtual SignalResult OnCustomAction(SignalCommand command) =>
            SignalResult.Rejected("UnsupportedAction", $"Node '{Id}' does not support action '{command.Action}'.");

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
