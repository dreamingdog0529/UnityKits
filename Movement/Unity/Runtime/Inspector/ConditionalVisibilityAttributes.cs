using System;
using UnityEngine;

namespace UnityKits.Movement.Inspector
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
    }

    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
    public sealed class ShowIfAttribute : ConditionalVisibilityAttribute
    {
        public ShowIfAttribute(string memberName)
            : base(memberName, null) { }

        public ShowIfAttribute(string memberName, object expectedValue)
            : base(memberName, new[] { expectedValue }) { }

        public ShowIfAttribute(string memberName, params object[] expectedValues)
            : base(memberName, expectedValues) { }

        public override bool Invert => false;
    }

    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
    public sealed class HideIfAttribute : ConditionalVisibilityAttribute
    {
        public HideIfAttribute(string memberName)
            : base(memberName, null) { }

        public HideIfAttribute(string memberName, object expectedValue)
            : base(memberName, new[] { expectedValue }) { }

        public HideIfAttribute(string memberName, params object[] expectedValues)
            : base(memberName, expectedValues) { }

        public override bool Invert => true;
    }
}
