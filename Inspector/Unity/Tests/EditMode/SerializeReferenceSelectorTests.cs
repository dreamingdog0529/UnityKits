using System;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using UnityKits.Inspector;
using UnityKits.Inspector.Editor;

namespace UnityKits.Inspector.Tests
{
    [Serializable]
    public abstract class SampleBehaviorBase { }

    namespace VariantA
    {
        [Serializable]
        public sealed class DuplicateBehavior : SampleBehaviorBase
        {
            public float Speed = 5f;
            public string Label = "A";
            public int UniqueA = 10;
        }
    }

    namespace VariantB
    {
        [Serializable]
        public sealed class DuplicateBehavior : SampleBehaviorBase
        {
            public float Speed = 1f;
            public string Label = "B";
            public int UniqueB = 20;
        }
    }

    [Serializable]
    public sealed class IncompatibleFieldBehavior : SampleBehaviorBase
    {
        public float Speed = 2f;
        public int Label = 99;
    }

    public sealed class NonSerializableBehavior : SampleBehaviorBase { }

    internal sealed class SerializeReferenceHost : ScriptableObject
    {
        [SerializeReference]
        [SubclassSelector]
        public SampleBehaviorBase Behavior;
    }

    public sealed class SerializeReferenceSelectorTests
    {
        private SerializeReferenceHost _host;

        [SetUp]
        public void SetUp()
        {
            _host = ScriptableObject.CreateInstance<SerializeReferenceHost>();
        }

        [TearDown]
        public void TearDown()
        {
            if (_host != null)
            {
                UnityEngine.Object.DestroyImmediate(_host);
                _host = null;
            }
        }

        [Test]
        public void BuildCandidates_DisambiguatesDuplicateShortNames_AndExcludesInvalidTypes()
        {
            var candidates = SerializeReferenceTypeUtility.BuildCandidates(typeof(SampleBehaviorBase), allowNull: true);

            Assert.That(candidates[0].IsNullOption, Is.True);
            Assert.That(candidates[0].DisplayName, Is.EqualTo(SerializeReferenceTypeUtility.NullDisplayName));

            var variantA = candidates.FirstOrDefault(c => c.Type == typeof(VariantA.DuplicateBehavior));
            var variantB = candidates.FirstOrDefault(c => c.Type == typeof(VariantB.DuplicateBehavior));

            Assert.That(variantA, Is.Not.Null);
            Assert.That(variantB, Is.Not.Null);
            Assert.That(variantA.HasDuplicateName, Is.True);
            Assert.That(variantB.HasDuplicateName, Is.True);
            Assert.That(variantA.DisplayName, Is.Not.EqualTo(variantB.DisplayName));
            Assert.That(variantA.DisplayName, Does.Contain("VariantA"));
            Assert.That(variantB.DisplayName, Does.Contain("VariantB"));

            Assert.That(candidates.Any(c => c.Type == typeof(SampleBehaviorBase)), Is.False);
            Assert.That(candidates.Any(c => c.Type == typeof(NonSerializableBehavior)), Is.False);
        }

        [Test]
        public void FilterCandidates_MatchesByShortNameAndNamespaceTokens()
        {
            var candidates = SerializeReferenceTypeUtility.BuildCandidates(typeof(SampleBehaviorBase), allowNull: true);

            var bothDuplicates = SerializeReferenceTypeUtility.FilterCandidates(candidates, "duplicatebehavior");
            Assert.That(bothDuplicates.Count(c => c.ShortName == "DuplicateBehavior"), Is.EqualTo(2));

            var onlyB = SerializeReferenceTypeUtility.FilterCandidates(candidates, "duplicate variantb");
            Assert.That(onlyB.Count, Is.EqualTo(1));
            Assert.That(onlyB[0].Type, Is.EqualTo(typeof(VariantB.DuplicateBehavior)));
        }

        [Test]
        public void AssignType_BetweenSameNamedTypes_PreservesMatchingFieldValues()
        {
            _host.Behavior = new VariantA.DuplicateBehavior
            {
                Speed = 12.5f,
                Label = "CustomDash",
                UniqueA = 42,
            };

            using var serializedObject = new SerializedObject(_host);
            var prop = serializedObject.FindProperty(nameof(SerializeReferenceHost.Behavior));

            var changed = SerializeReferenceTypeUtility.AssignType(
                prop,
                typeof(VariantB.DuplicateBehavior),
                preserveValues: true
            );

            Assert.That(changed, Is.True);
            Assert.That(_host.Behavior, Is.InstanceOf<VariantB.DuplicateBehavior>());

            var switched = (VariantB.DuplicateBehavior)_host.Behavior;
            Assert.That(switched.Speed, Is.EqualTo(12.5f).Within(1e-4f));
            Assert.That(switched.Label, Is.EqualTo("CustomDash"));
            Assert.That(switched.UniqueB, Is.EqualTo(20));
        }

        [Test]
        public void AssignType_SameType_IsNoOpAndPreservesInstance()
        {
            var original = new VariantA.DuplicateBehavior { Speed = 9.5f, Label = "Keep" };
            _host.Behavior = original;

            using var serializedObject = new SerializedObject(_host);
            var prop = serializedObject.FindProperty(nameof(SerializeReferenceHost.Behavior));

            var changed = SerializeReferenceTypeUtility.AssignType(
                prop,
                typeof(VariantA.DuplicateBehavior),
                preserveValues: true
            );

            Assert.That(changed, Is.False);
            Assert.That(_host.Behavior, Is.SameAs(original));
            Assert.That(((VariantA.DuplicateBehavior)_host.Behavior).Speed, Is.EqualTo(9.5f).Within(1e-4f));
        }

        [Test]
        public void AssignType_WithIncompatibleFieldType_FallsBackAndPreservesCompatibleFields()
        {
            _host.Behavior = new VariantA.DuplicateBehavior { Speed = 15f, Label = "NotAnInt" };

            using var serializedObject = new SerializedObject(_host);
            var prop = serializedObject.FindProperty(nameof(SerializeReferenceHost.Behavior));

            var changed = SerializeReferenceTypeUtility.AssignType(
                prop,
                typeof(IncompatibleFieldBehavior),
                preserveValues: true
            );

            Assert.That(changed, Is.True);
            Assert.That(_host.Behavior, Is.InstanceOf<IncompatibleFieldBehavior>());
            var switched = (IncompatibleFieldBehavior)_host.Behavior;
            Assert.That(switched.Speed, Is.EqualTo(15f).Within(1e-4f));
            Assert.That(switched.Label, Is.EqualTo(99));
        }

        [Test]
        public void AssignType_Null_ClearsReference()
        {
            _host.Behavior = new VariantA.DuplicateBehavior();

            using var serializedObject = new SerializedObject(_host);
            var prop = serializedObject.FindProperty(nameof(SerializeReferenceHost.Behavior));

            var changed = SerializeReferenceTypeUtility.AssignType(prop, null, preserveValues: true);

            Assert.That(changed, Is.True);
            Assert.That(_host.Behavior, Is.Null);
        }

        [Test]
        public void SubclassSelectorDrawer_CreatesVisualElementWithDisambiguatedLabel()
        {
            _host.Behavior = new VariantA.DuplicateBehavior();

            using var serializedObject = new SerializedObject(_host);
            var prop = serializedObject.FindProperty(nameof(SerializeReferenceHost.Behavior));

            var drawer = new SubclassSelectorDrawer();
            var visualElement = drawer.CreatePropertyGUI(prop);
            var button = visualElement.Q<Button>();

            Assert.That(button, Is.Not.Null);
            Assert.That(button.text, Does.Contain("DuplicateBehavior"));
            Assert.That(button.text, Does.Contain("VariantA"));
        }

        [Test]
        public void InspectorUI_CreateSerializeReferenceElement_CreatesVisualElementWithDisambiguatedLabel()
        {
            _host.Behavior = new VariantA.DuplicateBehavior();

            using var serializedObject = new SerializedObject(_host);
            var prop = serializedObject.FindProperty(nameof(SerializeReferenceHost.Behavior));

            var visualElement = InspectorUI.CreateSerializeReferenceElement(
                prop,
                "Behavior",
                typeof(SampleBehaviorBase)
            );
            var button = visualElement.Q<Button>();

            Assert.That(button, Is.Not.Null);
            Assert.That(button.text, Does.Contain("DuplicateBehavior"));
            Assert.That(button.text, Does.Contain("VariantA"));
        }
    }
}
