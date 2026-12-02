using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace UnityKits.DebugContracts
{
    public sealed class DebugControlDescriptor
    {
        public DebugControlDescriptor(string id, DebugControlKind kind, DebugControlOperations operations, bool interactable, JsonElement? value = null, string? label = null, DebugControlSpec? spec = null, IReadOnlyList<string>? valueKinds = null, IReadOnlyList<JsonElement>? examples = null)
        {
            if (id is null)
                throw new ArgumentNullException(nameof(id));

            Id = id;
            Kind = kind;
            Operations = operations;
            Interactable = interactable;
            Value = value;
            Label = label;
            Spec = spec;
            // 呼び出し側のリストを保持すると、構築後の変更で記述の内容が変わるためコピーする
            ValueKinds = valueKinds is null ? Array.Empty<string>() : new List<string>(valueKinds).AsReadOnly();
            Examples = examples is null ? Array.Empty<JsonElement>() : new List<JsonElement>(examples).AsReadOnly();
        }

        public string Id { get; }

        public DebugControlKind Kind { get; }

        public DebugControlOperations Operations { get; }

        public bool Interactable { get; }

        public JsonElement? Value { get; }

        public string? Label { get; }

        public DebugControlSpec? Spec { get; }

        public IReadOnlyList<string> ValueKinds { get; }

        public IReadOnlyList<JsonElement> Examples { get; }
    }

    [JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
    [JsonDerivedType(typeof(SliderSpec), "slider")]
    [JsonDerivedType(typeof(SelectSpec), "select")]
    public abstract class DebugControlSpec
    {
        protected DebugControlSpec() { }
    }

    public sealed class SliderSpec : DebugControlSpec
    {
        public SliderSpec(double min, double max, double? step = null)
        {
            DebugFiniteValue.Require(min, nameof(min));
            DebugFiniteValue.Require(max, nameof(max));
            if (min > max)
            {
                throw new ArgumentException("Min must not exceed max.", nameof(min));
            }

            if (step.HasValue)
            {
                DebugFiniteValue.Require(step.Value, nameof(step));
                if (step.Value <= 0)
                {
                    throw new ArgumentOutOfRangeException(nameof(step), step, "Step must be positive.");
                }
            }

            Min = min;
            Max = max;
            Step = step;
        }

        public double Min { get; }

        public double Max { get; }

        public double? Step { get; }
    }

    public sealed class SelectSpec : DebugControlSpec
    {
        public SelectSpec(IReadOnlyList<string> options)
        {
            if (options is null)
                throw new ArgumentNullException(nameof(options));

            // 呼び出し側のリストを保持すると、構築後の変更で検証の振る舞いが変わるためコピーする
            Options = new List<string>(options).AsReadOnly();
        }

        public IReadOnlyList<string> Options { get; }
    }

    public static class DebugControlValue
    {
        public static JsonElement Of<T>(T value) => JsonSerializer.SerializeToElement(value);
    }
}
