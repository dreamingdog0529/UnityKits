using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace UnityKits.Debug
{
    [JsonConverter(typeof(CamelCaseEnumJsonConverter))]
    public enum DebugControlKind
    {
        Button,
        Toggle,
        Slider,
        Select,
        Input,
        Custom,
    }

    public interface IDebugInvokable
    {
        DebugControlResult Invoke();
    }

    public interface IDebugValueControl
    {
        JsonElement CaptureValue();

        DebugControlResult SetValue(JsonElement value);
    }

    // 呼び出しはメインスレッドで行われる前提とし、ロックによる同期は行わない
    public abstract class DebugControl
    {
        private readonly Func<bool>? _isInteractable;

        protected DebugControl(
            string id,
            DebugControlKind kind,
            string? label = null,
            Func<bool>? isInteractable = null
        )
        {
            if (id is null)
                throw new ArgumentNullException(nameof(id));
            if (string.IsNullOrWhiteSpace(id))
                throw new ArgumentException("Control id must not be empty or whitespace.", nameof(id));

            Id = id;
            Kind = kind;
            Label = string.IsNullOrEmpty(label) ? id : label;
            _isInteractable = isInteractable;
        }

        public string Id { get; }

        public string Label { get; }

        public DebugControlKind Kind { get; }

        public virtual bool IsInteractable => _isInteractable is null || _isInteractable();

        public virtual DebugControlSnapshot CaptureSnapshot()
        {
            var canInvoke = this is IDebugInvokable;
            var canSetValue = this is IDebugValueControl;
            JsonElement? value = this is IDebugValueControl valueControl ? valueControl.CaptureValue() : null;
            return new DebugControlSnapshot(Id, Label, Kind, IsInteractable, canInvoke, canSetValue, value);
        }

        internal DebugControlResult CreateNotInteractableResult() =>
            DebugControlResult.Fail(DebugControlError.NotInteractable, $"Control '{Id}' is not interactable.");
    }
}
