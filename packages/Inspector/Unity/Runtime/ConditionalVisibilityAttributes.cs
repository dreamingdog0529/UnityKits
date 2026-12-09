using System;
using UnityEngine;

namespace UnityKits.Inspector
{
    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
    public abstract class ConditionalVisibilityAttribute : PropertyAttribute
    {
        protected ConditionalVisibilityAttribute(string memberName, object[] expectedValues)
        {
            MemberName = memberName ?? string.Empty;
            ExpectedValues = expectedValues;
        }

        public string MemberName { get; }

        public object[] ExpectedValues { get; }

        public bool HasExpectedValues => ExpectedValues != null && ExpectedValues.Length > 0;

        public abstract bool Invert { get; }

        // (string, object) と (string, params object[]) の併存は null 引数時に object[] 版へ解決され
        // HasExpectedValues が false になるため、2引数以上を first + params へ分離する
        protected static object[] CombineExpectedValues(object firstExpectedValue, object[] additionalExpectedValues)
        {
            if (additionalExpectedValues == null)
            {
                return new[] { firstExpectedValue, null };
            }

            var combined = new object[additionalExpectedValues.Length + 1];
            combined[0] = firstExpectedValue;
            Array.Copy(additionalExpectedValues, 0, combined, 1, additionalExpectedValues.Length);
            return combined;
        }
    }

    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
    public sealed class ShowIfAttribute : ConditionalVisibilityAttribute
    {
        public ShowIfAttribute(string memberName)
            : base(memberName, null) { }

        public ShowIfAttribute(string memberName, object expectedValue)
            : base(memberName, new[] { expectedValue }) { }

        public ShowIfAttribute(string memberName, object firstExpectedValue, params object[] additionalExpectedValues)
            : base(memberName, CombineExpectedValues(firstExpectedValue, additionalExpectedValues)) { }

        public override bool Invert => false;
    }

    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
    public sealed class HideIfAttribute : ConditionalVisibilityAttribute
    {
        public HideIfAttribute(string memberName)
            : base(memberName, null) { }

        public HideIfAttribute(string memberName, object expectedValue)
            : base(memberName, new[] { expectedValue }) { }

        public HideIfAttribute(string memberName, object firstExpectedValue, params object[] additionalExpectedValues)
            : base(memberName, CombineExpectedValues(firstExpectedValue, additionalExpectedValues)) { }

        public override bool Invert => true;
    }
}
