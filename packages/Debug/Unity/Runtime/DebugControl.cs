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
            Label = string.IsNullOrWhiteSpace(label) ? id : label;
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
            TryCaptureState(out var isInteractable, out var value, out var error);
            return new DebugControlSnapshot(
                Id,
                Label,
                Kind,
                isInteractable,
                canInvoke,
                canSetValue,
                value,
                error: error
            );
        }

        internal DebugControlResult CreateNotInteractableResult() =>
            DebugControlResult.Fail(DebugControlError.NotInteractable, $"Control '{Id}' is not interactable.");

        internal bool TryEvaluateInteractable(out bool isInteractable, out DebugControlResult failure)
        {
            try
            {
                isInteractable = IsInteractable;
                failure = DebugControlResult.Ok;
                return true;
            }
            catch (Exception exception)
            {
                isInteractable = false;
                failure = DebugControlResult.Fail(DebugControlError.OperationFailed, exception.Message, exception);
                return false;
            }
        }

        internal void TryCaptureState(out bool isInteractable, out JsonElement? value, out string? error)
        {
            error = null;
            try
            {
                isInteractable = IsInteractable;
            }
            catch (Exception exception)
            {
                isInteractable = false;
                error = exception.Message;
            }

            if (this is IDebugValueControl valueControl)
            {
                try
                {
                    value = valueControl.CaptureValue();
                }
                catch (Exception exception)
                {
                    value = null;
                    error ??= exception.Message;
                }
            }
            else
            {
                value = null;
            }
        }
    }
}
