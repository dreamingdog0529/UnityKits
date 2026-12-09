using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using UnityKits.Inspector;
using UnityKits.Inspector.Editor;

namespace UnityKits.Inspector.Tests
{
    internal enum SampleShapeMode
    {
        Capsule = 0,
        Sphere = 1,
        Box = 2,
    }

    internal enum SampleLongEnum : long
    {
        Zero = 0L,
        Negative = -5L,
        Large = 5000000000L,
    }

    internal enum SampleULongEnum : ulong
    {
        Zero = 0UL,
        Normal = 42UL,
        HighBit = ulong.MaxValue,
    }

    [Serializable]
    internal sealed class SampleNestedSettings
    {
        [InspectorGroup("詳細", DefaultExpanded = true)]
        public bool Enabled = true;

        [InspectorGroup("詳細")]
        [ShowIf(nameof(Enabled))]
        public float Value = 1.5f;

        [InspectorGroup("詳細")]
        [ShowIf(nameof(HasPositiveCount))]
        public float Extra = 2.0f;

        public int Count = 1;

        private bool HasPositiveCount => Count > 0;
    }

    internal sealed class SampleInspectorTarget : ScriptableObject
    {
        public static int StaticInvokeCount;

        [InspectorGroup("形状", Foldable = true, DefaultExpanded = true)]
        [InspectorReadOnly(PlayModeOnly = true)]
        public SampleShapeMode Shape = SampleShapeMode.Capsule;

        [InspectorGroup("形状")]
        [ShowIf(nameof(Shape), SampleShapeMode.Capsule, SampleShapeMode.Sphere)]
        public float Radius = 0.5f;

        [InspectorGroup("形状")]
        [ShowIf(nameof(Shape), SampleShapeMode.Box)]
        public Vector3 BoxSize = Vector3.one;

        [InspectorGroup("基本", Foldable = false)]
        [InspectorReadOnly]
        public string LockedId = "ID-001";

        [InspectorGroup("基本")]
        public bool LightweightMode;

        [InspectorGroup("基本")]
        [HideIf(nameof(LightweightMode))]
        public bool SimulateDynamic = true;

        [InspectorGroup("サブ設定", DefaultExpanded = true)]
        public SampleNestedSettings Nested = new SampleNestedSettings();

        public int InstanceInvokeCount;

        [InspectorGroup("操作", Foldable = false)]
        [InspectorButton("既定値に戻す", Mode = InspectorButtonMode.EditModeOnly)]
        private void ResetDefaults()
        {
            Radius = 0.5f;
            BoxSize = Vector3.one;
            InstanceInvokeCount++;
        }

        [InspectorGroup("操作")]
        [InspectorButton("動的専用処理")]
        [HideIf(nameof(LightweightMode))]
        private void DynamicOnlyAction()
        {
            InstanceInvokeCount += 10;
        }

        [InspectorGroup("操作")]
        [InspectorButton("静的アクション")]
        private static void StaticAction()
        {
            StaticInvokeCount++;
        }
    }

    [CustomEditor(typeof(SampleInspectorTarget))]
    internal sealed class SampleInspectorTargetEditor : InspectorEditorBase { }

    internal class SampleConditionBaseTarget : ScriptableObject
    {
        private bool _basePrivateFlag;

        protected bool BaseProtectedProperty => _basePrivateFlag;

        public void SetBasePrivateFlag(bool value)
        {
            _basePrivateFlag = value;
        }

        private bool IsBasePrivateFlagTrue() => _basePrivateFlag;
    }

    internal sealed class SampleEdgeCaseTarget : SampleConditionBaseTarget
    {
        public static bool StaticFieldFlag;

        public string OptionalText;

        [ShowIf(nameof(OptionalText), null)]
        public int ShownWhenNull;

        [HideIf(nameof(OptionalText), null)]
        public int HiddenWhenNull;

        public bool FlagA;
        public bool FlagB;

        [ShowIf(nameof(FlagA))]
        [HideIf(nameof(FlagB))]
        public int CombinedConditionField;

        public bool MethodFlag;
        public int MethodNumber;
        public float FloatValue;
        public int IntValue;
        public double DoubleValue;

        [NonSerialized]
        public SampleLongEnum LongEnumValue;

        [NonSerialized]
        public SampleULongEnum ULongEnumValue;

        public UnityEngine.Object ObjectRef;

        private static bool StaticPropertyFlag => StaticFieldFlag;

        private static bool GetStaticMethodFlag() => StaticFieldFlag;

        private bool IsMethodFlagEnabled() => MethodFlag;

        private int GetMethodNumber() => MethodNumber;

        private bool ThrowingCondition => throw new InvalidOperationException("Condition evaluation failed");
    }

    [Serializable]
    internal sealed class SampleCollectionItem
    {
        public bool Enabled;

        [ShowIf(nameof(Enabled))]
        public int Value;
    }

    internal sealed class SampleCollectionTarget : ScriptableObject
    {
        public SampleCollectionItem[] ItemArray =
        {
            new SampleCollectionItem { Enabled = true, Value = 10 },
            new SampleCollectionItem { Enabled = false, Value = 20 },
        };

        public List<SampleCollectionItem> ItemList = new List<SampleCollectionItem>
        {
            new SampleCollectionItem { Enabled = false, Value = 30 },
            new SampleCollectionItem { Enabled = true, Value = 40 },
        };
    }

    internal class SampleBaseButtonTarget : ScriptableObject
    {
        public int BaseInvokeCount;
        public int DerivedInvokeCount;

        [InspectorGroup("")]
        public int EmptyGroupField = 1;

        [InspectorGroup("折りたたみ閉じ", Foldable = true, DefaultExpanded = false)]
        public int CollapsedGroupField = 2;

        [InspectorButton("仮想アクション")]
        protected virtual void VirtualAction()
        {
            BaseInvokeCount++;
        }

        [InspectorButton("ジェネリック除外")]
        private void GenericAction<T>()
        {
            BaseInvokeCount += 100;
        }

        [InspectorButton("引数あり除外")]
        private void ParameterizedAction(int value)
        {
            BaseInvokeCount += value;
        }
    }

    internal sealed class SampleDerivedButtonTarget : SampleBaseButtonTarget
    {
        protected override void VirtualAction()
        {
            DerivedInvokeCount++;
        }
    }

    internal sealed class SampleMultiEditTarget : ScriptableObject
    {
        public bool ShowExtra;

        [ShowIf(nameof(ShowExtra))]
        public int ExtraValue;

        public int ActionCount;

        [InspectorButton("一括実行")]
        private void RunBatch()
        {
            ActionCount++;
        }
    }

    [CustomEditor(typeof(SampleMultiEditTarget))]
    [CanEditMultipleObjects]
    internal sealed class SampleMultiEditTargetEditor : InspectorEditorBase { }

    public sealed class InspectorExtensionTests
    {
        private readonly List<UnityEngine.Object> _createdObjects = new List<UnityEngine.Object>();
        private SampleInspectorTarget _target;
        private GameObject _uiHost;
        private PanelSettings _panelSettings;
        private VisualElement _panelRoot;

        [SetUp]
        public void SetUp()
        {
            Undo.ClearAll();
            SampleInspectorTarget.StaticInvokeCount = 0;
            SampleEdgeCaseTarget.StaticFieldFlag = false;

            _target = CreateTrackedInstance<SampleInspectorTarget>();
            _panelSettings = CreateTrackedInstance<PanelSettings>();
            _uiHost = TrackObject(new GameObject("InspectorExtensionTestsHost"));
            var document = _uiHost.AddComponent<UIDocument>();
            document.panelSettings = _panelSettings;
            _panelRoot = document.rootVisualElement;
        }

        [TearDown]
        public void TearDown()
        {
            if (_panelRoot != null)
            {
                _panelRoot.Clear();
                _panelRoot = null;
            }

            for (var i = _createdObjects.Count - 1; i >= 0; i--)
            {
                var obj = _createdObjects[i];
                if (obj != null)
                {
                    UnityEngine.Object.DestroyImmediate(obj);
                }
            }

            _createdObjects.Clear();
            _target = null;
            _uiHost = null;
            _panelSettings = null;
            SampleInspectorTarget.StaticInvokeCount = 0;
            SampleEdgeCaseTarget.StaticFieldFlag = false;
            Undo.ClearAll();
        }

        private T TrackObject<T>(T obj)
            where T : UnityEngine.Object
        {
            if (obj != null)
            {
                _createdObjects.Add(obj);
            }

            return obj;
        }

        private T CreateTrackedInstance<T>()
            where T : ScriptableObject
        {
            return TrackObject(ScriptableObject.CreateInstance<T>());
        }

        private UnityEditor.Editor CreateTrackedEditor(params UnityEngine.Object[] targets)
        {
            var editor =
                targets.Length == 1
                    ? UnityEditor.Editor.CreateEditor(targets[0])
                    : UnityEditor.Editor.CreateEditor(targets);
            return TrackObject(editor);
        }

        private void ClickButton(Button button)
        {
            if (button.panel == null)
            {
                _panelRoot.Add(button);
            }

            using var evt = NavigationSubmitEvent.GetPooled();
            evt.target = button;
            button.SendEvent(evt);
        }

        private static PropertyField FindPropertyField(VisualElement root, string bindingPath)
        {
            return root.Query<PropertyField>().ToList().FirstOrDefault(f => f.bindingPath == bindingPath);
        }

        [Test]
        public void ReadOnlyAndButtonMode_EvaluateExpectedStates()
        {
            var alwaysReadOnly = new InspectorReadOnlyAttribute();
            var playModeOnlyReadOnly = new InspectorReadOnlyAttribute { PlayModeOnly = true };

            Assert.That(InspectorConditionEvaluator.IsReadOnly(alwaysReadOnly, isPlaying: false), Is.True);
            Assert.That(InspectorConditionEvaluator.IsReadOnly(alwaysReadOnly, isPlaying: true), Is.True);
            Assert.That(InspectorConditionEvaluator.IsReadOnly(playModeOnlyReadOnly, isPlaying: false), Is.False);
            Assert.That(InspectorConditionEvaluator.IsReadOnly(playModeOnlyReadOnly, isPlaying: true), Is.True);

            var alwaysBtn = new InspectorButtonAttribute("Run");
            var editOnlyBtn = new InspectorButtonAttribute("Edit") { Mode = InspectorButtonMode.EditModeOnly };
            var playOnlyBtn = new InspectorButtonAttribute("Play") { Mode = InspectorButtonMode.PlayModeOnly };

            Assert.That(InspectorConditionEvaluator.IsButtonEnabled(alwaysBtn, isPlaying: false), Is.True);
            Assert.That(InspectorConditionEvaluator.IsButtonEnabled(alwaysBtn, isPlaying: true), Is.True);
            Assert.That(InspectorConditionEvaluator.IsButtonEnabled(editOnlyBtn, isPlaying: false), Is.True);
            Assert.That(InspectorConditionEvaluator.IsButtonEnabled(editOnlyBtn, isPlaying: true), Is.False);
            Assert.That(InspectorConditionEvaluator.IsButtonEnabled(playOnlyBtn, isPlaying: false), Is.False);
            Assert.That(InspectorConditionEvaluator.IsButtonEnabled(playOnlyBtn, isPlaying: true), Is.True);
        }

        [Test]
        public void ConditionalVisibility_MatchesEnumBoolAndNestedSiblingMembers()
        {
            var radiusAttr = typeof(SampleInspectorTarget)
                .GetField(nameof(SampleInspectorTarget.Radius))
                .GetCustomAttribute<ConditionalVisibilityAttribute>();
            var boxSizeAttr = typeof(SampleInspectorTarget)
                .GetField(nameof(SampleInspectorTarget.BoxSize))
                .GetCustomAttribute<ConditionalVisibilityAttribute>();
            var dynamicAttr = typeof(SampleInspectorTarget)
                .GetField(nameof(SampleInspectorTarget.SimulateDynamic))
                .GetCustomAttribute<ConditionalVisibilityAttribute>();

            _target.Shape = SampleShapeMode.Capsule;
            _target.LightweightMode = false;
            Assert.That(InspectorConditionEvaluator.EvaluateVisibility(_target, radiusAttr), Is.True);
            Assert.That(InspectorConditionEvaluator.EvaluateVisibility(_target, boxSizeAttr), Is.False);
            Assert.That(InspectorConditionEvaluator.EvaluateVisibility(_target, dynamicAttr), Is.True);

            _target.Shape = SampleShapeMode.Box;
            _target.LightweightMode = true;
            Assert.That(InspectorConditionEvaluator.EvaluateVisibility(_target, radiusAttr), Is.False);
            Assert.That(InspectorConditionEvaluator.EvaluateVisibility(_target, boxSizeAttr), Is.True);
            Assert.That(InspectorConditionEvaluator.EvaluateVisibility(_target, dynamicAttr), Is.False);

            using var serializedObject = new SerializedObject(_target);
            var nestedValueProp = serializedObject.FindProperty("Nested.Value");
            var nestedValueAttr = typeof(SampleNestedSettings)
                .GetField(nameof(SampleNestedSettings.Value))
                .GetCustomAttribute<ConditionalVisibilityAttribute>();
            var nestedExtraProp = serializedObject.FindProperty("Nested.Extra");
            var nestedExtraAttr = typeof(SampleNestedSettings)
                .GetField(nameof(SampleNestedSettings.Extra))
                .GetCustomAttribute<ConditionalVisibilityAttribute>();

            _target.Nested.Enabled = true;
            _target.Nested.Count = 2;
            Assert.That(InspectorConditionEvaluator.EvaluateVisibility(nestedValueProp, nestedValueAttr), Is.True);
            Assert.That(InspectorConditionEvaluator.EvaluateVisibility(nestedExtraProp, nestedExtraAttr), Is.True);

            _target.Nested.Enabled = false;
            _target.Nested.Count = 0;
            Assert.That(InspectorConditionEvaluator.EvaluateVisibility(nestedValueProp, nestedValueAttr), Is.False);
            Assert.That(InspectorConditionEvaluator.EvaluateVisibility(nestedExtraProp, nestedExtraAttr), Is.False);
        }

        [Test]
        public void InspectorBuilder_BuildsFoldoutSectionBoxButtonsAndInvokesInstanceAndStaticMethods()
        {
            _target.Shape = SampleShapeMode.Capsule;
            _target.LightweightMode = false;
            _target.Radius = 99f;

            using var serializedObject = new SerializedObject(_target);
            var root = InspectorBuilder.Build(serializedObject, new UnityEngine.Object[] { _target });
            _panelRoot.Add(root);

            var foldouts = root.Query<Foldout>().ToList();
            var foldoutTitles = foldouts.Select(f => f.text).ToArray();
            Assert.That(foldoutTitles, Does.Contain("形状"));
            Assert.That(foldoutTitles, Does.Contain("サブ設定"));
            Assert.That(foldoutTitles, Does.Contain("詳細"));

            Assert.That(foldouts.First(f => f.text == "形状").value, Is.True);
            Assert.That(foldouts.First(f => f.text == "サブ設定").value, Is.True);
            Assert.That(foldouts.First(f => f.text == "詳細").value, Is.True);

            var labels = root.Query<Label>().ToList().Select(l => l.text).ToArray();
            Assert.That(labels, Does.Contain("基本"));
            Assert.That(labels, Does.Contain("操作"));

            var scriptField = FindPropertyField(root, "m_Script");
            Assert.That(scriptField, Is.Not.Null);
            Assert.That(scriptField.enabledSelf, Is.False);

            var lockedIdField = FindPropertyField(root, nameof(SampleInspectorTarget.LockedId));
            Assert.That(lockedIdField, Is.Not.Null);
            Assert.That(lockedIdField.enabledSelf, Is.False);

            var shapeField = FindPropertyField(root, nameof(SampleInspectorTarget.Shape));
            Assert.That(shapeField, Is.Not.Null);
            Assert.That(shapeField.enabledSelf, Is.True);

            var radiusField = FindPropertyField(root, nameof(SampleInspectorTarget.Radius));
            var boxSizeField = FindPropertyField(root, nameof(SampleInspectorTarget.BoxSize));
            var simulateField = FindPropertyField(root, nameof(SampleInspectorTarget.SimulateDynamic));
            Assert.That(radiusField.style.display.value, Is.EqualTo(DisplayStyle.Flex));
            Assert.That(boxSizeField.style.display.value, Is.EqualTo(DisplayStyle.None));
            Assert.That(simulateField.style.display.value, Is.EqualTo(DisplayStyle.Flex));

            var buttons = root.Query<Button>().ToList();
            var resetButton = buttons.FirstOrDefault(b => b.text == "既定値に戻す");
            var dynamicButton = buttons.FirstOrDefault(b => b.text == "動的専用処理");
            var staticButton = buttons.FirstOrDefault(b => b.text == "静的アクション");
            Assert.That(resetButton, Is.Not.Null);
            Assert.That(dynamicButton, Is.Not.Null);
            Assert.That(staticButton, Is.Not.Null);
            Assert.That(resetButton.enabledSelf, Is.True);
            Assert.That(dynamicButton.style.display.value, Is.EqualTo(DisplayStyle.Flex));

            ClickButton(resetButton);
            Assert.That(_target.Radius, Is.EqualTo(0.5f).Within(1e-4f));
            Assert.That(_target.InstanceInvokeCount, Is.EqualTo(1));

            ClickButton(dynamicButton);
            Assert.That(_target.InstanceInvokeCount, Is.EqualTo(11));

            ClickButton(staticButton);
            Assert.That(SampleInspectorTarget.StaticInvokeCount, Is.EqualTo(1));

            _target.LightweightMode = true;
            serializedObject.Update();
            ClickButton(resetButton);
            Assert.That(simulateField.style.display.value, Is.EqualTo(DisplayStyle.None));
            Assert.That(dynamicButton.style.display.value, Is.EqualTo(DisplayStyle.None));
        }

        [Test]
        public void InspectorEditorBase_CreatesVisualElementViaUnityEditor()
        {
            var editor = CreateTrackedEditor(_target);
            Assert.That(editor, Is.InstanceOf<SampleInspectorTargetEditor>());
            var root = editor.CreateInspectorGUI();
            Assert.That(root, Is.Not.Null);
            Assert.That(root.Query<Foldout>().ToList().Select(f => f.text), Does.Contain("形状"));
            Assert.That(root.Query<Button>().ToList().Select(b => b.text), Does.Contain("既定値に戻す"));
        }

        [Test]
        public void InspectorUI_CreatesFoldoutSectionBoxAndActionButton()
        {
            var groupBox = InspectorUI.CreateGroupBox();
            Assert.That(groupBox, Is.Not.Null);
            Assert.That(groupBox.style.borderTopWidth.value, Is.EqualTo(1f));
            Assert.That(groupBox.style.borderTopLeftRadius.value.value, Is.EqualTo(4f));

            var foldout = InspectorUI.CreateFoldout("テスト", defaultExpanded: false);
            Assert.That(foldout.text, Is.EqualTo("テスト"));
            Assert.That(foldout.value, Is.False);

            var section = InspectorUI.CreateSectionBox("セクション");
            Assert.That(section.Q<Label>()?.text, Is.EqualTo("セクション"));

            var editClicked = false;
            var editButton = InspectorUI.CreateActionButton("実行", InspectorButtonMode.EditModeOnly, () =>
                editClicked = true
            );
            Assert.That(editButton.text, Is.EqualTo("実行"));
            Assert.That(editButton.enabledSelf, Is.True);
            Assert.That(editClicked, Is.False);
            ClickButton(editButton);
            Assert.That(editClicked, Is.True);

            var playClicked = false;
            var playButton = InspectorUI.CreateActionButton("再生中のみ", InspectorButtonMode.PlayModeOnly, () =>
                playClicked = true
            );
            Assert.That(playButton.enabledSelf, Is.False);
            Assert.That(playClicked, Is.False);

            using var serializedObject = new SerializedObject(_target);
            var radiusProp = serializedObject.FindProperty(nameof(SampleInspectorTarget.Radius));
            var container = new VisualElement();

            var customField = InspectorUI.AddPropertyField(
                container,
                radiusProp,
                label: "カスタム半径",
                readOnlyInPlayMode: true
            );
            Assert.That(customField, Is.Not.Null);
            Assert.That(customField.label, Is.EqualTo("カスタム半径"));
            Assert.That(customField.enabledSelf, Is.True);
            Assert.That(container.childCount, Is.EqualTo(1));

            Assert.That(InspectorUI.AddPropertyField(null, radiusProp), Is.Null);
            Assert.That(InspectorUI.AddPropertyField(container, null), Is.Null);
            Assert.That(container.childCount, Is.EqualTo(1));

            var visibleElement = new VisualElement();
            InspectorUI.BindVisibility(visibleElement, serializedObject, () => true);
            Assert.That(visibleElement.style.display.value, Is.EqualTo(DisplayStyle.Flex));

            var hiddenElement = new VisualElement();
            InspectorUI.BindVisibility(hiddenElement, serializedObject, () => false);
            Assert.That(hiddenElement.style.display.value, Is.EqualTo(DisplayStyle.None));

            Assert.DoesNotThrow(() => InspectorUI.BindVisibility(null, serializedObject, () => true));
            Assert.DoesNotThrow(() => InspectorUI.BindVisibility(visibleElement, null, () => true));
            Assert.DoesNotThrow(() => InspectorUI.BindVisibility(visibleElement, serializedObject, null));
        }

        [Test]
        public void ConditionalVisibility_NullExpectedValue_EvaluatesNullEqualityForShowIfAndHideIf()
        {
            var edgeTarget = CreateTrackedInstance<SampleEdgeCaseTarget>();
            var showIfNullAttr = typeof(SampleEdgeCaseTarget)
                .GetField(nameof(SampleEdgeCaseTarget.ShownWhenNull))
                .GetCustomAttribute<ShowIfAttribute>();
            var hideIfNullAttr = typeof(SampleEdgeCaseTarget)
                .GetField(nameof(SampleEdgeCaseTarget.HiddenWhenNull))
                .GetCustomAttribute<HideIfAttribute>();

            Assert.That(showIfNullAttr.HasExpectedValues, Is.True);
            Assert.That(showIfNullAttr.ExpectedValues, Is.EqualTo(new object[] { null }));
            Assert.That(hideIfNullAttr.HasExpectedValues, Is.True);
            Assert.That(hideIfNullAttr.ExpectedValues, Is.EqualTo(new object[] { null }));

            edgeTarget.OptionalText = null;
            Assert.That(InspectorConditionEvaluator.EvaluateVisibility(edgeTarget, showIfNullAttr), Is.True);
            Assert.That(InspectorConditionEvaluator.EvaluateVisibility(edgeTarget, hideIfNullAttr), Is.False);

            edgeTarget.OptionalText = "non-null";
            Assert.That(InspectorConditionEvaluator.EvaluateVisibility(edgeTarget, showIfNullAttr), Is.False);
            Assert.That(InspectorConditionEvaluator.EvaluateVisibility(edgeTarget, hideIfNullAttr), Is.True);
        }

        [Test]
        public void ConditionalVisibility_ShowIfAndHideIfOnSameField_EvaluatesAsLogicalAndWithoutAmbiguity()
        {
            var edgeTarget = CreateTrackedInstance<SampleEdgeCaseTarget>();
            var field = typeof(SampleEdgeCaseTarget).GetField(nameof(SampleEdgeCaseTarget.CombinedConditionField));
            var attrs = field.GetCustomAttributes<ConditionalVisibilityAttribute>(inherit: true).ToArray();
            Assert.That(attrs.Length, Is.EqualTo(2));

            (bool flagA, bool flagB, bool expectedVisible)[] cases =
            {
                (true, false, true),
                (true, true, false),
                (false, false, false),
                (false, true, false),
            };

            foreach (var (flagA, flagB, expectedVisible) in cases)
            {
                edgeTarget.FlagA = flagA;
                edgeTarget.FlagB = flagB;

                using var serializedObject = new SerializedObject(edgeTarget);
                var prop = serializedObject.FindProperty(nameof(SampleEdgeCaseTarget.CombinedConditionField));
                Assert.That(InspectorConditionEvaluator.EvaluateVisibility(prop, attrs), Is.EqualTo(expectedVisible));

                var root = InspectorBuilder.Build(serializedObject, new UnityEngine.Object[] { edgeTarget });
                var combinedField = FindPropertyField(root, nameof(SampleEdgeCaseTarget.CombinedConditionField));
                Assert.That(combinedField, Is.Not.Null);
                Assert.That(
                    combinedField.style.display.value,
                    Is.EqualTo(expectedVisible ? DisplayStyle.Flex : DisplayStyle.None)
                );
            }
        }

        [Test]
        public void InspectorConditionEvaluator_HandlesMethodsStaticBaseMissingAndThrowingMembers()
        {
            var edgeTarget = CreateTrackedInstance<SampleEdgeCaseTarget>();

            // 引数なしメソッド
            edgeTarget.MethodFlag = true;
            edgeTarget.MethodNumber = 42;
            Assert.That(
                InspectorConditionEvaluator.EvaluateVisibility(edgeTarget, new ShowIfAttribute("IsMethodFlagEnabled")),
                Is.True
            );
            Assert.That(
                InspectorConditionEvaluator.EvaluateVisibility(edgeTarget, new ShowIfAttribute("GetMethodNumber", 42)),
                Is.True
            );
            edgeTarget.MethodFlag = false;
            edgeTarget.MethodNumber = 7;
            Assert.That(
                InspectorConditionEvaluator.EvaluateVisibility(edgeTarget, new ShowIfAttribute("IsMethodFlagEnabled")),
                Is.False
            );
            Assert.That(
                InspectorConditionEvaluator.EvaluateVisibility(edgeTarget, new ShowIfAttribute("GetMethodNumber", 42)),
                Is.False
            );

            // 静的メンバー（フィールド・プロパティ・メソッド）
            SampleEdgeCaseTarget.StaticFieldFlag = true;
            Assert.That(
                InspectorConditionEvaluator.EvaluateVisibility(
                    edgeTarget,
                    new ShowIfAttribute(nameof(SampleEdgeCaseTarget.StaticFieldFlag))
                ),
                Is.True
            );
            Assert.That(
                InspectorConditionEvaluator.EvaluateVisibility(edgeTarget, new ShowIfAttribute("StaticPropertyFlag")),
                Is.True
            );
            Assert.That(
                InspectorConditionEvaluator.EvaluateVisibility(edgeTarget, new ShowIfAttribute("GetStaticMethodFlag")),
                Is.True
            );
            SampleEdgeCaseTarget.StaticFieldFlag = false;
            Assert.That(
                InspectorConditionEvaluator.EvaluateVisibility(edgeTarget, new ShowIfAttribute("StaticPropertyFlag")),
                Is.False
            );
            Assert.That(
                InspectorConditionEvaluator.EvaluateVisibility(edgeTarget, new ShowIfAttribute("GetStaticMethodFlag")),
                Is.False
            );

            // 基底クラスメンバー（private フィールド・protected プロパティ・private メソッド）
            edgeTarget.SetBasePrivateFlag(true);
            Assert.That(
                InspectorConditionEvaluator.EvaluateVisibility(edgeTarget, new ShowIfAttribute("_basePrivateFlag")),
                Is.True
            );
            Assert.That(
                InspectorConditionEvaluator.EvaluateVisibility(
                    edgeTarget,
                    new ShowIfAttribute("BaseProtectedProperty")
                ),
                Is.True
            );
            Assert.That(
                InspectorConditionEvaluator.EvaluateVisibility(
                    edgeTarget,
                    new ShowIfAttribute("IsBasePrivateFlagTrue")
                ),
                Is.True
            );
            edgeTarget.SetBasePrivateFlag(false);
            Assert.That(
                InspectorConditionEvaluator.EvaluateVisibility(edgeTarget, new ShowIfAttribute("_basePrivateFlag")),
                Is.False
            );

            // 未存在メンバー名のフェイルセーフ true
            Assert.That(
                InspectorConditionEvaluator.EvaluateVisibility(edgeTarget, new ShowIfAttribute("DoesNotExist")),
                Is.True
            );
            Assert.That(
                InspectorConditionEvaluator.EvaluateVisibility(edgeTarget, new HideIfAttribute("DoesNotExist")),
                Is.True
            );

            // 例外を投げる条件プロパティ（警告ログを確認しつつ true 返却）
            LogAssert.Expect(LogType.Warning, new Regex("Failed to evaluate member 'ThrowingCondition'"));
            Assert.That(
                InspectorConditionEvaluator.EvaluateVisibility(edgeTarget, new ShowIfAttribute("ThrowingCondition")),
                Is.True
            );
        }

        [Test]
        public void InspectorConditionEvaluator_HandlesCrossNumericTypesEnumsAndDestroyedUnityObject()
        {
            var edgeTarget = CreateTrackedInstance<SampleEdgeCaseTarget>();

            // 数値型違い比較（float vs int / int vs float）
            edgeTarget.FloatValue = 3f;
            edgeTarget.IntValue = 5;
            Assert.That(
                InspectorConditionEvaluator.EvaluateVisibility(
                    edgeTarget,
                    new ShowIfAttribute(nameof(SampleEdgeCaseTarget.FloatValue), 3)
                ),
                Is.True
            );
            Assert.That(
                InspectorConditionEvaluator.EvaluateVisibility(
                    edgeTarget,
                    new ShowIfAttribute(nameof(SampleEdgeCaseTarget.FloatValue), 4)
                ),
                Is.False
            );
            Assert.That(
                InspectorConditionEvaluator.EvaluateVisibility(
                    edgeTarget,
                    new ShowIfAttribute(nameof(SampleEdgeCaseTarget.IntValue), 5f)
                ),
                Is.True
            );
            Assert.That(
                InspectorConditionEvaluator.EvaluateVisibility(
                    edgeTarget,
                    new ShowIfAttribute(nameof(SampleEdgeCaseTarget.IntValue), 5.5f)
                ),
                Is.False
            );

            // double の IsTruthy と ValuesEqual
            edgeTarget.DoubleValue = 0d;
            Assert.That(
                InspectorConditionEvaluator.EvaluateVisibility(
                    edgeTarget,
                    new ShowIfAttribute(nameof(SampleEdgeCaseTarget.DoubleValue))
                ),
                Is.False
            );
            edgeTarget.DoubleValue = 1e-9d;
            Assert.That(
                InspectorConditionEvaluator.EvaluateVisibility(
                    edgeTarget,
                    new ShowIfAttribute(nameof(SampleEdgeCaseTarget.DoubleValue))
                ),
                Is.True
            );
            edgeTarget.DoubleValue = 12.0d;
            Assert.That(
                InspectorConditionEvaluator.EvaluateVisibility(
                    edgeTarget,
                    new ShowIfAttribute(nameof(SampleEdgeCaseTarget.DoubleValue), 12)
                ),
                Is.True
            );

            // long 基底 Enum の IsTruthy と ValuesEqual
            edgeTarget.LongEnumValue = SampleLongEnum.Zero;
            Assert.That(
                InspectorConditionEvaluator.EvaluateVisibility(
                    edgeTarget,
                    new ShowIfAttribute(nameof(SampleEdgeCaseTarget.LongEnumValue))
                ),
                Is.False
            );
            edgeTarget.LongEnumValue = SampleLongEnum.Negative;
            Assert.That(
                InspectorConditionEvaluator.EvaluateVisibility(
                    edgeTarget,
                    new ShowIfAttribute(nameof(SampleEdgeCaseTarget.LongEnumValue))
                ),
                Is.True
            );
            Assert.That(
                InspectorConditionEvaluator.EvaluateVisibility(
                    edgeTarget,
                    new ShowIfAttribute(nameof(SampleEdgeCaseTarget.LongEnumValue), -5L)
                ),
                Is.True
            );
            edgeTarget.LongEnumValue = SampleLongEnum.Large;
            Assert.That(
                InspectorConditionEvaluator.EvaluateVisibility(
                    edgeTarget,
                    new ShowIfAttribute(nameof(SampleEdgeCaseTarget.LongEnumValue), SampleLongEnum.Large)
                ),
                Is.True
            );

            // ulong 基底 Enum（HighBit 含む）の IsTruthy と ValuesEqual
            edgeTarget.ULongEnumValue = SampleULongEnum.Zero;
            Assert.That(
                InspectorConditionEvaluator.EvaluateVisibility(
                    edgeTarget,
                    new ShowIfAttribute(nameof(SampleEdgeCaseTarget.ULongEnumValue))
                ),
                Is.False
            );
            edgeTarget.ULongEnumValue = SampleULongEnum.HighBit;
            Assert.That(
                InspectorConditionEvaluator.EvaluateVisibility(
                    edgeTarget,
                    new ShowIfAttribute(nameof(SampleEdgeCaseTarget.ULongEnumValue))
                ),
                Is.True
            );
            Assert.That(
                InspectorConditionEvaluator.EvaluateVisibility(
                    edgeTarget,
                    new ShowIfAttribute(nameof(SampleEdgeCaseTarget.ULongEnumValue), SampleULongEnum.HighBit)
                ),
                Is.True
            );
            Assert.That(
                InspectorConditionEvaluator.EvaluateVisibility(
                    edgeTarget,
                    new ShowIfAttribute(nameof(SampleEdgeCaseTarget.ULongEnumValue), ulong.MaxValue)
                ),
                Is.True
            );
            Assert.That(
                InspectorConditionEvaluator.EvaluateVisibility(
                    edgeTarget,
                    new ShowIfAttribute(nameof(SampleEdgeCaseTarget.ULongEnumValue), -1L)
                ),
                Is.False
            );

            // Destroy 済み UnityEngine.Object の疑似 null 比較
            var tempObject = ScriptableObject.CreateInstance<SampleInspectorTarget>();
            edgeTarget.ObjectRef = tempObject;
            Assert.That(
                InspectorConditionEvaluator.EvaluateVisibility(
                    edgeTarget,
                    new ShowIfAttribute(nameof(SampleEdgeCaseTarget.ObjectRef))
                ),
                Is.True
            );
            Assert.That(
                InspectorConditionEvaluator.EvaluateVisibility(
                    edgeTarget,
                    new ShowIfAttribute(nameof(SampleEdgeCaseTarget.ObjectRef), null)
                ),
                Is.False
            );

            UnityEngine.Object.DestroyImmediate(tempObject);
            Assert.That(
                InspectorConditionEvaluator.EvaluateVisibility(
                    edgeTarget,
                    new ShowIfAttribute(nameof(SampleEdgeCaseTarget.ObjectRef))
                ),
                Is.False
            );
            Assert.That(
                InspectorConditionEvaluator.EvaluateVisibility(
                    edgeTarget,
                    new ShowIfAttribute(nameof(SampleEdgeCaseTarget.ObjectRef), null)
                ),
                Is.True
            );
            Assert.That(
                InspectorConditionEvaluator.EvaluateVisibility(
                    edgeTarget,
                    new HideIfAttribute(nameof(SampleEdgeCaseTarget.ObjectRef), null)
                ),
                Is.False
            );
        }

        [Test]
        public void GetParentObject_ResolvesArrayAndListElementsAndReturnsNullWhenOutOfRange()
        {
            var collectionTarget = CreateTrackedInstance<SampleCollectionTarget>();
            using var serializedObject = new SerializedObject(collectionTarget);

            var arrayItem0Value = serializedObject.FindProperty("ItemArray.Array.data[0].Value");
            var arrayItem1Value = serializedObject.FindProperty("ItemArray.Array.data[1].Value");
            var listItem0Value = serializedObject.FindProperty("ItemList.Array.data[0].Value");
            var listItem1Value = serializedObject.FindProperty("ItemList.Array.data[1].Value");

            Assert.That(
                InspectorConditionEvaluator.GetParentObject(arrayItem0Value),
                Is.SameAs(collectionTarget.ItemArray[0])
            );
            Assert.That(
                InspectorConditionEvaluator.GetParentObject(arrayItem1Value),
                Is.SameAs(collectionTarget.ItemArray[1])
            );
            Assert.That(
                InspectorConditionEvaluator.GetParentObject(listItem0Value),
                Is.SameAs(collectionTarget.ItemList[0])
            );
            Assert.That(
                InspectorConditionEvaluator.GetParentObject(listItem1Value),
                Is.SameAs(collectionTarget.ItemList[1])
            );

            var valueAttr = typeof(SampleCollectionItem)
                .GetField(nameof(SampleCollectionItem.Value))
                .GetCustomAttribute<ConditionalVisibilityAttribute>();
            Assert.That(InspectorConditionEvaluator.EvaluateVisibility(arrayItem0Value, valueAttr), Is.True);
            Assert.That(InspectorConditionEvaluator.EvaluateVisibility(arrayItem1Value, valueAttr), Is.False);
            Assert.That(InspectorConditionEvaluator.EvaluateVisibility(listItem0Value, valueAttr), Is.False);
            Assert.That(InspectorConditionEvaluator.EvaluateVisibility(listItem1Value, valueAttr), Is.True);

            // 縮小後に旧インデックスのプロパティパスで参照すると範囲外として null を返す
            collectionTarget.ItemArray = Array.Empty<SampleCollectionItem>();
            collectionTarget.ItemList.Clear();
            Assert.That(InspectorConditionEvaluator.GetParentObject(arrayItem1Value), Is.Null);
            Assert.That(InspectorConditionEvaluator.GetParentObject(listItem1Value), Is.Null);
        }

        [Test]
        public void InvokeButton_SupportsMultiTargetNullToleranceUndoRollbackAndExcludesGenerics()
        {
            var targetA = CreateTrackedInstance<SampleInspectorTarget>();
            var targetB = CreateTrackedInstance<SampleInspectorTarget>();
            var destroyedTarget = ScriptableObject.CreateInstance<SampleInspectorTarget>();
            UnityEngine.Object.DestroyImmediate(destroyedTarget);

            targetA.Radius = 77f;
            targetB.Radius = 88f;

            var resetMethod = typeof(SampleInspectorTarget).GetMethod(
                "ResetDefaults",
                BindingFlags.Instance | BindingFlags.NonPublic
            );

            // マルチオブジェクト一括実行 + null / Destroy 済み要素耐性
            Undo.IncrementCurrentGroup();
            InspectorConditionEvaluator.InvokeButton(
                resetMethod,
                new UnityEngine.Object[] { null, targetA, destroyedTarget, targetB },
                "Multi Reset"
            );

            Assert.That(targetA.Radius, Is.EqualTo(0.5f).Within(1e-4f));
            Assert.That(targetB.Radius, Is.EqualTo(0.5f).Within(1e-4f));
            Assert.That(targetA.InstanceInvokeCount, Is.EqualTo(1));
            Assert.That(targetB.InstanceInvokeCount, Is.EqualTo(1));

            // Undo.PerformUndo() によるロールバック
            Undo.PerformUndo();
            Assert.That(targetA.Radius, Is.EqualTo(77f).Within(1e-4f));
            Assert.That(targetB.Radius, Is.EqualTo(88f).Within(1e-4f));
            Assert.That(targetA.InstanceInvokeCount, Is.EqualTo(0));
            Assert.That(targetB.InstanceInvokeCount, Is.EqualTo(0));

            // ジェネリックメソッド除外（オープン・クローズ両方）
            var buttonTarget = CreateTrackedInstance<SampleDerivedButtonTarget>();
            var openGeneric = typeof(SampleBaseButtonTarget).GetMethod(
                "GenericAction",
                BindingFlags.Instance | BindingFlags.NonPublic
            );
            var closedGeneric = openGeneric.MakeGenericMethod(typeof(int));

            InspectorConditionEvaluator.InvokeButton(
                openGeneric,
                new UnityEngine.Object[] { buttonTarget },
                "Open Generic"
            );
            InspectorConditionEvaluator.InvokeButton(
                closedGeneric,
                new UnityEngine.Object[] { buttonTarget },
                "Closed Generic"
            );
            Assert.That(buttonTarget.BaseInvokeCount, Is.EqualTo(0));
        }

        [Test]
        public void InspectorBuilder_DeduplicatesOverrideButtonsExcludesGenericsAndAppliesGroupFallbacks()
        {
            var derivedTarget = CreateTrackedInstance<SampleDerivedButtonTarget>();
            using var serializedObject = new SerializedObject(derivedTarget);
            var root = InspectorBuilder.Build(serializedObject, new UnityEngine.Object[] { derivedTarget });
            _panelRoot.Add(root);

            var virtualButtons = root.Query<Button>().ToList().Where(b => b.text == "仮想アクション").ToList();
            Assert.That(virtualButtons.Count, Is.EqualTo(1));

            ClickButton(virtualButtons[0]);
            Assert.That(derivedTarget.DerivedInvokeCount, Is.EqualTo(1));
            Assert.That(derivedTarget.BaseInvokeCount, Is.EqualTo(0));

            var allButtonTexts = root.Query<Button>().ToList().Select(b => b.text).ToArray();
            Assert.That(allButtonTexts, Does.Not.Contain("ジェネリック除外"));
            Assert.That(allButtonTexts, Does.Not.Contain("引数あり除外"));

            var foldouts = root.Query<Foldout>().ToList();
            var generalFoldout = foldouts.FirstOrDefault(f => f.text == "General");
            var collapsedFoldout = foldouts.FirstOrDefault(f => f.text == "折りたたみ閉じ");
            Assert.That(generalFoldout, Is.Not.Null);
            Assert.That(generalFoldout.value, Is.True);
            Assert.That(collapsedFoldout, Is.Not.Null);
            Assert.That(collapsedFoldout.value, Is.False);
        }

        [Test]
        public void InspectorEditorBase_SupportsCanEditMultipleObjectsVisibilityAndBatchButtonExecution()
        {
            var targetA = CreateTrackedInstance<SampleMultiEditTarget>();
            var targetB = CreateTrackedInstance<SampleMultiEditTarget>();
            targetA.ShowExtra = true;
            targetB.ShowExtra = false;

            var editor = CreateTrackedEditor(targetA, targetB);
            Assert.That(editor, Is.InstanceOf<SampleMultiEditTargetEditor>());

            var root = editor.CreateInspectorGUI();
            _panelRoot.Add(root);

            var extraField = FindPropertyField(root, nameof(SampleMultiEditTarget.ExtraValue));
            Assert.That(extraField, Is.Not.Null);
            Assert.That(extraField.style.display.value, Is.EqualTo(DisplayStyle.Flex));

            var batchButton = root.Query<Button>().ToList().FirstOrDefault(b => b.text == "一括実行");
            Assert.That(batchButton, Is.Not.Null);
            ClickButton(batchButton);
            Assert.That(targetA.ActionCount, Is.EqualTo(1));
            Assert.That(targetB.ActionCount, Is.EqualTo(1));

            targetA.ShowExtra = false;
            targetB.ShowExtra = false;
            editor.serializedObject.Update();
            ClickButton(batchButton);
            Assert.That(extraField.style.display.value, Is.EqualTo(DisplayStyle.None));
            Assert.That(targetA.ActionCount, Is.EqualTo(2));
            Assert.That(targetB.ActionCount, Is.EqualTo(2));
        }

        [Test]
        public void ConditionalVisibilityDrawer_CreatePropertyGUI_TogglesDisplayForShowIfAndHideIf()
        {
            var radiusAttr = typeof(SampleInspectorTarget)
                .GetField(nameof(SampleInspectorTarget.Radius))
                .GetCustomAttribute<ConditionalVisibilityAttribute>();
            var dynamicAttr = typeof(SampleInspectorTarget)
                .GetField(nameof(SampleInspectorTarget.SimulateDynamic))
                .GetCustomAttribute<ConditionalVisibilityAttribute>();

            _target.Shape = SampleShapeMode.Capsule;
            _target.LightweightMode = false;
            using (var serializedObject = new SerializedObject(_target))
            {
                var radiusProp = serializedObject.FindProperty(nameof(SampleInspectorTarget.Radius));
                var dynamicProp = serializedObject.FindProperty(nameof(SampleInspectorTarget.SimulateDynamic));

                var radiusElement = ConditionalVisibilityDrawer.CreatePropertyGUI(radiusProp, radiusAttr);
                var dynamicElement = ConditionalVisibilityDrawer.CreatePropertyGUI(dynamicProp, dynamicAttr);

                Assert.That(radiusElement.style.display.value, Is.EqualTo(DisplayStyle.Flex));
                Assert.That(dynamicElement.style.display.value, Is.EqualTo(DisplayStyle.Flex));
            }

            _target.Shape = SampleShapeMode.Box;
            _target.LightweightMode = true;
            using (var serializedObject = new SerializedObject(_target))
            {
                var radiusProp = serializedObject.FindProperty(nameof(SampleInspectorTarget.Radius));
                var dynamicProp = serializedObject.FindProperty(nameof(SampleInspectorTarget.SimulateDynamic));

                var radiusElement = ConditionalVisibilityDrawer.CreatePropertyGUI(radiusProp, radiusAttr);
                var dynamicElement = ConditionalVisibilityDrawer.CreatePropertyGUI(dynamicProp, dynamicAttr);

                Assert.That(radiusElement.style.display.value, Is.EqualTo(DisplayStyle.None));
                Assert.That(dynamicElement.style.display.value, Is.EqualTo(DisplayStyle.None));
            }
        }

        [Test]
        public void InspectorReadOnlyDrawer_CreatePropertyGUI_RespectsAlwaysAndPlayModeOnly()
        {
            using var serializedObject = new SerializedObject(_target);
            var lockedProp = serializedObject.FindProperty(nameof(SampleInspectorTarget.LockedId));
            var shapeProp = serializedObject.FindProperty(nameof(SampleInspectorTarget.Shape));

            var alwaysElement = InspectorReadOnlyDrawer.CreatePropertyGUI(lockedProp, new InspectorReadOnlyAttribute());
            Assert.That(alwaysElement.enabledSelf, Is.False);

            var playModeOnlyElement = InspectorReadOnlyDrawer.CreatePropertyGUI(
                shapeProp,
                new InspectorReadOnlyAttribute { PlayModeOnly = true }
            );
            Assert.That(playModeOnlyElement.enabledSelf, Is.True);

            var nullAttrElement = InspectorReadOnlyDrawer.CreatePropertyGUI(shapeProp, null);
            Assert.That(nullAttrElement.enabledSelf, Is.True);
        }
    }
}
