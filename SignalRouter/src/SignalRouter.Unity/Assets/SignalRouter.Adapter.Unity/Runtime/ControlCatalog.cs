using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Json;
using SignalRouter.AdapterSdk;
using SignalRouter.Contracts;

namespace SignalRouter.Adapter.Unity
{
    public enum ControlKind
    {
        Button,
        Slider,
        Toggle,
        Input,
        Select,
        Dialog,
        Custom,
    }

    [Flags]
    public enum ControlOperations
    {
        None = 0,

        Invoke = 1 << 0,

        SetValue = 1 << 1,

        Close = 1 << 2,
    }

    public sealed class ValueFormat
    {
        public ValueFormat(
            IReadOnlyList<FieldValueKind> kinds,
            IReadOnlyList<NamedField> constraints,
            IReadOnlyList<FieldValue> examples
        )
        {
            if (kinds == null || kinds.Count == 0)
            {
                throw new ArgumentException(
                    "A value format declares at least one accepted value kind.",
                    nameof(kinds)
                );
            }

            if (examples == null || examples.Count == 0 || examples.Count > 2)
            {
                throw new ArgumentException(
                    "A value format carries one or two example values.",
                    nameof(examples)
                );
            }

            foreach (var example in examples)
            {
                if (example.IsDefault)
                {
                    throw new ArgumentException(
                        "Example values must be present values.",
                        nameof(examples)
                    );
                }
            }

            Kinds = new List<FieldValueKind>(kinds);
            Constraints =
                constraints == null
                    ? (IReadOnlyList<NamedField>)Array.Empty<NamedField>()
                    : new List<NamedField>(constraints);
            Examples = new List<FieldValue>(examples);
        }

        public IReadOnlyList<FieldValueKind> Kinds { get; }

        public IReadOnlyList<NamedField> Constraints { get; }

        public IReadOnlyList<FieldValue> Examples { get; }

        public string ToJsonText()
        {
            var builder = new StringBuilder();
            builder.Append("{\"kinds\":[");
            for (var i = 0; i < Kinds.Count; i++)
            {
                if (i > 0)
                {
                    builder.Append(',');
                }

                builder.Append(JsonSerializer.Serialize(Kinds[i].ToString().ToLowerInvariant()));
            }

            builder.Append("],\"constraints\":{");
            for (var i = 0; i < Constraints.Count; i++)
            {
                if (i > 0)
                {
                    builder.Append(',');
                }

                builder.Append(JsonSerializer.Serialize(Constraints[i].Name));
                builder.Append(':');
                builder.Append(FieldValueJson.ToJsonText(Constraints[i].Value));
            }

            builder.Append("},\"examples\":[");
            for (var i = 0; i < Examples.Count; i++)
            {
                if (i > 0)
                {
                    builder.Append(',');
                }

                builder.Append(FieldValueJson.ToJsonText(Examples[i]));
            }

            builder.Append("]}");
            return builder.ToString();
        }
    }

    public abstract class ControlSpec
    {
        protected ControlSpec() { }

        public abstract ValueFormat DescribeValueFormat();
    }

    public sealed class SliderSpec : ControlSpec
    {
        public SliderSpec(double min, double max, double? step = null)
        {
            if (
                double.IsNaN(min)
                || double.IsInfinity(min)
                || double.IsNaN(max)
                || double.IsInfinity(max)
            )
            {
                throw new ArgumentException("Slider bounds must be finite.");
            }

            if (min > max)
            {
                throw new ArgumentException(
                    "The slider minimum must not exceed the maximum.",
                    nameof(min)
                );
            }

            if (
                step.HasValue
                && (step.Value <= 0 || double.IsNaN(step.Value) || double.IsInfinity(step.Value))
            )
            {
                throw new ArgumentException(
                    "The slider step must be a positive finite number.",
                    nameof(step)
                );
            }

            Min = min;
            Max = max;
            Step = step;
        }

        public override ValueFormat DescribeValueFormat()
        {
            var constraints = new List<NamedField>
            {
                new NamedField("min", FieldValue.Of(Min)),
                new NamedField("max", FieldValue.Of(Max)),
            };
            if (Step.HasValue)
            {
                constraints.Add(new NamedField("step", FieldValue.Of(Step.Value)));
            }

            var examples = Min.Equals(Max)
                ? new[] { FieldValue.Of(Min) }
                : new[] { FieldValue.Of(Min), FieldValue.Of(Max) };
            return new ValueFormat(
                new[] { FieldValueKind.Integer, FieldValueKind.Float },
                constraints,
                examples
            );
        }

        public double Min { get; }

        public double Max { get; }

        public double? Step { get; }

        public bool TryNormalize(FieldValue value, out FieldValue normalized, out string error)
        {
            normalized = default;
            error = null;

            double number;
            switch (value.Kind)
            {
                case FieldValueKind.Integer:
                    number = value.AsInteger;
                    break;
                case FieldValueKind.Float:
                    number = value.AsFloat;
                    break;
                default:
                    error = "Value must be a finite number.";
                    return false;
            }

            if (double.IsNaN(number) || double.IsInfinity(number))
            {
                error = "Value must be a finite number.";
                return false;
            }

            if (number < Min || number > Max)
            {
                error = string.Format(
                    CultureInfo.InvariantCulture,
                    "Value must be between {0} and {1}: {2}",
                    Min,
                    Max,
                    number
                );
                return false;
            }

            if (Step.HasValue)
            {
                var steps = Math.Round((number - Min) / Step.Value, MidpointRounding.AwayFromZero);
                number = Min + steps * Step.Value;
                if (number > Max)
                {
                    number = Max;
                }
            }

            normalized = FieldValue.Of(number);
            return true;
        }
    }

    public sealed class SelectSpec : ControlSpec
    {
        public SelectSpec(IReadOnlyList<string> options)
        {
            if (options == null || options.Count == 0)
            {
                throw new ArgumentException(
                    "A select control requires at least one option.",
                    nameof(options)
                );
            }

            var copy = new List<string>(options.Count);
            foreach (var option in options)
            {
                if (string.IsNullOrEmpty(option))
                {
                    throw new ArgumentException(
                        "Select options must be non-empty ids.",
                        nameof(options)
                    );
                }

                copy.Add(option);
            }

            Options = copy;
        }

        public override ValueFormat DescribeValueFormat()
        {
            var examples =
                Options.Count == 1
                    ? new[] { FieldValue.Of(Options[0]) }
                    : new[] { FieldValue.Of(Options[0]), FieldValue.Of(Options[1]) };
            return new ValueFormat(
                new[] { FieldValueKind.String },
                new[] { new NamedField("options", FieldValue.Of(string.Join("\n", Options))) },
                examples
            );
        }

        public IReadOnlyList<string> Options { get; }

        public bool TryValidateValue(FieldValue value, out string error)
        {
            error = null;
            if (value.Kind != FieldValueKind.String)
            {
                error = "A select value must be an option id string.";
                return false;
            }

            foreach (var option in Options)
            {
                if (string.Equals(option, value.AsString, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            error = "Value is not one of the select options: " + value.AsString;
            return false;
        }
    }

    public sealed class ControlDescriptor
    {
        public ControlDescriptor(
            string id,
            ControlKind kind,
            ControlOperations operations,
            bool interactable,
            FieldValue? value = null,
            string label = null,
            ControlSpec spec = null,
            ValueFormat valueFormat = null,
            string customRole = null,
            Sensitivity valueSensitivity = Sensitivity.Standard
        )
        {
            Key = new AuthorKey(id);
            Id = Key.Value;
            Kind = kind;
            Operations = operations;
            Interactable = interactable;
            if (value.HasValue && value.Value.IsDefault)
            {
                throw new ArgumentException("A present value must be non-default.", nameof(value));
            }

            Value = value;
            Label = label;
            Spec = ValidateSpec(kind, spec);
            ValueFormat = valueFormat ?? Spec?.DescribeValueFormat();
            ValueSensitivity = valueSensitivity;
            Role = ResolveRole(kind, customRole);
        }

        public string Id { get; }

        public AuthorKey Key { get; }

        public ControlKind Kind { get; }

        public NodeRole Role { get; }

        public ControlOperations Operations { get; }

        public bool Interactable { get; }

        public FieldValue? Value { get; }

        public string Label { get; }

        public ControlSpec Spec { get; }

        public SliderSpec Slider => Spec as SliderSpec;

        public SelectSpec Select => Spec as SelectSpec;

        public ValueFormat ValueFormat { get; }

        public Sensitivity ValueSensitivity { get; }

        private static ControlSpec ValidateSpec(ControlKind kind, ControlSpec spec)
        {
            switch (kind)
            {
                case ControlKind.Slider:
                    if (spec is SliderSpec)
                    {
                        return spec;
                    }

                    throw new ArgumentException(
                        "A slider control requires a SliderSpec.",
                        nameof(spec)
                    );
                case ControlKind.Select:
                    if (spec is SelectSpec)
                    {
                        return spec;
                    }

                    throw new ArgumentException(
                        "A select control requires a SelectSpec.",
                        nameof(spec)
                    );
                default:
                    if (spec != null)
                    {
                        throw new ArgumentException(
                            "Kind "
                                + kind
                                + " carries no spec; the spec slot holds "
                                + "kind-specific shape only.",
                            nameof(spec)
                        );
                    }

                    return null;
            }
        }

        private static NodeRole ResolveRole(ControlKind kind, string customRole)
        {
            switch (kind)
            {
                case ControlKind.Button:
                    return NodeRole.Button;
                case ControlKind.Slider:
                    return new NodeRole("slider");
                case ControlKind.Toggle:
                    return new NodeRole("toggle");
                case ControlKind.Input:
                    return NodeRole.Textbox;
                case ControlKind.Select:
                    return new NodeRole("select");
                case ControlKind.Dialog:
                    return new NodeRole("dialog");
                default:
                    if (string.IsNullOrEmpty(customRole))
                    {
                        throw new ArgumentException(
                            "A custom control requires an explicit node role.",
                            nameof(customRole)
                        );
                    }

                    return new NodeRole(customRole);
            }
        }
    }

    public interface IControl
    {
        string Id { get; }

        ControlDescriptor Describe();

        bool TryInvoke(out string error);

        bool TrySetValue(FieldValue value, out string error);

        bool TryClose(out string error);
    }

    public abstract class ControlBase : IControl
    {
        protected ControlBase(string id)
        {
            Id = new AuthorKey(id).Value;
        }

        public string Id { get; }

        public abstract ControlDescriptor Describe();

        public virtual bool TryInvoke(out string error)
        {
            error = "Control '" + Id + "' does not support invoke.";
            return false;
        }

        public virtual bool TrySetValue(FieldValue value, out string error)
        {
            error = "Control '" + Id + "' does not support set-value.";
            return false;
        }

        public virtual bool TryClose(out string error)
        {
            error = "Control '" + Id + "' does not support close.";
            return false;
        }
    }

    public class ControlCatalog : UnityNodeSourceBase, IEffectExecutor, IUnityEffectFrameHooks
    {
        private sealed class Entry
        {
            internal IControl _control;
            internal ControlDescriptor _descriptor;
            internal NodeRef _node;
            internal bool _hasNode;
            internal bool _invokeAvailable;
            internal bool _setValueAvailable;
            internal bool _closeAvailable;
        }

        private sealed class PendingOp
        {
            internal EffectPermitToken _permit;
            internal CompletionProfileRef _profile;
            internal Entry _entry;
            internal ControlOperations _operation;
            internal FieldValue _value;
        }

        private sealed class RegistrationHandle : IDisposable
        {
            private ControlCatalog _catalog;
            private readonly Entry _entry;

            internal RegistrationHandle(ControlCatalog catalog, Entry entry)
            {
                this._catalog = catalog;
                this._entry = entry;
            }

            public void Dispose()
            {
                _catalog?.Unregister(_entry);
                _catalog = null;
            }
        }

        private sealed class NodeReceiptObserver : IRegistrationObserver
        {
            private readonly ControlCatalog _catalog;
            private readonly Entry _entry;

            internal NodeReceiptObserver(ControlCatalog catalog, Entry entry)
            {
                this._catalog = catalog;
                this._entry = entry;
            }

            public void OnCompleted(RegistrationReceipt receipt)
            {
                if (receipt.Succeeded && receipt.Node.HasValue)
                {
                    _entry._node = receipt.Node.Value;
                    _entry._hasNode = true;
                    _catalog._byNode[_entry._node] = _entry;
                    _entry._invokeAvailable = Available(
                        _entry._descriptor,
                        ControlOperations.Invoke
                    );
                    _entry._setValueAvailable = Available(
                        _entry._descriptor,
                        ControlOperations.SetValue
                    );
                    _entry._closeAvailable = Available(_entry._descriptor, ControlOperations.Close);
                }
            }
        }

        private readonly ExposurePolicy _exposure;
        private readonly List<Entry> _entries = new List<Entry>();
        private readonly Dictionary<string, Entry> _byId = new Dictionary<string, Entry>(
            StringComparer.Ordinal
        );
        private readonly Dictionary<NodeRef, Entry> _byNode = new Dictionary<NodeRef, Entry>();
        private readonly List<PendingOp> _pending = new List<PendingOp>();
        private IEffectCompletionSink _sink;
        private bool _attached;

        public ControlCatalog(ValueArray<SecurityDomainId> exposureDomains)
        {
            _exposure = new ExposurePolicy(exposureDomains);
        }

        public IReadOnlyList<ControlDescriptor> Controls
        {
            get
            {
                var list = new List<ControlDescriptor>(_entries.Count);
                foreach (var entry in _entries)
                {
                    list.Add(entry._descriptor);
                }

                list.Sort((left, right) => string.CompareOrdinal(left.Id, right.Id));
                return list;
            }
        }

        public bool TryGet(string id, out IControl control)
        {
            if (_byId.TryGetValue(id, out var entry))
            {
                control = entry._control;
                return true;
            }

            control = null;
            return false;
        }

        public IDisposable Register(IControl control)
        {
            if (control == null)
            {
                throw new ArgumentNullException(nameof(control));
            }

            var descriptor = control.Describe()
                ?? throw new InvalidOperationException("A control must describe itself.");
            if (!string.Equals(descriptor.Id, control.Id, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "The descriptor id must match the control id: " + control.Id
                );
            }

            if (_byId.ContainsKey(control.Id))
            {
                throw new InvalidOperationException(
                    "A control is already registered: " + control.Id
                );
            }

            var entry = new Entry { _control = control, _descriptor = descriptor };
            _entries.Add(entry);
            _byId.Add(control.Id, entry);

            if (_attached)
            {
                Registry.Register(
                    BuildRegistration(descriptor),
                    new NodeReceiptObserver(this, entry)
                );
            }

            return new RegistrationHandle(this, entry);
        }

        public void Refresh(IControl control)
        {
            if (control == null)
            {
                throw new ArgumentNullException(nameof(control));
            }

            if (!_byId.TryGetValue(control.Id, out var entry))
            {
                throw new InvalidOperationException("The control is not registered: " + control.Id);
            }

            var descriptor = control.Describe()
                ?? throw new InvalidOperationException("A control must describe itself.");
            entry._descriptor = descriptor;
            if (!entry._hasNode)
            {
                return;
            }

            Registry.UpdateAttributes(entry._node, BuildAttributes(descriptor), observer: null);
            PublishAvailability(entry, descriptor, force: false);
        }

        protected override void RegisterBootstrap(IBootstrapRegistry bootstrap)
        {
            bootstrap.RegisterCapabilityContract(UiCapabilities.InvokeDescriptor());
            bootstrap.RegisterCapabilityContract(UiCapabilities.SetValueDescriptor());
            bootstrap.RegisterCapabilityContract(UiCapabilities.CloseDescriptor());

            foreach (var entry in _entries)
            {
                entry._node = bootstrap.RegisterNode(BuildRegistration(entry._descriptor));
                entry._hasNode = true;
                _byNode[entry._node] = entry;
                entry._invokeAvailable = Available(entry._descriptor, ControlOperations.Invoke);
                entry._setValueAvailable = Available(entry._descriptor, ControlOperations.SetValue);
                entry._closeAvailable = Available(entry._descriptor, ControlOperations.Close);
            }

            _attached = true;
            RegisterAdditionalBootstrap(bootstrap);
        }

        protected virtual void RegisterAdditionalBootstrap(IBootstrapRegistry bootstrap) { }

        public override void Detach()
        {
            base.Detach();
            _attached = false;
            _sink = null;
            _pending.Clear();
            _byNode.Clear();
            foreach (var entry in _entries)
            {
                entry._hasNode = false;
                entry._node = default;
            }
        }

        public void Attach(IEffectCompletionSink completionSink) =>
            _sink = completionSink ?? throw new ArgumentNullException(nameof(completionSink));

        public EffectAdoption Execute(EffectRequest request)
        {
            if (!_byNode.TryGetValue(request.Target, out var entry))
            {
                return EffectAdoption.Refused(new FaultCode("UnknownControlTarget"));
            }

            var contract = request.Invocation.Contract;
            if (contract.Equals(UiCapabilities.Invoke))
            {
                _pending.Add(
                    new PendingOp
                    {
                        _permit = request.Permit,
                        _profile = request.Profile,
                        _entry = entry,
                        _operation = ControlOperations.Invoke,
                    }
                );
                return EffectAdoption.Adopted;
            }

            if (contract.Equals(UiCapabilities.SetValue))
            {
                if (!UiCapabilities.TryGetSetValue(request.Payload, out var value))
                {
                    return EffectAdoption.Refused(new FaultCode("MissingValueArgument"));
                }

                _pending.Add(
                    new PendingOp
                    {
                        _permit = request.Permit,
                        _profile = request.Profile,
                        _entry = entry,
                        _operation = ControlOperations.SetValue,
                        _value = value,
                    }
                );
                return EffectAdoption.Adopted;
            }

            if (contract.Equals(UiCapabilities.Close))
            {
                _pending.Add(
                    new PendingOp
                    {
                        _permit = request.Permit,
                        _profile = request.Profile,
                        _entry = entry,
                        _operation = ControlOperations.Close,
                    }
                );
                return EffectAdoption.Adopted;
            }

            return EffectAdoption.Refused(new FaultCode("UnsupportedCapability"));
        }

        public void RequestCancel(EffectPermitToken permit)
        {
            for (var i = 0; i < _pending.Count; i++)
            {
                if (_pending[i]._permit.Equals(permit))
                {
                    _pending.RemoveAt(i);
                    ReportCancelled(permit);
                    return;
                }
            }
        }

        public virtual void OnFrameBegin() { }

        public virtual void OnPhaseCompleted(FramePhase phase)
        {
            if (phase != FramePhase.Update || _pending.Count == 0)
            {
                return;
            }

            var ready = new List<PendingOp>(_pending);
            _pending.Clear();
            foreach (var op in ready)
            {
                Apply(op);
            }
        }

        private void Apply(PendingOp op)
        {
            var control = op._entry._control;
            bool ok;
            string error;
            switch (op._operation)
            {
                case ControlOperations.Invoke:
                    ok = control.TryInvoke(out error);
                    break;
                case ControlOperations.SetValue:
                    ok = control.TrySetValue(op._value, out error);
                    break;
                default:
                    ok = control.TryClose(out error);
                    break;
            }

            if (!ok)
            {
                ReportFaulted(op._permit, new FaultCode("ControlOperationFailed"));
                return;
            }

            ReportSucceeded(op._permit, op._profile);
            Refresh(control);
        }

        private void Unregister(Entry entry)
        {
            _entries.Remove(entry);
            _byId.Remove(entry._control.Id);
            if (entry._hasNode)
            {
                _byNode.Remove(entry._node);
                if (_attached)
                {
                    Registry.Unregister(entry._node, observer: null);
                }

                entry._hasNode = false;
                entry._node = default;
            }
        }

        private void PublishAvailability(Entry entry, ControlDescriptor descriptor, bool force)
        {
            var invoke = Available(descriptor, ControlOperations.Invoke);
            if (force || invoke != entry._invokeAvailable)
            {
                entry._invokeAvailable = invoke;
                if ((descriptor.Operations & ControlOperations.Invoke) != 0)
                {
                    Registry.SetCapabilityAvailability(
                        entry._node,
                        UiCapabilities.Invoke,
                        invoke,
                        observer: null
                    );
                }
            }

            var setValue = Available(descriptor, ControlOperations.SetValue);
            if (force || setValue != entry._setValueAvailable)
            {
                entry._setValueAvailable = setValue;
                if ((descriptor.Operations & ControlOperations.SetValue) != 0)
                {
                    Registry.SetCapabilityAvailability(
                        entry._node,
                        UiCapabilities.SetValue,
                        setValue,
                        observer: null
                    );
                }
            }

            var close = Available(descriptor, ControlOperations.Close);
            if (force || close != entry._closeAvailable)
            {
                entry._closeAvailable = close;
                if ((descriptor.Operations & ControlOperations.Close) != 0)
                {
                    Registry.SetCapabilityAvailability(
                        entry._node,
                        UiCapabilities.Close,
                        close,
                        observer: null
                    );
                }
            }
        }

        private static bool Available(ControlDescriptor descriptor, ControlOperations operation) =>
            (descriptor.Operations & operation) != 0 && descriptor.Interactable;

        private NodeRegistration BuildRegistration(ControlDescriptor descriptor)
        {
            var capabilities = new List<CapabilityDeclaration>();
            if ((descriptor.Operations & ControlOperations.Invoke) != 0)
            {
                capabilities.Add(
                    new CapabilityDeclaration(
                        UiCapabilities.Invoke,
                        Available(descriptor, ControlOperations.Invoke)
                    )
                );
            }

            if ((descriptor.Operations & ControlOperations.SetValue) != 0)
            {
                capabilities.Add(
                    new CapabilityDeclaration(
                        UiCapabilities.SetValue,
                        Available(descriptor, ControlOperations.SetValue)
                    )
                );
            }

            if ((descriptor.Operations & ControlOperations.Close) != 0)
            {
                capabilities.Add(
                    new CapabilityDeclaration(
                        UiCapabilities.Close,
                        Available(descriptor, ControlOperations.Close)
                    )
                );
            }

            return new NodeRegistration(
                descriptor.Key,
                descriptor.Role,
                parent: null,
                BuildAttributes(descriptor),
                ValueArray<CapabilityDeclaration>.From(capabilities),
                _exposure
            );
        }

        private static ValueArray<NodeAttribute> BuildAttributes(ControlDescriptor descriptor)
        {
            var attributes = new List<NodeAttribute>();
            if (descriptor.Value.HasValue)
            {
                attributes.Add(
                    new NodeAttribute("value", descriptor.Value.Value, descriptor.ValueSensitivity)
                );
            }

            if (descriptor.Label != null)
            {
                attributes.Add(
                    new NodeAttribute(
                        "label",
                        FieldValue.Of(descriptor.Label),
                        Sensitivity.Standard
                    )
                );
            }

            if (descriptor.ValueFormat != null)
            {
                attributes.Add(
                    new NodeAttribute(
                        "value-format",
                        FieldValue.Of(descriptor.ValueFormat.ToJsonText()),
                        Sensitivity.Standard
                    )
                );
            }

            if (descriptor.Spec is SliderSpec slider)
            {
                attributes.Add(
                    new NodeAttribute("min", FieldValue.Of(slider.Min), Sensitivity.Standard)
                );
                attributes.Add(
                    new NodeAttribute("max", FieldValue.Of(slider.Max), Sensitivity.Standard)
                );
                if (slider.Step.HasValue)
                {
                    attributes.Add(
                        new NodeAttribute(
                            "step",
                            FieldValue.Of(slider.Step.Value),
                            Sensitivity.Standard
                        )
                    );
                }
            }

            if (descriptor.Spec is SelectSpec select)
            {
                attributes.Add(
                    new NodeAttribute(
                        "options",
                        FieldValue.Of(string.Join("\n", select.Options)),
                        Sensitivity.Standard
                    )
                );
            }

            return ValueArray<NodeAttribute>.From(attributes);
        }

        private void ReportSucceeded(EffectPermitToken permit, CompletionProfileRef profile)
        {
            _sink.ReportCompletion(
                new EffectCompletion(
                    permit,
                    EffectResolution.Succeeded(
                        new CompletionEvidence(profile, CompletionEvidenceKind.Applied, default)
                    )
                )
            );
        }

        private void ReportFaulted(EffectPermitToken permit, FaultCode code)
        {
            _sink.ReportCompletion(new EffectCompletion(permit, EffectResolution.Faulted(code)));
        }

        private void ReportCancelled(EffectPermitToken permit)
        {
            _sink.ReportCompletion(
                new EffectCompletion(
                    permit,
                    EffectResolution.Cancelled(CancellationPhase.DuringEffect, "Honored")
                )
            );
        }
    }
}
