#if REFINEDUGUI_SUPPORT_SIGNALROUTER
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using R3;
using UnityEngine;
using UnityKits.SignalRouter;

namespace UnityKits.RefinedUGUI.SignalRouter
{
    public sealed class SignalRouterBinder : ISideEffectExecutor, IDisposable
    {
        public const string DefaultStateDocumentId = "ui";

        private readonly string _stateDocumentId;
        private readonly Dictionary<string, Binding> _bindings = new Dictionary<string, Binding>(StringComparer.Ordinal);
        private readonly Dictionary<RefinedToggle, string> _toggleIds = new Dictionary<RefinedToggle, string>();
        private readonly HashSet<RefinedToggleGroup> _groups = new HashSet<RefinedToggleGroup>();
        private SignalKernel _kernel;
        private string _lastPublishedControls;
        private bool _disposed;

        public SignalRouterBinder(string stateDocumentId = DefaultStateDocumentId)
        {
            _stateDocumentId = stateDocumentId;
        }

        public SignalRouterBinder(SignalKernel kernel, string stateDocumentId = DefaultStateDocumentId)
            : this(stateDocumentId)
        {
            Attach(kernel);
        }

        public void Attach(SignalKernel kernel)
        {
            ThrowIfDisposed();
            if (kernel == null)
                throw new ArgumentNullException(nameof(kernel));
            if (_kernel != null)
                throw new InvalidOperationException("The binder is already attached to a kernel.");
            if (_stateDocumentId != null && !HasStateDocument(kernel, _stateDocumentId))
                throw new InvalidOperationException("State document '" + _stateDocumentId + "' is not registered on the kernel. Call AddRefinedUguiState when building the kernel.");

            _kernel = kernel;
            foreach (var binding in new List<Binding>(_bindings.Values))
            {
                binding.RegisterWith(kernel);
            }

            PublishState();
        }

        public IDisposable BindButton(string nodeId, Pressable button)
        {
            ThrowIfDisposed();
            GuardNodeId(nodeId);
            if (button == null)
                throw new ArgumentNullException(nameof(button));
            EnsureNodeIdAvailable(nodeId);

            var binding = new ButtonBinding(this, nodeId, button);
            AddBinding(binding);
            return binding;
        }

        public IDisposable BindToggle(string nodeId, RefinedToggle toggle)
        {
            ThrowIfDisposed();
            GuardNodeId(nodeId);
            if (toggle == null)
                throw new ArgumentNullException(nameof(toggle));
            EnsureNodeIdAvailable(nodeId);
            if (_toggleIds.ContainsKey(toggle))
                throw new InvalidOperationException("The toggle is already bound: " + nodeId);

            var binding = new ToggleBinding(this, nodeId, toggle);
            _toggleIds.Add(toggle, nodeId);
            AddBinding(binding);
            return binding;
        }

        public IDisposable BindSlider(string nodeId, RefinedSlider slider)
        {
            ThrowIfDisposed();
            GuardNodeId(nodeId);
            if (slider == null)
                throw new ArgumentNullException(nameof(slider));
            EnsureNodeIdAvailable(nodeId);

            var binding = new SliderBinding(this, nodeId, slider);
            AddBinding(binding);
            return binding;
        }

        public IDisposable BindToggleGroup(string nodeId, RefinedToggleGroup group)
        {
            ThrowIfDisposed();
            GuardNodeId(nodeId);
            if (group == null)
                throw new ArgumentNullException(nameof(group));
            EnsureNodeIdAvailable(nodeId);
            if (_groups.Contains(group))
                throw new InvalidOperationException("The toggle group is already bound: " + nodeId);

            var binding = new ToggleGroupBinding(this, nodeId, group);
            _groups.Add(group);
            AddBinding(binding);
            return binding;
        }

        public bool Contains(string nodeId)
        {
            return nodeId != null && _bindings.ContainsKey(nodeId);
        }

        public ValueTask<SideEffectResult> ExecuteAsync(SideEffectRequest request, CancellationToken cancellationToken)
        {
            if (request == null)
                throw new ArgumentNullException(nameof(request));
            if (_disposed || !_bindings.TryGetValue(request.NodeId, out var binding))
                return new ValueTask<SideEffectResult>(SideEffectResult.NotCovered("No UI control is bound to node '" + request.NodeId + "'."));

            try
            {
                return new ValueTask<SideEffectResult>(binding.Execute(request));
            }
            catch (Exception exception)
            {
                return new ValueTask<SideEffectResult>(SideEffectResult.Failed("Control '" + request.NodeId + "' failed: " + exception.Message));
            }
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            foreach (var binding in new List<Binding>(_bindings.Values))
            {
                binding.Dispose();
            }

            _disposed = true;
            _bindings.Clear();
            _toggleIds.Clear();
            _groups.Clear();
            _kernel = null;
        }

        private static bool HasStateDocument(SignalKernel kernel, string documentId)
        {
            foreach (var schema in kernel.State.Schemas)
            {
                if (string.Equals(schema.DocumentId, documentId, StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        private static void GuardNodeId(string nodeId)
        {
            if (string.IsNullOrWhiteSpace(nodeId))
                throw new ArgumentException("The node id must not be null or blank.", nameof(nodeId));
        }

        private void EnsureNodeIdAvailable(string nodeId)
        {
            if (_bindings.ContainsKey(nodeId))
                throw new ArgumentException("A control is already bound to node '" + nodeId + "'.", nameof(nodeId));
        }

        private void AddBinding(Binding binding)
        {
            _bindings.Add(binding.NodeId, binding);
            if (_kernel != null)
            {
                binding.RegisterWith(_kernel);
            }

            PublishState();
        }

        private void Release(Binding binding)
        {
            if (!_bindings.Remove(binding.NodeId))
                return;

            if (binding is ToggleBinding toggleBinding)
            {
                _toggleIds.Remove(toggleBinding.Target);
            }

            if (binding is ToggleGroupBinding groupBinding)
            {
                _groups.Remove(groupBinding.Target);
            }

            PublishState();
        }

        private string ResolveToggleId(RefinedToggle toggle)
        {
            return _toggleIds.TryGetValue(toggle, out var nodeId) ? nodeId : null;
        }

        private void PublishState()
        {
            if (_disposed || _kernel == null || _stateDocumentId == null)
                return;

            var controls = BuildControlsJson();
            if (string.Equals(controls, _lastPublishedControls, StringComparison.Ordinal))
                return;

            var controlCount = _bindings.Count;
            _kernel.State.Publish(_stateDocumentId, writer =>
            {
                writer.Set("controls", StateValue.FromString(controls));
                writer.Set("controlCount", StateValue.FromInt32(controlCount));
            });
            _lastPublishedControls = controls;
        }

        private string BuildControlsJson()
        {
            var nodeIds = new List<string>(_bindings.Keys);
            nodeIds.Sort(StringComparer.Ordinal);
            var builder = new StringBuilder();
            builder.Append('{');
            for (var i = 0; i < nodeIds.Count; i++)
            {
                if (i > 0)
                    builder.Append(',');
                AppendJsonString(builder, nodeIds[i]);
                builder.Append(':');
                _bindings[nodeIds[i]].WriteEntry(builder);
            }

            builder.Append('}');
            return builder.ToString();
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(SignalRouterBinder));
        }

        private static bool IsAlive(UnityEngine.Object target)
        {
            return target != null;
        }

        private static bool AcceptsInput(Pressable target)
        {
            return target.IsInteractableInHierarchy.CurrentValue && !target.IsInputBlockedInHierarchy.CurrentValue;
        }

        private static void AppendJsonString(StringBuilder builder, string value)
        {
            builder.Append('"');
            foreach (var character in value)
            {
                switch (character)
                {
                    case '"':
                        builder.Append("\\\"");
                        break;
                    case '\\':
                        builder.Append("\\\\");
                        break;
                    case '\n':
                        builder.Append("\\n");
                        break;
                    case '\r':
                        builder.Append("\\r");
                        break;
                    case '\t':
                        builder.Append("\\t");
                        break;
                    default:
                        if (character < ' ')
                        {
                            builder.Append("\\u");
                            builder.Append(((int)character).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            builder.Append(character);
                        }

                        break;
                }
            }

            builder.Append('"');
        }

        private static string FormatNumber(float value)
        {
            return value.ToString("R", CultureInfo.InvariantCulture);
        }

        private static string FormatBool(bool value)
        {
            return value ? "true" : "false";
        }

        private abstract class Binding : IDisposable
        {
            private readonly List<IDisposable> _subscriptions = new List<IDisposable>();
            private bool _disposed;

            protected Binding(SignalRouterBinder owner, string nodeId)
            {
                Owner = owner;
                NodeId = nodeId;
            }

            protected SignalRouterBinder Owner { get; }

            public string NodeId { get; }

            private IDisposable Registration { get; set; }

            protected void Track(IDisposable subscription)
            {
                _subscriptions.Add(subscription);
            }

            protected void Refresh()
            {
                if (!_disposed)
                {
                    Owner.PublishState();
                }
            }

            public void RegisterWith(SignalKernel kernel)
            {
                Registration = kernel.Nodes.Register(CreateDescriptor());
            }

            public abstract NodeDescriptor CreateDescriptor();

            public abstract void WriteEntry(StringBuilder builder);

            public abstract SideEffectResult Execute(SideEffectRequest request);

            public void Dispose()
            {
                if (_disposed)
                    return;

                _disposed = true;
                foreach (var subscription in _subscriptions)
                {
                    subscription.Dispose();
                }

                _subscriptions.Clear();
                Registration?.Dispose();
                Registration = null;
                Owner.Release(this);
            }
        }

        private sealed class ButtonBinding : Binding
        {
            private readonly Pressable _target;

            internal ButtonBinding(SignalRouterBinder owner, string nodeId, Pressable target)
                : base(owner, nodeId)
            {
                _target = target;
                Track(target.IsInteractableInHierarchy.Skip(1).Subscribe(_ => Refresh()));
                Track(target.IsInputBlockedInHierarchy.Skip(1).Subscribe(_ => Refresh()));
            }

            public override NodeDescriptor CreateDescriptor()
            {
                return new NodeDescriptor(NodeId, new[] { new CapabilityDescriptor(RefinedUguiCapabilities.Invoke) });
            }

            public override void WriteEntry(StringBuilder builder)
            {
                builder.Append("{\"kind\":\"button\",\"interactable\":");
                builder.Append(FormatBool(IsAlive(_target) && AcceptsInput(_target)));
                builder.Append('}');
            }

            public override SideEffectResult Execute(SideEffectRequest request)
            {
                if (!string.Equals(request.Capability, RefinedUguiCapabilities.Invoke, StringComparison.Ordinal))
                    return SideEffectResult.Rejected("Control '" + NodeId + "' does not support capability '" + request.Capability + "'.");
                if (!IsAlive(_target))
                    return SideEffectResult.Refused("Control '" + NodeId + "' is no longer available.");
                if (!AcceptsInput(_target))
                    return SideEffectResult.Refused("Control '" + NodeId + "' is not interactable.");

                _target.PerformClick();
                return SideEffectResult.Succeeded();
            }
        }

        private sealed class ToggleBinding : Binding
        {
            internal ToggleBinding(SignalRouterBinder owner, string nodeId, RefinedToggle target)
                : base(owner, nodeId)
            {
                Target = target;
                Track(target.IsOn.Skip(1).Subscribe(_ => Refresh()));
                Track(target.IsInteractableInHierarchy.Skip(1).Subscribe(_ => Refresh()));
                Track(target.IsInputBlockedInHierarchy.Skip(1).Subscribe(_ => Refresh()));
            }

            internal RefinedToggle Target { get; }

            public override NodeDescriptor CreateDescriptor()
            {
                return new NodeDescriptor(NodeId, new[] { new CapabilityDescriptor(RefinedUguiCapabilities.Invoke), new CapabilityDescriptor(RefinedUguiCapabilities.SetValue, new[] { new CapabilityParameter(RefinedUguiCapabilities.ValueArgument, StateFieldKind.Boolean) }) });
            }

            public override void WriteEntry(StringBuilder builder)
            {
                builder.Append("{\"kind\":\"toggle\",\"interactable\":");
                builder.Append(FormatBool(IsAlive(Target) && AcceptsInput(Target)));
                if (IsAlive(Target))
                {
                    builder.Append(",\"value\":");
                    builder.Append(FormatBool(Target.IsOn.CurrentValue));
                }

                builder.Append('}');
            }

            public override SideEffectResult Execute(SideEffectRequest request)
            {
                if (string.Equals(request.Capability, RefinedUguiCapabilities.Invoke, StringComparison.Ordinal))
                {
                    var refused = RefuseIfUnavailable();
                    if (refused != null)
                        return refused;
                    return SetIsOn(!Target.IsOn.CurrentValue);
                }

                if (string.Equals(request.Capability, RefinedUguiCapabilities.SetValue, StringComparison.Ordinal))
                {
                    if (!request.Arguments.TryGetValue(RefinedUguiCapabilities.ValueArgument, out var argument))
                        return SideEffectResult.Rejected("Missing required argument '" + RefinedUguiCapabilities.ValueArgument + "'.");
                    if (argument.Kind != StateFieldKind.Boolean)
                        return SideEffectResult.Rejected("Argument '" + RefinedUguiCapabilities.ValueArgument + "' must be Boolean but was " + argument.Kind + ".");

                    var refused = RefuseIfUnavailable();
                    if (refused != null)
                        return refused;
                    return SetIsOn(argument.BooleanValue);
                }

                return SideEffectResult.Rejected("Control '" + NodeId + "' does not support capability '" + request.Capability + "'.");
            }

            private SideEffectResult RefuseIfUnavailable()
            {
                if (!IsAlive(Target))
                    return SideEffectResult.Refused("Control '" + NodeId + "' is no longer available.");
                if (!AcceptsInput(Target))
                    return SideEffectResult.Refused("Control '" + NodeId + "' is not interactable.");
                return null;
            }

            private SideEffectResult SetIsOn(bool requested)
            {
                Target.SetIsOn(requested);
                if (Target.IsOn.CurrentValue != requested)
                    return SideEffectResult.Failed("Control '" + NodeId + "' did not take the value.");
                return SideEffectResult.Succeeded();
            }
        }

        private sealed class SliderBinding : Binding
        {
            private readonly RefinedSlider _target;

            internal SliderBinding(SignalRouterBinder owner, string nodeId, RefinedSlider target)
                : base(owner, nodeId)
            {
                _target = target;
                Track(target.Value.Skip(1).Subscribe(_ => Refresh()));
                Track(target.IsInteractableInHierarchy.Skip(1).Subscribe(_ => Refresh()));
                Track(target.IsInputBlockedInHierarchy.Skip(1).Subscribe(_ => Refresh()));
            }

            public override NodeDescriptor CreateDescriptor()
            {
                return new NodeDescriptor(NodeId, new[] { new CapabilityDescriptor(RefinedUguiCapabilities.SetValue, new[] { new CapabilityParameter(RefinedUguiCapabilities.ValueArgument, StateFieldKind.Double) }) });
            }

            public override void WriteEntry(StringBuilder builder)
            {
                builder.Append("{\"kind\":\"slider\",\"interactable\":");
                builder.Append(FormatBool(IsAlive(_target) && AcceptsInput(_target)));
                if (IsAlive(_target))
                {
                    builder.Append(",\"value\":");
                    builder.Append(FormatNumber(_target.Value.CurrentValue));
                    builder.Append(",\"min\":");
                    builder.Append(FormatNumber(Math.Min(_target.MinValue, _target.MaxValue)));
                    builder.Append(",\"max\":");
                    builder.Append(FormatNumber(Math.Max(_target.MinValue, _target.MaxValue)));
                    if (_target.WholeNumbers)
                    {
                        builder.Append(",\"step\":1");
                    }
                }

                builder.Append('}');
            }

            public override SideEffectResult Execute(SideEffectRequest request)
            {
                if (!string.Equals(request.Capability, RefinedUguiCapabilities.SetValue, StringComparison.Ordinal))
                    return SideEffectResult.Rejected("Control '" + NodeId + "' does not support capability '" + request.Capability + "'.");
                if (!request.Arguments.TryGetValue(RefinedUguiCapabilities.ValueArgument, out var argument))
                    return SideEffectResult.Rejected("Missing required argument '" + RefinedUguiCapabilities.ValueArgument + "'.");

                double value;
                switch (argument.Kind)
                {
                    case StateFieldKind.Double:
                        value = argument.DoubleValue;
                        break;
                    case StateFieldKind.Int32:
                    case StateFieldKind.Int64:
                        value = argument.Int64Value;
                        break;
                    default:
                        return SideEffectResult.Rejected("Argument '" + RefinedUguiCapabilities.ValueArgument + "' must be a number but was " + argument.Kind + ".");
                }

                if (double.IsNaN(value) || double.IsInfinity(value))
                    return SideEffectResult.Rejected("Argument '" + RefinedUguiCapabilities.ValueArgument + "' must be a finite number.");
                if (!IsAlive(_target))
                    return SideEffectResult.Refused("Control '" + NodeId + "' is no longer available.");
                if (!AcceptsInput(_target))
                    return SideEffectResult.Refused("Control '" + NodeId + "' is not interactable.");

                _target.SetValue((float)Normalize(value));
                return SideEffectResult.Succeeded();
            }

            private double Normalize(double value)
            {
                double min = Math.Min(_target.MinValue, _target.MaxValue);
                double max = Math.Max(_target.MinValue, _target.MaxValue);
                var clamped =
                    value < min ? min
                    : value > max ? max
                    : value;
                var step = _target.WholeNumbers ? 1.0 : 0.0;
                if (step > 0)
                {
                    clamped = min + Math.Round((clamped - min) / step) * step;
                    clamped =
                        clamped < min ? min
                        : clamped > max ? max
                        : clamped;
                }

                return clamped;
            }
        }

        private sealed class ToggleGroupBinding : Binding
        {
            internal ToggleGroupBinding(SignalRouterBinder owner, string nodeId, RefinedToggleGroup target)
                : base(owner, nodeId)
            {
                Target = target;
                Track(target.SelectedToggle.Skip(1).Subscribe(_ => Refresh()));
            }

            internal RefinedToggleGroup Target { get; }

            public override NodeDescriptor CreateDescriptor()
            {
                return new NodeDescriptor(NodeId, new[] { new CapabilityDescriptor(RefinedUguiCapabilities.SetValue, new[] { new CapabilityParameter(RefinedUguiCapabilities.ValueArgument, StateFieldKind.String) }) });
            }

            public override void WriteEntry(StringBuilder builder)
            {
                builder.Append("{\"kind\":\"toggle-group\",\"interactable\":");
                builder.Append(FormatBool(IsAlive(Target)));
                builder.Append(",\"value\":");
                var selectedId = IsAlive(Target) ? SelectedOptionId() : null;
                if (selectedId == null)
                {
                    builder.Append("null");
                }
                else
                {
                    AppendJsonString(builder, selectedId);
                }

                builder.Append(",\"options\":[");
                if (IsAlive(Target))
                {
                    var options = OptionIds();
                    for (var i = 0; i < options.Count; i++)
                    {
                        if (i > 0)
                            builder.Append(',');
                        AppendJsonString(builder, options[i]);
                    }
                }

                builder.Append("]}");
            }

            public override SideEffectResult Execute(SideEffectRequest request)
            {
                if (!string.Equals(request.Capability, RefinedUguiCapabilities.SetValue, StringComparison.Ordinal))
                    return SideEffectResult.Rejected("Control '" + NodeId + "' does not support capability '" + request.Capability + "'.");
                if (!request.Arguments.TryGetValue(RefinedUguiCapabilities.ValueArgument, out var argument))
                    return SideEffectResult.Rejected("Missing required argument '" + RefinedUguiCapabilities.ValueArgument + "'.");
                if (argument.Kind != StateFieldKind.String)
                    return SideEffectResult.Rejected("Argument '" + RefinedUguiCapabilities.ValueArgument + "' must be String but was " + argument.Kind + ".");

                var optionId = argument.StringValue;
                if (string.IsNullOrEmpty(optionId))
                    return SideEffectResult.Rejected("Argument '" + RefinedUguiCapabilities.ValueArgument + "' must not be empty.");
                if (!IsAlive(Target))
                    return SideEffectResult.Refused("Control '" + NodeId + "' is no longer available.");

                RefinedToggle member = null;
                foreach (var candidate in Target.Members)
                {
                    if (string.Equals(Owner.ResolveToggleId(candidate), optionId, StringComparison.Ordinal))
                    {
                        member = candidate;
                        break;
                    }
                }

                if (member == null)
                    return SideEffectResult.Rejected("Unknown option '" + optionId + "' for toggle group '" + NodeId + "'.");
                if (!IsAlive(member))
                    return SideEffectResult.Refused("Control '" + optionId + "' is no longer available.");
                if (!AcceptsInput(member))
                    return SideEffectResult.Refused("Control '" + optionId + "' is not interactable.");

                Target.Select(member);
                return SideEffectResult.Succeeded();
            }

            private List<string> OptionIds()
            {
                var options = new List<string>();
                foreach (var member in Target.Members)
                {
                    var memberId = Owner.ResolveToggleId(member);
                    if (memberId != null)
                    {
                        options.Add(memberId);
                    }
                }

                return options;
            }

            private string SelectedOptionId()
            {
                var selected = Target.SelectedToggle.CurrentValue;
                return selected == null ? null : Owner.ResolveToggleId(selected);
            }
        }
    }
}
#endif
