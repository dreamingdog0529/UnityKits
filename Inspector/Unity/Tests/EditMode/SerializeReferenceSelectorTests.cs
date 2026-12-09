using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEditor.UIElements;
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

    public interface ISampleReferenceContract { }

    [Serializable]
    public struct SampleValueTypeContractImpl : ISampleReferenceContract
    {
        public int Value;
    }

    [Serializable]
    public sealed class SampleReferenceClassContractImpl : ISampleReferenceContract
    {
        public int Value = 1;
    }

    [Serializable]
    public abstract class DeepCopyPayloadBase { }

    [Serializable]
    public sealed class DeepCopyNestedData
    {
        public string Tag = "Initial";
        public int Count = 1;
    }

    [Serializable]
    public sealed class DeepCopySourcePayload : DeepCopyPayloadBase
    {
        public int[] Numbers = { 1, 2, 3 };
        public List<string> Tags = new() { "alpha", "beta" };
        public DeepCopyNestedData Nested = new() { Tag = "Original", Count = 7 };
        public string IncompatibleField = "TextValue";
    }

    [Serializable]
    public sealed class DeepCopyTargetPayload : DeepCopyPayloadBase
    {
        public int[] Numbers = Array.Empty<int>();
        public List<string> Tags = new();
        public DeepCopyNestedData Nested = new();
        public int IncompatibleField = 999;
    }

    [Serializable]
    public abstract class PrivateFieldCopyBase { }

    [Serializable]
    public sealed class PrivateManagedChild
    {
        public string Name = "Default";
    }

    [Serializable]
    public sealed class PrivateFieldCopySource : PrivateFieldCopyBase
    {
        [SerializeReference]
        private PrivateManagedChild _managedChild = new();

        [NonSerialized]
        public string TransientToken = "SourceDefault";

        public string IncompatibleField = "Text";

        public PrivateManagedChild ManagedChild
        {
            get => _managedChild;
            set => _managedChild = value;
        }
    }

    [Serializable]
    public sealed class PrivateFieldCopyTarget : PrivateFieldCopyBase
    {
        [SerializeReference]
        private PrivateManagedChild _managedChild = null;

        [NonSerialized]
        public string TransientToken = "TargetDefault";

        public int IncompatibleField = 42;

        public PrivateManagedChild ManagedChild => _managedChild;
    }

    [Serializable]
    public sealed class RecursiveNode
    {
        public string Name = "Root";

        [SerializeReference]
        [SubclassSelector]
        public RecursiveNode Child;
    }

    internal sealed class SerializeReferenceHost : ScriptableObject
    {
        [SerializeReference]
        [SubclassSelector]
        public SampleBehaviorBase Behavior;
    }

    internal sealed class DeepCopyHost : ScriptableObject
    {
        [SerializeReference]
        [SubclassSelector]
        public DeepCopyPayloadBase Payload;
    }

    internal sealed class PrivateFieldCopyHost : ScriptableObject
    {
        [SerializeReference]
        [SubclassSelector]
        public PrivateFieldCopyBase Payload;
    }

    internal sealed class RecursiveReferenceHost : ScriptableObject
    {
        [SerializeReference]
        [SubclassSelector]
        public RecursiveNode Root;
    }

    internal sealed class NonManagedReferenceHost : ScriptableObject
    {
        public int PlainInt = 7;
    }

    public sealed class SerializeReferenceSelectorTests
    {
        private readonly List<UnityEngine.Object> _createdObjects = new();
        private SerializeReferenceHost _host;

        [SetUp]
        public void SetUp()
        {
            Undo.ClearAll();
            _host = CreateTestObject<SerializeReferenceHost>();
        }

        [TearDown]
        public void TearDown()
        {
            Undo.ClearAll();
            for (var i = _createdObjects.Count - 1; i >= 0; i--)
            {
                var obj = _createdObjects[i];
                if (obj != null)
                {
                    UnityEngine.Object.DestroyImmediate(obj);
                }
            }

            _createdObjects.Clear();
            _host = null;
        }

        private T CreateTestObject<T>()
            where T : ScriptableObject
        {
            var instance = ScriptableObject.CreateInstance<T>();
            _createdObjects.Add(instance);
            return instance;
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

        [Test]
        public void GetAssignableTypesAndBuildCandidates_ExcludeSerializableStructs()
        {
            var assignableTypes = SerializeReferenceTypeUtility.GetAssignableTypes(typeof(ISampleReferenceContract));
            Assert.That(assignableTypes, Does.Contain(typeof(SampleReferenceClassContractImpl)));
            Assert.That(assignableTypes, Has.No.Member(typeof(SampleValueTypeContractImpl)));

            var candidates = SerializeReferenceTypeUtility.BuildCandidates(
                typeof(ISampleReferenceContract),
                allowNull: true
            );
            Assert.That(candidates.Any(c => c.Type == typeof(SampleReferenceClassContractImpl)), Is.True);
            Assert.That(candidates.Any(c => c.Type == typeof(SampleValueTypeContractImpl)), Is.False);
        }

        [Test]
        public void BuildCandidatesFromTypes_DeduplicatesRepeatedTypes_AndOmitsNullWhenDisallowed()
        {
            var input = new Type[]
            {
                typeof(VariantA.DuplicateBehavior),
                typeof(VariantA.DuplicateBehavior),
                null,
                typeof(VariantB.DuplicateBehavior),
                typeof(VariantB.DuplicateBehavior),
            };

            var candidates = SerializeReferenceTypeUtility.BuildCandidatesFromTypes(input, allowNull: false);

            Assert.That(candidates.Count, Is.EqualTo(2));
            Assert.That(candidates.Any(c => c.IsNullOption), Is.False);
            Assert.That(candidates.Count(c => c.Type == typeof(VariantA.DuplicateBehavior)), Is.EqualTo(1));
            Assert.That(candidates.Count(c => c.Type == typeof(VariantB.DuplicateBehavior)), Is.EqualTo(1));

            var singleRepeated = SerializeReferenceTypeUtility.BuildCandidatesFromTypes(
                new[] { typeof(SampleReferenceClassContractImpl), typeof(SampleReferenceClassContractImpl) },
                allowNull: false
            );
            Assert.That(singleRepeated.Count, Is.EqualTo(1));
            Assert.That(singleRepeated[0].HasDuplicateName, Is.False);
            Assert.That(singleRepeated[0].DisplayName, Is.EqualTo(nameof(SampleReferenceClassContractImpl)));
        }

        [Test]
        public void AssignType_MultiObjectEditing_AssignsIndependentInstancesAndPreservesPerTargetValues()
        {
            var hostA = CreateTestObject<SerializeReferenceHost>();
            var hostB = CreateTestObject<SerializeReferenceHost>();
            hostA.Behavior = new VariantA.DuplicateBehavior
            {
                Speed = 3.5f,
                Label = "Alpha",
                UniqueA = 1,
            };
            hostB.Behavior = new VariantA.DuplicateBehavior
            {
                Speed = 8.25f,
                Label = "Beta",
                UniqueA = 2,
            };

            using var serializedObject = new SerializedObject(new UnityEngine.Object[] { hostA, hostB });
            var prop = serializedObject.FindProperty(nameof(SerializeReferenceHost.Behavior));

            var changed = SerializeReferenceTypeUtility.AssignType(
                prop,
                typeof(VariantB.DuplicateBehavior),
                preserveValues: true
            );

            Assert.That(changed, Is.True);
            Assert.That(hostA.Behavior, Is.InstanceOf<VariantB.DuplicateBehavior>());
            Assert.That(hostB.Behavior, Is.InstanceOf<VariantB.DuplicateBehavior>());
            Assert.That(hostA.Behavior, Is.Not.SameAs(hostB.Behavior));

            var switchedA = (VariantB.DuplicateBehavior)hostA.Behavior;
            var switchedB = (VariantB.DuplicateBehavior)hostB.Behavior;
            Assert.That(switchedA.Speed, Is.EqualTo(3.5f).Within(1e-4f));
            Assert.That(switchedA.Label, Is.EqualTo("Alpha"));
            Assert.That(switchedB.Speed, Is.EqualTo(8.25f).Within(1e-4f));
            Assert.That(switchedB.Label, Is.EqualTo("Beta"));
        }

        [Test]
        public void AssignType_WithIncompatibleField_DeepCopiesCollectionsAndNestedClassIndependently()
        {
            var host = CreateTestObject<DeepCopyHost>();
            var source = new DeepCopySourcePayload
            {
                Numbers = new[] { 10, 20 },
                Tags = new List<string> { "one", "two" },
                Nested = new DeepCopyNestedData { Tag = "Before", Count = 5 },
                IncompatibleField = "TextValue",
            };
            host.Payload = source;

            using var serializedObject = new SerializedObject(host);
            var prop = serializedObject.FindProperty(nameof(DeepCopyHost.Payload));

            var changed = SerializeReferenceTypeUtility.AssignType(
                prop,
                typeof(DeepCopyTargetPayload),
                preserveValues: true
            );

            Assert.That(changed, Is.True);
            Assert.That(host.Payload, Is.InstanceOf<DeepCopyTargetPayload>());

            var target = (DeepCopyTargetPayload)host.Payload;
            Assert.That(target.Numbers, Is.EqualTo(new[] { 10, 20 }));
            Assert.That(target.Tags, Is.EqualTo(new[] { "one", "two" }));
            Assert.That(target.Nested, Is.Not.Null);
            Assert.That(target.Nested.Tag, Is.EqualTo("Before"));
            Assert.That(target.Nested.Count, Is.EqualTo(5));
            Assert.That(target.IncompatibleField, Is.EqualTo(999));

            Assert.That(target.Numbers, Is.Not.SameAs(source.Numbers));
            Assert.That(target.Tags, Is.Not.SameAs(source.Tags));
            Assert.That(target.Nested, Is.Not.SameAs(source.Nested));

            source.Numbers[0] = 999;
            source.Tags[0] = "mutated";
            source.Tags.Add("extra");
            source.Nested.Tag = "After";
            source.Nested.Count = 99;

            Assert.That(target.Numbers, Is.EqualTo(new[] { 10, 20 }));
            Assert.That(target.Tags, Is.EqualTo(new[] { "one", "two" }));
            Assert.That(target.Nested.Tag, Is.EqualTo("Before"));
            Assert.That(target.Nested.Count, Is.EqualTo(5));
        }

        [Test]
        public void AssignType_PreservesPrivateSerializeReferenceField_AndSkipsNonSerializedField()
        {
            var host = CreateTestObject<PrivateFieldCopyHost>();
            var source = new PrivateFieldCopySource
            {
                ManagedChild = new PrivateManagedChild { Name = "CarriedOver" },
                TransientToken = "ShouldNotCopy",
                IncompatibleField = "Text",
            };
            host.Payload = source;

            using var serializedObject = new SerializedObject(host);
            var prop = serializedObject.FindProperty(nameof(PrivateFieldCopyHost.Payload));

            var changed = SerializeReferenceTypeUtility.AssignType(
                prop,
                typeof(PrivateFieldCopyTarget),
                preserveValues: true
            );

            Assert.That(changed, Is.True);
            Assert.That(host.Payload, Is.InstanceOf<PrivateFieldCopyTarget>());

            var target = (PrivateFieldCopyTarget)host.Payload;
            Assert.That(target.ManagedChild, Is.Not.Null);
            Assert.That(target.ManagedChild, Is.Not.SameAs(source.ManagedChild));
            Assert.That(target.ManagedChild.Name, Is.EqualTo("CarriedOver"));
            Assert.That(target.TransientToken, Is.EqualTo("TargetDefault"));
        }

        [Test]
        public void AssignType_PreserveValuesFalse_UsesTargetDefaultValues()
        {
            _host.Behavior = new VariantA.DuplicateBehavior
            {
                Speed = 42f,
                Label = "Custom",
                UniqueA = 77,
            };

            using var serializedObject = new SerializedObject(_host);
            var prop = serializedObject.FindProperty(nameof(SerializeReferenceHost.Behavior));

            var changed = SerializeReferenceTypeUtility.AssignType(
                prop,
                typeof(VariantB.DuplicateBehavior),
                preserveValues: false
            );

            Assert.That(changed, Is.True);
            Assert.That(_host.Behavior, Is.InstanceOf<VariantB.DuplicateBehavior>());
            var switched = (VariantB.DuplicateBehavior)_host.Behavior;
            Assert.That(switched.Speed, Is.EqualTo(1f).Within(1e-4f));
            Assert.That(switched.Label, Is.EqualTo("B"));
            Assert.That(switched.UniqueB, Is.EqualTo(20));
        }

        [Test]
        public void AssignType_UndoRollback_RestoresPreviousTypeAndValues()
        {
            _host.Behavior = new VariantA.DuplicateBehavior
            {
                Speed = 7.5f,
                Label = "BeforeUndo",
                UniqueA = 77,
            };
            Undo.ClearAll();
            Undo.IncrementCurrentGroup();

            using var serializedObject = new SerializedObject(_host);
            var prop = serializedObject.FindProperty(nameof(SerializeReferenceHost.Behavior));

            var changed = SerializeReferenceTypeUtility.AssignType(
                prop,
                typeof(VariantB.DuplicateBehavior),
                preserveValues: true
            );

            Assert.That(changed, Is.True);
            Assert.That(_host.Behavior, Is.InstanceOf<VariantB.DuplicateBehavior>());

            Undo.PerformUndo();

            Assert.That(_host.Behavior, Is.InstanceOf<VariantA.DuplicateBehavior>());
            var restored = (VariantA.DuplicateBehavior)_host.Behavior;
            Assert.That(restored.Speed, Is.EqualTo(7.5f).Within(1e-4f));
            Assert.That(restored.Label, Is.EqualTo("BeforeUndo"));
            Assert.That(restored.UniqueA, Is.EqualTo(77));
        }

        [Test]
        public void AssignType_NullToNullAndNonManagedReference_ReturnFalse()
        {
            _host.Behavior = null;
            using (var serializedObject = new SerializedObject(_host))
            {
                var prop = serializedObject.FindProperty(nameof(SerializeReferenceHost.Behavior));
                var changed = SerializeReferenceTypeUtility.AssignType(prop, null, preserveValues: true);
                Assert.That(changed, Is.False);
                Assert.That(_host.Behavior, Is.Null);
            }

            var nonManagedHost = CreateTestObject<NonManagedReferenceHost>();
            using (var nonManagedSo = new SerializedObject(nonManagedHost))
            {
                var intProp = nonManagedSo.FindProperty(nameof(NonManagedReferenceHost.PlainInt));
                var changed = SerializeReferenceTypeUtility.AssignType(
                    intProp,
                    typeof(VariantA.DuplicateBehavior),
                    preserveValues: true
                );
                Assert.That(changed, Is.False);
                Assert.That(nonManagedHost.PlainInt, Is.EqualTo(7));
            }

            Assert.That(SerializeReferenceTypeUtility.AssignType(null, typeof(VariantA.DuplicateBehavior)), Is.False);
        }

        [Test]
        public void CircularSerializeReference_DrawerAndBuildChildProperties_TerminateSafelyAndShowHelpBox()
        {
            var host = CreateTestObject<RecursiveReferenceHost>();
            var node = new RecursiveNode { Name = "Self" };
            node.Child = node;
            host.Root = node;

            using var serializedObject = new SerializedObject(host);
            var rootProp = serializedObject.FindProperty(nameof(RecursiveReferenceHost.Root));
            rootProp.isExpanded = true;
            var childProp = rootProp.FindPropertyRelative(nameof(RecursiveNode.Child));
            if (childProp != null)
            {
                childProp.isExpanded = true;
            }

            serializedObject.ApplyModifiedPropertiesWithoutUndo();

            var drawerRoot = SubclassSelectorDrawer.CreatePropertyGUI(rootProp, new SubclassSelectorAttribute());
            var drawerHelpBox = drawerRoot.Q<HelpBox>();
            Assert.That(drawerHelpBox, Is.Not.Null);
            Assert.That(drawerHelpBox.messageType, Is.EqualTo(HelpBoxMessageType.Warning));
            Assert.That(drawerHelpBox.text, Is.Not.Empty);

            var directContainer = new VisualElement();
            InspectorBuilder.BuildChildProperties(rootProp, directContainer);
            var directHelpBox = directContainer.Q<HelpBox>();
            Assert.That(directHelpBox, Is.Not.Null);
            Assert.That(directHelpBox.messageType, Is.EqualTo(HelpBoxMessageType.Warning));
            Assert.That(directHelpBox.text, Is.Not.Empty);
        }

        [Test]
        public void SubclassSelectorDrawer_CreatePropertyGUI_RespectsAttributeOptionsAndNullState()
        {
            _host.Behavior = new VariantA.DuplicateBehavior();
            using (var serializedObject = new SerializedObject(_host))
            {
                var prop = serializedObject.FindProperty(nameof(SerializeReferenceHost.Behavior));
                prop.isExpanded = true;
                serializedObject.ApplyModifiedPropertiesWithoutUndo();

                var attr = new SubclassSelectorAttribute { AllowNull = false, PreserveValues = false };
                var root = SubclassSelectorDrawer.CreatePropertyGUI(prop, attr);
                var button = root.Q<Button>();
                var foldout = root.Q<Foldout>();

                Assert.That(foldout, Is.Not.Null);
                Assert.That(button, Is.Not.Null);
                Assert.That(button.text, Does.Contain("DuplicateBehavior"));
                Assert.That(button.text, Does.Contain("VariantA"));
                Assert.That(root.childCount, Is.EqualTo(2));
                Assert.That(root[1].style.display.value, Is.EqualTo(DisplayStyle.Flex));
            }

            _host.Behavior = null;
            using (var serializedObject = new SerializedObject(_host))
            {
                var prop = serializedObject.FindProperty(nameof(SerializeReferenceHost.Behavior));
                var root = SubclassSelectorDrawer.CreatePropertyGUI(prop, new SubclassSelectorAttribute());
                var button = root.Q<Button>();

                Assert.That(button, Is.Not.Null);
                Assert.That(button.text, Does.StartWith(SerializeReferenceTypeUtility.NullDisplayName));
                Assert.That(button.tooltip, Is.EqualTo(SerializeReferenceTypeUtility.NullDisplayName));
                Assert.That(root.childCount, Is.EqualTo(2));
                Assert.That(root[1].style.display.value, Is.EqualTo(DisplayStyle.None));
                Assert.That(root[1].childCount, Is.EqualTo(0));
            }
        }

        [Test]
        public void SubclassSelectorDrawer_CreatePropertyGUI_ShowsMixedValuesAndNonManagedFallback()
        {
            var hostA = CreateTestObject<SerializeReferenceHost>();
            var hostB = CreateTestObject<SerializeReferenceHost>();
            hostA.Behavior = new VariantA.DuplicateBehavior();
            hostB.Behavior = new VariantB.DuplicateBehavior();

            using (var multiSo = new SerializedObject(new UnityEngine.Object[] { hostA, hostB }))
            {
                var prop = multiSo.FindProperty(nameof(SerializeReferenceHost.Behavior));
                var root = SubclassSelectorDrawer.CreatePropertyGUI(prop, new SubclassSelectorAttribute());
                var button = root.Q<Button>();

                Assert.That(button, Is.Not.Null);
                Assert.That(button.text, Does.StartWith(SerializeReferenceTypeUtility.MixedValuesDisplayName));
                Assert.That(button.tooltip, Is.EqualTo(SerializeReferenceTypeUtility.MixedValuesDisplayName));
                Assert.That(root.childCount, Is.EqualTo(2));
                Assert.That(root[1].style.display.value, Is.EqualTo(DisplayStyle.None));
                Assert.That(root[1].childCount, Is.EqualTo(0));
            }

            var nonManagedHost = CreateTestObject<NonManagedReferenceHost>();
            using (var nonManagedSo = new SerializedObject(nonManagedHost))
            {
                var intProp = nonManagedSo.FindProperty(nameof(NonManagedReferenceHost.PlainInt));
                var fallback = SubclassSelectorDrawer.CreatePropertyGUI(intProp, new SubclassSelectorAttribute());
                Assert.That(fallback, Is.InstanceOf<PropertyField>());
            }
        }

        [Test]
        public void InspectorUI_CreateSerializeReferenceElement_SupportsNullBaseTypeCustomLabelAndStableBody()
        {
            _host.Behavior = new VariantA.DuplicateBehavior { Speed = 5f, Label = "Initial" };

            using var serializedObject = new SerializedObject(_host);
            var prop = serializedObject.FindProperty(nameof(SerializeReferenceHost.Behavior));

            var root = InspectorUI.CreateSerializeReferenceElement(prop, "カスタム動作", baseType: null);

            var titleLabel = root[0].Q<Label>();
            var button = root.Q<Button>();
            Assert.That(titleLabel, Is.Not.Null);
            Assert.That(titleLabel.text, Is.EqualTo("カスタム動作"));
            Assert.That(button, Is.Not.Null);
            Assert.That(button.text, Does.Contain("DuplicateBehavior"));
            Assert.That(button.text, Does.Contain("VariantA"));

            var bodyContainer = root[1];
            Assert.That(bodyContainer.childCount, Is.GreaterThan(0));
            var initialBodyContent = bodyContainer[0];

            var speedProp = prop.FindPropertyRelative(nameof(VariantA.DuplicateBehavior.Speed));
            Assert.That(speedProp, Is.Not.Null);
            speedProp.floatValue = 123.5f;
            serializedObject.ApplyModifiedProperties();

            root.Query<BindableElement>().ForEach(bindable => bindable.binding?.Update());

            Assert.That(((VariantA.DuplicateBehavior)_host.Behavior).Speed, Is.EqualTo(123.5f).Within(1e-4f));
            Assert.That(bodyContainer.childCount, Is.GreaterThan(0));
            Assert.That(bodyContainer[0], Is.SameAs(initialBodyContent));
        }

        [Test]
        public void SerializeReferenceSearchDropdown_GroupsMultipleCategories_AndFiresCallbackOnlyForItems()
        {
            var buildRootMethod = typeof(SerializeReferenceSearchDropdown).GetMethod(
                "BuildRoot",
                BindingFlags.Instance | BindingFlags.NonPublic
            );
            var itemSelectedMethod = typeof(SerializeReferenceSearchDropdown).GetMethod(
                "ItemSelected",
                BindingFlags.Instance | BindingFlags.NonPublic
            );
            Assert.That(buildRootMethod, Is.Not.Null);
            Assert.That(itemSelectedMethod, Is.Not.Null);

            var multiCategoryCandidates = SerializeReferenceTypeUtility.BuildCandidatesFromTypes(
                new[] { typeof(VariantA.DuplicateBehavior), typeof(VariantB.DuplicateBehavior) },
                allowNull: true
            );

            var callbackCount = 0;
            Type selectedType = typeof(object);
            var groupedDropdown = new SerializeReferenceSearchDropdown(
                new AdvancedDropdownState(),
                "Select Behavior",
                multiCategoryCandidates,
                type =>
                {
                    callbackCount++;
                    selectedType = type;
                }
            );

            var groupedRoot = (AdvancedDropdownItem)buildRootMethod.Invoke(groupedDropdown, null);
            var topChildren = groupedRoot.childList.ToList();

            var noneItem = topChildren.FirstOrDefault(c => c.name == SerializeReferenceTypeUtility.NullDisplayName);
            var folderA = topChildren.FirstOrDefault(c => c.name == typeof(VariantA.DuplicateBehavior).Namespace);
            var folderB = topChildren.FirstOrDefault(c => c.name == typeof(VariantB.DuplicateBehavior).Namespace);

            Assert.That(noneItem, Is.Not.Null);
            Assert.That(folderA, Is.Not.Null);
            Assert.That(folderB, Is.Not.Null);
            Assert.That(folderA.childList.Count, Is.EqualTo(1));
            Assert.That(folderB.childList.Count, Is.EqualTo(1));

            itemSelectedMethod.Invoke(groupedDropdown, new object[] { folderA });
            Assert.That(callbackCount, Is.EqualTo(0));

            var leafA = folderA.childList[0];
            itemSelectedMethod.Invoke(groupedDropdown, new object[] { leafA });
            Assert.That(callbackCount, Is.EqualTo(1));
            Assert.That(selectedType, Is.EqualTo(typeof(VariantA.DuplicateBehavior)));

            itemSelectedMethod.Invoke(groupedDropdown, new object[] { noneItem });
            Assert.That(callbackCount, Is.EqualTo(2));
            Assert.That(selectedType, Is.Null);
        }

        [Test]
        public void SerializeReferenceSearchDropdown_UsesFlatLayoutWhenSingleOrNoCategory()
        {
            var buildRootMethod = typeof(SerializeReferenceSearchDropdown).GetMethod(
                "BuildRoot",
                BindingFlags.Instance | BindingFlags.NonPublic
            );
            Assert.That(buildRootMethod, Is.Not.Null);

            var singleCategoryCandidates = SerializeReferenceTypeUtility.BuildCandidatesFromTypes(
                new[] { typeof(IncompatibleFieldBehavior), typeof(SampleReferenceClassContractImpl) },
                allowNull: true
            );

            var flatDropdown = new SerializeReferenceSearchDropdown(
                new AdvancedDropdownState(),
                string.Empty,
                singleCategoryCandidates,
                null
            );

            var flatRoot = (AdvancedDropdownItem)buildRootMethod.Invoke(flatDropdown, null);
            var topChildren = flatRoot.childList.ToList();

            Assert.That(flatRoot.name, Is.EqualTo("Select Type"));
            Assert.That(topChildren.Count, Is.EqualTo(3));
            Assert.That(topChildren.All(c => c.childList.Count == 0), Is.True);
            Assert.That(topChildren[0].name, Is.EqualTo(SerializeReferenceTypeUtility.NullDisplayName));
            Assert.That(topChildren.Select(c => c.name), Does.Contain(nameof(IncompatibleFieldBehavior)));
            Assert.That(topChildren.Select(c => c.name), Does.Contain(nameof(SampleReferenceClassContractImpl)));
        }
    }
}
