using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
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

    public sealed class InspectorExtensionTests
    {
        private SampleInspectorTarget _target;

        [SetUp]
        public void SetUp()
        {
            SampleInspectorTarget.StaticInvokeCount = 0;
            _target = ScriptableObject.CreateInstance<SampleInspectorTarget>();
        }

        [TearDown]
        public void TearDown()
        {
            if (_target != null)
            {
                UnityEngine.Object.DestroyImmediate(_target);
                _target = null;
            }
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
            _target.Radius = 99f;
            using var serializedObject = new SerializedObject(_target);
            var root = InspectorBuilder.Build(serializedObject, new UnityEngine.Object[] { _target });

            var foldoutTitles = root.Query<Foldout>().ToList().Select(f => f.text).ToArray();
            Assert.That(foldoutTitles, Does.Contain("形状"));
            Assert.That(foldoutTitles, Does.Contain("サブ設定"));
            Assert.That(foldoutTitles, Does.Contain("詳細"));

            var labels = root.Query<Label>().ToList().Select(l => l.text).ToArray();
            Assert.That(labels, Does.Contain("基本"));
            Assert.That(labels, Does.Contain("操作"));

            var buttons = root.Query<Button>().ToList();
            Assert.That(buttons.Select(b => b.text), Does.Contain("既定値に戻す"));
            Assert.That(buttons.Select(b => b.text), Does.Contain("動的専用処理"));
            Assert.That(buttons.Select(b => b.text), Does.Contain("静的アクション"));

            var resetMethod = typeof(SampleInspectorTarget).GetMethod(
                "ResetDefaults",
                BindingFlags.Instance | BindingFlags.NonPublic
            );
            InspectorConditionEvaluator.InvokeButton(resetMethod, new UnityEngine.Object[] { _target }, "Reset");
            Assert.That(_target.Radius, Is.EqualTo(0.5f).Within(1e-4f));
            Assert.That(_target.InstanceInvokeCount, Is.EqualTo(1));

            var staticMethod = typeof(SampleInspectorTarget).GetMethod(
                "StaticAction",
                BindingFlags.Static | BindingFlags.NonPublic
            );
            InspectorConditionEvaluator.InvokeButton(staticMethod, new UnityEngine.Object[] { _target }, "Static");
            Assert.That(SampleInspectorTarget.StaticInvokeCount, Is.EqualTo(1));
        }

        [Test]
        public void InspectorEditorBase_CreatesVisualElementViaUnityEditor()
        {
            var editor = UnityEditor.Editor.CreateEditor(_target);
            try
            {
                Assert.That(editor, Is.InstanceOf<SampleInspectorTargetEditor>());
                var root = editor.CreateInspectorGUI();
                Assert.That(root, Is.Not.Null);
                Assert.That(root.Query<Foldout>().ToList().Select(f => f.text), Does.Contain("形状"));
                Assert.That(root.Query<Button>().ToList().Select(b => b.text), Does.Contain("既定値に戻す"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(editor);
            }
        }

        [Test]
        public void InspectorUI_CreatesFoldoutSectionBoxAndActionButton()
        {
            var foldout = InspectorUI.CreateFoldout("テスト", defaultExpanded: false);
            Assert.That(foldout.text, Is.EqualTo("テスト"));
            Assert.That(foldout.value, Is.False);

            var section = InspectorUI.CreateSectionBox("セクション");
            Assert.That(section.Q<Label>()?.text, Is.EqualTo("セクション"));

            var clicked = false;
            var button = InspectorUI.CreateActionButton("実行", InspectorButtonMode.EditModeOnly, () => clicked = true);
            Assert.That(button.text, Is.EqualTo("実行"));
            Assert.That(button.enabledSelf, Is.True);
            Assert.That(clicked, Is.False);
        }
    }
}
