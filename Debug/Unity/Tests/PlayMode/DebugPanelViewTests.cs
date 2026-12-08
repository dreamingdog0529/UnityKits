using System;
using System.Collections;
using System.Text.Json;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace UnityKits.Debug.UI.Tests
{
    public sealed class DebugPanelViewTests
    {
        [UnityTest]
        public IEnumerator Show_DisplaysSectionsAndControls_AndWidgetsReachControls()
        {
            var invocations = 0;
            var toggleValue = false;
            var sliderValue = 2.0;
            var selectValue = "a";
            var inputValue = "initial";

            var registry = new DebugControlRegistry();
            using var buttonReg = registry.Register(new DebugButton("test.button", () => invocations++));
            using var toggleReg = registry.Register(
                new DebugToggle("test.toggle", () => toggleValue, v => toggleValue = v)
            );
            using var sliderReg = registry.Register(
                new DebugSlider("test.slider", 0, 10, () => sliderValue, v => sliderValue = v)
            );
            using var selectReg = registry.Register(
                new DebugSelect("test.select", new[] { "a", "b" }, () => selectValue, v => selectValue = v)
            );
            using var inputReg = registry.Register(new DebugInput("test.input", () => inputValue, v => inputValue = v));

            var model = new DebugPanelModel(
                new IDebugSection[] { new StubSection("sample", new SampleState { Message = "パネル表示" }) },
                registry
            );

            var gameObject = new GameObject("DebugPanelViewTests", typeof(DebugPanelView));
            PanelSettings? ownedSettings = null;
            try
            {
                var view = gameObject.GetComponent<DebugPanelView>();
                Assert.That(view.SortingOrder, Is.EqualTo(DebugPanelView.DefaultSortingOrder));
                view.SortingOrder = 3000;
                view.Initialize(model);
                ownedSettings = view.ActivePanelSettings;
                Assert.That(view.IsVisible, Is.False);
                Assert.That(view.OwnsPanelSettings, Is.True);
                Assert.That(ownedSettings, Is.Not.Null);
                Assert.That(ownedSettings!.sortingOrder, Is.EqualTo(3000));

                view.SortingOrder = 2500;
                Assert.That(ownedSettings.sortingOrder, Is.EqualTo(2500));

                view.Show();
                yield return null;

                Assert.That(view.IsVisible, Is.True);
                Assert.That(view.DisplayedSectionText, Does.Contain("パネル表示"));
                Assert.That(view.DisplayedControlCount, Is.EqualTo(5));

                var root = view.RootVisualElement!;
                SendSubmit(root.Q<VisualElement>("Control_test.button").Q<Button>());
                Assert.That(invocations, Is.EqualTo(1));

                yield return null;

                root.Q<VisualElement>("Control_test.toggle").Q<Toggle>().value = true;
                Assert.That(toggleValue, Is.True);

                yield return null;

                root.Q<VisualElement>("Control_test.slider").Q<Slider>().value = 7f;
                Assert.That(sliderValue, Is.EqualTo(7.0));

                SendSubmit(root.Q<VisualElement>("Control_test.select").Q<Button>());
                Assert.That(selectValue, Is.EqualTo("b"));

                yield return null;

                root.Q<VisualElement>("Control_test.input").Q<TextField>().value = "updated";
                Assert.That(inputValue, Is.EqualTo("updated"));

                view.Toggle();
                Assert.That(view.IsVisible, Is.False);
            }
            finally
            {
                UnityEngine.Object.Destroy(gameObject);
            }

            yield return null;
            Assert.That(ownedSettings == null, Is.True);
        }

        [UnityTest]
        public IEnumerator Show_ErrorSectionAndFailedControl_DisplayErrorState()
        {
            var registry = new DebugControlRegistry();
            using var failingReg = registry.Register(
                new DebugButton("fail.btn", () => throw new InvalidOperationException("control error"))
            );
            var model = new DebugPanelModel(
                new IDebugSection[] { new ThrowingSection("broken", "section error") },
                registry
            );

            var gameObject = new GameObject("DebugPanelViewErrorTests", typeof(DebugPanelView));
            try
            {
                var view = gameObject.GetComponent<DebugPanelView>();
                view.Initialize(model);
                view.Show();
                yield return null;

                Assert.That(view.DisplayedSectionText, Does.Contain("section error"));
                Assert.That(view.DisplayedSectionTextColor, Is.EqualTo(DebugPanelUiFactory.ErrorTextColor));

                var root = view.RootVisualElement!;
                SendSubmit(root.Q<VisualElement>("Control_fail.btn").Q<Button>());

                Assert.That(view.DisplayedStatusText, Does.Contain("control error"));
            }
            finally
            {
                UnityEngine.Object.Destroy(gameObject);
            }
        }

        [UnityTest]
        public IEnumerator Show_CustomControl_RendersJsonFallbackAndInvokeButton()
        {
            var custom = new CustomTestControl("custom.combo");
            var registry = new DebugControlRegistry();
            using var reg = registry.Register(custom);
            var model = new DebugPanelModel(Array.Empty<IDebugSection>(), registry);

            var gameObject = new GameObject("DebugPanelViewCustomTests", typeof(DebugPanelView));
            try
            {
                var view = gameObject.GetComponent<DebugPanelView>();
                view.Initialize(model, options: null);
                view.Show();
                yield return null;

                var root = view.RootVisualElement!;
                SendSubmit(root.Q<VisualElement>("Control_custom.combo").Q<Button>());
                Assert.That(custom.Invocations, Is.EqualTo(1));

                yield return null;

                root.Q<VisualElement>("Control_custom.combo").Q<TextField>().value = "42";
                Assert.That(custom.Value, Is.EqualTo(42));

                yield return null;

                root.Q<VisualElement>("Control_custom.combo").Q<TextField>().value = "{invalid";
                Assert.That(view.DisplayedStatusText, Is.Not.Empty);
                Assert.That(custom.Value, Is.EqualTo(42));
            }
            finally
            {
                UnityEngine.Object.Destroy(gameObject);
            }
        }

        [UnityTest]
        public IEnumerator Initialize_WithExternalPanelSettings_DoesNotDestroyExternalAssetOnDestroy()
        {
            var registry = new DebugControlRegistry();
            var model = new DebugPanelModel(Array.Empty<IDebugSection>(), registry);

            var externalSettings = ScriptableObject.CreateInstance<PanelSettings>();
            var gameObject = new GameObject("DebugPanelViewExternalPanelTests", typeof(DebugPanelView));
            try
            {
                var view = gameObject.GetComponent<DebugPanelView>();
                view.Initialize(
                    model,
                    new DebugPanelViewOptions { PanelSettings = externalSettings, SortingOrder = 2345 }
                );
                Assert.That(view.OwnsPanelSettings, Is.False);
                Assert.That(view.ActivePanelSettings, Is.SameAs(externalSettings));
                Assert.That(externalSettings.sortingOrder, Is.EqualTo(2345));

                UnityEngine.Object.Destroy(gameObject);
                yield return null;

                Assert.That(externalSettings != null, Is.True);
            }
            finally
            {
                if (gameObject != null)
                    UnityEngine.Object.Destroy(gameObject);
                if (externalSettings != null)
                    UnityEngine.Object.Destroy(externalSettings);
            }
        }

        [UnityTest]
        public IEnumerator Initialize_WithExternalPanelSettingsWithoutSortingOrder_PreservesOriginalSortingOrder()
        {
            var registry = new DebugControlRegistry();
            var model = new DebugPanelModel(Array.Empty<IDebugSection>(), registry);

            var externalSettings = ScriptableObject.CreateInstance<PanelSettings>();
            externalSettings.sortingOrder = 1234;
            var gameObject = new GameObject("DebugPanelViewExternalSortingOrderTests", typeof(DebugPanelView));
            try
            {
                var view = gameObject.GetComponent<DebugPanelView>();
                view.Initialize(model, new DebugPanelViewOptions { PanelSettings = externalSettings });

                Assert.That(view.OwnsPanelSettings, Is.False);
                Assert.That(externalSettings.sortingOrder, Is.EqualTo(1234));
                Assert.That(view.SortingOrder, Is.EqualTo(1234));
                yield return null;
            }
            finally
            {
                if (gameObject != null)
                    UnityEngine.Object.Destroy(gameObject);
                if (externalSettings != null)
                    UnityEngine.Object.Destroy(externalSettings);
            }
        }

        [UnityTest]
        public IEnumerator SetActive_DisableAndReenable_RebuildsVisualTreeAndRestoresVisibility()
        {
            var invocations = 0;
            var registry = new DebugControlRegistry();
            using var buttonReg = registry.Register(new DebugButton("test.button", () => invocations++));
            var model = new DebugPanelModel(
                new IDebugSection[] { new StubSection("sample", new SampleState { Message = "再有効化後" }) },
                registry
            );

            var gameObject = new GameObject("DebugPanelViewReenableTests", typeof(DebugPanelView));
            try
            {
                var view = gameObject.GetComponent<DebugPanelView>();
                view.Initialize(model);
                view.Show();
                yield return null;

                Assert.That(view.IsVisible, Is.True);
                Assert.That(view.DisplayedSectionText, Does.Contain("再有効化後"));

                gameObject.SetActive(false);
                yield return null;

                gameObject.SetActive(true);
                yield return null;

                Assert.That(view.IsVisible, Is.True);
                Assert.That(view.DisplayedSectionText, Does.Contain("再有効化後"));
                Assert.That(view.DisplayedControlCount, Is.EqualTo(1));

                var root = view.RootVisualElement!;
                SendSubmit(root.Q<VisualElement>("Control_test.button").Q<Button>());
                Assert.That(invocations, Is.EqualTo(1));
            }
            finally
            {
                UnityEngine.Object.Destroy(gameObject);
            }
        }

        [UnityTest]
        public IEnumerator Initialize_WhileInactive_BuildsVisualTreeOnEnable()
        {
            var invocations = 0;
            var registry = new DebugControlRegistry();
            using var buttonReg = registry.Register(new DebugButton("inactive.button", () => invocations++));
            var model = new DebugPanelModel(
                new IDebugSection[] { new StubSection("sample", new SampleState { Message = "遅延構築" }) },
                registry
            );

            var gameObject = new GameObject("DebugPanelViewInactiveInitTests");
            gameObject.SetActive(false);
            try
            {
                var view = gameObject.AddComponent<DebugPanelView>();
                view.Initialize(model);
                view.Show();

                gameObject.SetActive(true);
                yield return null;

                Assert.That(view.IsVisible, Is.True);
                Assert.That(view.DisplayedSectionText, Does.Contain("遅延構築"));
                Assert.That(view.DisplayedControlCount, Is.EqualTo(1));

                var root = view.RootVisualElement!;
                SendSubmit(root.Q<VisualElement>("Control_inactive.button").Q<Button>());
                Assert.That(invocations, Is.EqualTo(1));
            }
            finally
            {
                UnityEngine.Object.Destroy(gameObject);
            }
        }

        [UnityTest]
        public IEnumerator Initialize_NullOrDuplicateCall_Throws()
        {
            var model = new DebugPanelModel(Array.Empty<IDebugSection>());
            var gameObject = new GameObject("DebugPanelViewValidationTests", typeof(DebugPanelView));
            try
            {
                var view = gameObject.GetComponent<DebugPanelView>();
                Assert.Throws<ArgumentNullException>(() => view.Initialize(null!));
                Assert.Throws<ArgumentNullException>(() =>
                    view.Initialize(model, (Action<DebugPanelViewOptions>)null!)
                );

                view.Initialize(model);
                Assert.Throws<InvalidOperationException>(() => view.Initialize(model));
                yield return null;
            }
            finally
            {
                UnityEngine.Object.Destroy(gameObject);
            }
        }

        private static void SendSubmit(Button button)
        {
            using var evt = NavigationSubmitEvent.GetPooled();
            evt.target = button;
            button.SendEvent(evt);
        }

        private sealed class SampleState
        {
            public string Message { get; set; } = string.Empty;
        }

        private sealed class StubSection : IDebugSection
        {
            private readonly object _state;

            public StubSection(string name, object state)
            {
                Name = name;
                _state = state;
            }

            public string Name { get; }

            public JsonElement CaptureSnapshot() => JsonSerializer.SerializeToElement(_state);
        }

        private sealed class ThrowingSection : IDebugSection
        {
            private readonly string _message;

            public ThrowingSection(string name, string message)
            {
                Name = name;
                _message = message;
            }

            public string Name { get; }

            public JsonElement CaptureSnapshot() => throw new InvalidOperationException(_message);
        }

        private sealed class CustomTestControl : DebugValueControl<int>, IDebugInvokable
        {
            private int _value = 1;

            public CustomTestControl(string id)
                : base(id) { }

            public int Invocations { get; private set; }

            protected override int GetValue() => _value;

            protected override void ApplyValue(int value) => _value = value;

            public DebugControlResult Invoke()
            {
                Invocations++;
                return DebugControlResult.Ok;
            }
        }
    }
}
