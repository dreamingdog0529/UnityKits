using System;
using System.Text.Json;

namespace UnityKits.Debug
{
    public abstract class DebugValueControl<T> : DebugControl, IDebugValueControl
    {
        private readonly Func<T>? _getter;
        private readonly Action<T>? _setter;

        protected DebugValueControl(
            string id,
            DebugControlKind kind,
            Func<T> getter,
            Action<T> setter,
            string? label = null,
            Func<bool>? isInteractable = null
        )
            : base(id, kind, label, isInteractable)
        {
            _getter = getter ?? throw new ArgumentNullException(nameof(getter));
            _setter = setter ?? throw new ArgumentNullException(nameof(setter));
        }

        protected DebugValueControl(
            string id,
            Func<T> getter,
            Action<T> setter,
            string? label = null,
            Func<bool>? isInteractable = null
        )
            : this(id, DebugControlKind.Custom, getter, setter, label, isInteractable) { }

        protected DebugValueControl(
            string id,
            DebugControlKind kind = DebugControlKind.Custom,
            string? label = null,
            Func<bool>? isInteractable = null
        )
            : base(id, kind, label, isInteractable) { }

        public T Value => GetValue();

        public DebugControlResult SetValue(T value)
        {
            if (!TryEvaluateInteractable(out var isInteractable, out var failure))
                return failure;
            if (!isInteractable)
                return CreateNotInteractableResult();

            return ValidateAndApply(value);
        }

        public DebugControlResult SetValue(JsonElement value)
        {
            if (!TryEvaluateInteractable(out var isInteractable, out var failure))
                return failure;
            if (!isInteractable)
                return CreateNotInteractableResult();

            if (!TryReadValue(value, out var parsed, out var error))
            {
                return DebugControlResult.Fail(DebugControlError.InvalidValue, error ?? "Invalid value.");
            }

            return ValidateAndApply(parsed);
        }

        public virtual JsonElement CaptureValue() => JsonSerializer.SerializeToElement(GetValue());

        protected virtual T GetValue()
        {
            if (_getter is not null)
                return _getter();

            throw new NotSupportedException($"Control '{Id}' must provide a getter or override GetValue.");
        }

        protected virtual void ApplyValue(T value)
        {
            if (_setter is not null)
            {
                _setter(value);
                return;
            }

            throw new NotSupportedException($"Control '{Id}' must provide a setter or override ApplyValue.");
        }

        protected virtual bool TryReadValue(JsonElement element, out T value, out string? error)
        {
            if (element.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
            {
                value = default!;
                error = $"Value must be a valid '{typeof(T).Name}'.";
                return false;
            }

            try
            {
                var deserialized = element.Deserialize<T>();
                if (deserialized is null)
                {
                    value = default!;
                    error = $"Value must be a valid '{typeof(T).Name}'.";
                    return false;
                }

                value = deserialized;
                error = null;
                return true;
            }
            catch (JsonException exception)
            {
                value = default!;
                error = exception.Message;
                return false;
            }
            catch (NotSupportedException exception)
            {
                value = default!;
                error = exception.Message;
                return false;
            }
        }

        protected virtual DebugControlResult Validate(ref T value) => DebugControlResult.Ok;

        private DebugControlResult ValidateAndApply(T value)
        {
            try
            {
                var validation = Validate(ref value);
                if (!validation.IsSuccess)
                    return validation;

                ApplyValue(value);
                return DebugControlResult.Ok;
            }
            catch (Exception exception)
            {
                return DebugControlResult.Fail(DebugControlError.OperationFailed, exception.Message, exception);
            }
        }
    }
}
