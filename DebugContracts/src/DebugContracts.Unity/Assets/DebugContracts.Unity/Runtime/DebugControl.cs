using System;
using System.Collections.Generic;
using System.Text.Json;

namespace UnityKits.DebugContracts
{
    public enum DebugControlKind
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
    public enum DebugControlOperations
    {
        None = 0,

        Invoke = 1 << 0,

        SetValue = 1 << 1,

        Close = 1 << 2,
    }

    // 呼び出しはゲームのメインスレッドで行われる前提で、スレッドセーフ化はしない
    public interface IDebugControl : IDebugItem
    {
        DebugControlDescriptor Describe();

        DebugControlResult TryInvoke();

        DebugControlResult TrySetValue(JsonElement value);

        DebugControlResult TryClose();
    }

    public abstract class DebugControlBase : IDebugControl
    {
        protected DebugControlBase(string id)
        {
            if (id is null)
                throw new ArgumentNullException(nameof(id));

            Id = id;
        }

        public string Id { get; }

        public virtual DebugControlDescriptor Describe() => new(Id, Kind, Operations, Interactable, CaptureValue(), Label, Spec, ValueKinds, Examples);

        protected virtual DebugControlKind Kind => DebugControlKind.Custom;

        protected virtual DebugControlOperations Operations => DebugControlOperations.None;

        protected virtual bool Interactable => true;

        protected DebugControlResult NotInteractableResult() => DebugControlResult.Fail(DebugControlResult.NotInteractable, $"Control '{Id}' is not interactable.");

        protected virtual string? Label => null;

        protected virtual DebugControlSpec? Spec => null;

        protected virtual IReadOnlyList<string> ValueKinds => Array.Empty<string>();

        protected virtual IReadOnlyList<JsonElement> Examples => Array.Empty<JsonElement>();

        protected virtual JsonElement? CaptureValue() => null;

        public virtual DebugControlResult TryInvoke() => DebugControlResult.Fail(DebugControlResult.OperationNotSupported, $"Control '{Id}' does not support invoke.");

        public virtual DebugControlResult TrySetValue(JsonElement value) => DebugControlResult.Fail(DebugControlResult.OperationNotSupported, $"Control '{Id}' does not support setValue.");

        public virtual DebugControlResult TryClose() => DebugControlResult.Fail(DebugControlResult.OperationNotSupported, $"Control '{Id}' does not support close.");
    }
}
