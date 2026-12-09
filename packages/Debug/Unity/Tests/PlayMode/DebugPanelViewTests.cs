using System;
using System.Collections;
using System.Text.Json;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using UnityKits.Debug.Signals;

namespace UnityKits.Debug.UI.Tests
{
    public sealed class DebugPanelViewTests
    {
        [UnityTest]
        public IEnumerator Show_DisplaysSectionsAndNodes_AndWidgetsReachSignalHost()
        {
            var invocations = 0;
            var toggleValue = false;
            var sliderValue = 2.0;
            var selectValue = "a";
            var inputValue = "initial";

            using var signalHost = SignalHost.Create().Build();
            using var reg = signalHost
                .Scope()
                .AddButton("test.button", () => invocations++)
                .AddToggle("test.toggle", () => toggleValue, v => toggleValue = v)
                .AddSlider("test.slider", 0, 10, () => sliderValue, v => sliderValue = v)
                .AddSelect("test.select", new[] { "a", "b" }, () => selectValue, v => selectValue = v)
                .AddInput("test.input", () => inputValue, v => inputValue = v)
                .AddSection("sample", () => new SampleState { Message = "パネル表示" })
                .Build();

            var model = new DebugPanelModel(signalHost);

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
        public IEnumerator Show_ErrorSectionAndFailedNode_DisplayErrorState()
        {
            using var signalHost = SignalHost.Create().Build();
            using var reg = signalHost
                .Scope()
                .AddButton("fail.btn", () => throw new InvalidOperationException("control error"))
                .AddSection(new ThrowingSection("broken", "section error"))
                .Build();

            var model = new DebugPanelModel(signalHost);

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

        private static void SendSubmit(VisualElement element)
        {
            using var submit = NavigationSubmitEvent.GetPooled();
            submit.target = element;
            element.SendEvent(submit);
        }

        private sealed class SampleState
        {
            public string Message { get; set; } = string.Empty;
        }

        private sealed class ThrowingSection : ISignalSection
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
    }
}
