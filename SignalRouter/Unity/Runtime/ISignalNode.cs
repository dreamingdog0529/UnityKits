using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.SignalRouter
{
    /// <summary>
    /// Categorizes the interaction model of a signal node.
    /// </summary>
    public enum SignalNodeKind
    {
        /// <summary>An invokable button control.</summary>
        Button = 0,

        /// <summary>A boolean toggle control.</summary>
        Toggle = 1,

        /// <summary>A bounded numeric slider control.</summary>
        Slider = 2,

        /// <summary>A text input control.</summary>
        Input = 3,

        /// <summary>An option selection control.</summary>
        Select = 4,

        /// <summary>A dialog or modal container control.</summary>
        Dialog = 5,

        /// <summary>A custom control.</summary>
        Custom = 6,
    }

    /// <summary>
    /// Immutable point-in-time snapshot of a registered <see cref="ISignalNode"/>.
    /// </summary>
    public sealed class SignalNodeSnapshot
    {
        private static readonly IReadOnlyDictionary<string, SignalValue> _emptyAttributes = new ReadOnlyDictionary<
            string,
            SignalValue
        >(new Dictionary<string, SignalValue>(0, StringComparer.Ordinal));

        /// <summary>
        /// Initializes a new <see cref="SignalNodeSnapshot"/>.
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

        /// <summary>Gets the unique node identifier.</summary>
        public string Id { get; }

        /// <summary>Gets the node kind.</summary>
        public SignalNodeKind Kind { get; }

        /// <summary>Gets a value indicating whether the node is currently enabled for interaction.</summary>
        public bool IsEnabled { get; }

        /// <summary>Gets the current scalar value of the node.</summary>
        public SignalValue Value { get; }

        /// <summary>Gets the optional human-readable label.</summary>
        public string? Label { get; }

        /// <summary>Gets the optional parent node identifier.</summary>
        public string? ParentId { get; }

        /// <summary>Gets the sorted list of supported action names.</summary>
        public IReadOnlyList<string> Actions { get; }

        /// <summary>Gets additional metadata attributes associated with the node.</summary>
        public IReadOnlyDictionary<string, SignalValue> Attributes { get; }

        /// <summary>Gets the optional numeric range constraint.</summary>
        public SignalRange? Range { get; }

        /// <summary>Gets the optional discrete options constraint.</summary>
        public SignalOptions? Options { get; }
    }

    /// <summary>
    /// Represents a controllable UI or application node registered with a <see cref="SignalHost"/>.
    /// </summary>
    public interface ISignalNode
    {
        /// <summary>Gets the unique identifier of this node.</summary>
        string Id { get; }

        /// <summary>Captures an immutable snapshot of the node's current state.</summary>
        SignalNodeSnapshot CaptureSnapshot();

        /// <summary>Executes a command targeting this node.</summary>
        ValueTask<SignalResult> ExecuteAsync(SignalCommand command, CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// Base class for <see cref="ISignalNode"/> implementations that dispatches standard actions to virtual handlers.
    /// </summary>
    public abstract class SignalNodeBase : ISignalNode
    {
        /// <summary>Initializes a new <see cref="SignalNodeBase"/> with the specified node identifier.</summary>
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

        /// <summary>Handles the standard <see cref="SignalActions.Invoke"/> action.</summary>
        protected virtual SignalResult OnInvoke() =>
            SignalResult.Rejected("UnsupportedAction", "Node '" + Id + "' does not support invoke.");

        /// <summary>Handles the standard <see cref="SignalActions.SetValue"/> action.</summary>
        protected virtual SignalResult OnSetValue(SignalValue value) =>
            SignalResult.Rejected("UnsupportedAction", "Node '" + Id + "' does not support set-value.");

        /// <summary>Handles the standard <see cref="SignalActions.Close"/> action.</summary>
        protected virtual SignalResult OnClose() =>
            SignalResult.Rejected("UnsupportedAction", "Node '" + Id + "' does not support close.");

        /// <summary>Handles any action not covered by the standard handlers.</summary>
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
