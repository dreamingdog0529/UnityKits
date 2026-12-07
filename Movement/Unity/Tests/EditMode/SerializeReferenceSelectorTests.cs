using System;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using UnityKits.Movement.Editor;

namespace UnityKits.Movement.Tests
{
    namespace VariantA
    {
        [Serializable]
        public sealed class DuplicateAbility : MovementAbility
        {
            public float Speed = 5f;
            public string Label = "A";
            public int UniqueA = 10;
        }
    }

    namespace VariantB
    {
        [Serializable]
        public sealed class DuplicateAbility : MovementAbility
        {
            public float Speed = 1f;
            public string Label = "B";
            public int UniqueB = 20;
        }
    }

    [Serializable]
    public sealed class IncompatibleFieldAbility : MovementAbility
    {
        public float Speed = 2f;
        public int Label = 99;
    }

    public sealed class NonSerializableAbility : MovementAbility { }

    internal sealed class SerializeReferenceHost : ScriptableObject
    {
        [SerializeReference]
        public MovementAbility Ability;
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
            var candidates = SerializeReferenceTypeUtility.BuildCandidates(typeof(MovementAbility), allowNull: true);

            Assert.That(candidates[0].IsNullOption, Is.True);
            Assert.That(candidates[0].DisplayName, Is.EqualTo(SerializeReferenceTypeUtility.NullDisplayName));

            var variantA = candidates.FirstOrDefault(c => c.Type == typeof(VariantA.DuplicateAbility));
            var variantB = candidates.FirstOrDefault(c => c.Type == typeof(VariantB.DuplicateAbility));

            Assert.That(variantA, Is.Not.Null);
            Assert.That(variantB, Is.Not.Null);
            Assert.That(variantA.HasDuplicateName, Is.True);
            Assert.That(variantB.HasDuplicateName, Is.True);
            Assert.That(variantA.DisplayName, Is.Not.EqualTo(variantB.DisplayName));
            Assert.That(variantA.DisplayName, Does.Contain("VariantA"));
            Assert.That(variantB.DisplayName, Does.Contain("VariantB"));

            Assert.That(candidates.Any(c => c.Type == typeof(MovementAbility)), Is.False);
            Assert.That(candidates.Any(c => c.Type == typeof(NonSerializableAbility)), Is.False);
        }

        [Test]
        public void FilterCandidates_MatchesByShortNameAndNamespaceTokens()
        {
            var candidates = SerializeReferenceTypeUtility.BuildCandidates(typeof(MovementAbility), allowNull: true);

            var bothDuplicates = SerializeReferenceTypeUtility.FilterCandidates(candidates, "duplicateability");
            Assert.That(bothDuplicates.Count(c => c.ShortName == "DuplicateAbility"), Is.EqualTo(2));

            var onlyB = SerializeReferenceTypeUtility.FilterCandidates(candidates, "duplicate variantb");
            Assert.That(onlyB.Count, Is.EqualTo(1));
            Assert.That(onlyB[0].Type, Is.EqualTo(typeof(VariantB.DuplicateAbility)));
        }

        [Test]
        public void AssignType_BetweenSameNamedTypes_PreservesMatchingFieldValues()
        {
            _host.Ability = new VariantA.DuplicateAbility
            {
                Speed = 12.5f,
                Label = "CustomDash",
                UniqueA = 42,
            };

            using var serializedObject = new SerializedObject(_host);
            var prop = serializedObject.FindProperty(nameof(SerializeReferenceHost.Ability));

            var changed = SerializeReferenceTypeUtility.AssignType(
                prop,
                typeof(VariantB.DuplicateAbility),
                preserveValues: true
            );

            Assert.That(changed, Is.True);
            Assert.That(_host.Ability, Is.InstanceOf<VariantB.DuplicateAbility>());

            var switched = (VariantB.DuplicateAbility)_host.Ability;
            Assert.That(switched.Speed, Is.EqualTo(12.5f).Within(1e-4f));
            Assert.That(switched.Label, Is.EqualTo("CustomDash"));
            Assert.That(switched.UniqueB, Is.EqualTo(20));
        }

        [Test]
        public void AssignType_SameType_IsNoOpAndPreservesInstance()
        {
            var original = new VariantA.DuplicateAbility { Speed = 9.5f, Label = "Keep" };
            _host.Ability = original;

            using var serializedObject = new SerializedObject(_host);
            var prop = serializedObject.FindProperty(nameof(SerializeReferenceHost.Ability));

            var changed = SerializeReferenceTypeUtility.AssignType(
                prop,
                typeof(VariantA.DuplicateAbility),
                preserveValues: true
            );

            Assert.That(changed, Is.False);
            Assert.That(_host.Ability, Is.SameAs(original));
            Assert.That(((VariantA.DuplicateAbility)_host.Ability).Speed, Is.EqualTo(9.5f).Within(1e-4f));
        }

        [Test]
        public void AssignType_WithIncompatibleFieldType_FallsBackAndPreservesCompatibleFields()
        {
            _host.Ability = new VariantA.DuplicateAbility { Speed = 15f, Label = "NotAnInt" };

            using var serializedObject = new SerializedObject(_host);
            var prop = serializedObject.FindProperty(nameof(SerializeReferenceHost.Ability));

            var changed = SerializeReferenceTypeUtility.AssignType(
                prop,
                typeof(IncompatibleFieldAbility),
                preserveValues: true
            );

            Assert.That(changed, Is.True);
            Assert.That(_host.Ability, Is.InstanceOf<IncompatibleFieldAbility>());
            var switched = (IncompatibleFieldAbility)_host.Ability;
            Assert.That(switched.Speed, Is.EqualTo(15f).Within(1e-4f));
            Assert.That(switched.Label, Is.EqualTo(99));
        }

        [Test]
        public void AssignType_Null_ClearsReference()
        {
            _host.Ability = new VariantA.DuplicateAbility();

            using var serializedObject = new SerializedObject(_host);
            var prop = serializedObject.FindProperty(nameof(SerializeReferenceHost.Ability));

            var changed = SerializeReferenceTypeUtility.AssignType(prop, null, preserveValues: true);

            Assert.That(changed, Is.True);
            Assert.That(_host.Ability, Is.Null);
        }

        [Test]
        public void CreateSerializeReferenceElement_CreatesVisualElementWithDisambiguatedLabel()
        {
            _host.Ability = new VariantA.DuplicateAbility();

            using var serializedObject = new SerializedObject(_host);
            var prop = serializedObject.FindProperty(nameof(SerializeReferenceHost.Ability));

            var visualElement = MovementEditorUI.CreateSerializeReferenceElement(
                prop,
                "Ability",
                typeof(MovementAbility)
            );
            var button = visualElement.Q<Button>();

            Assert.That(button, Is.Not.Null);
            Assert.That(button.text, Does.Contain("DuplicateAbility"));
            Assert.That(button.text, Does.Contain("VariantA"));
        }
    }
}
