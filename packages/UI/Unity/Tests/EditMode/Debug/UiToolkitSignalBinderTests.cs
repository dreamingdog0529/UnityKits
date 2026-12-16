#if UNITYKITS_UI_DEBUG
using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using UnityKits.Debug.Signals;
using UnityKits.UI.Debug;

namespace UnityKits.UI.Tests
{
    public sealed class UiToolkitSignalBinderTests
    {
        private GameObject? _host;
        private PanelSettings? _panelSettings;
        private VisualElement? _root;

        [SetUp]
        public void SetUp()
        {
            _panelSettings = ScriptableObject.CreateInstance<PanelSettings>();
            _host = new GameObject("UiToolkitSignalBinderTestsHost");
            var document = _host.AddComponent<UIDocument>();
            document.panelSettings = _panelSettings;
            _root = document.rootVisualElement;
        }

        [TearDown]
        public void TearDown()
        {
            if (_host != null)
            {
                UnityEngine.Object.DestroyImmediate(_host);
                _host = null;
            }

            if (_panelSettings != null)
            {
                UnityEngine.Object.DestroyImmediate(_panelSettings);
                _panelSettings = null;
            }

            _root = null;
        }

        [Test]
        public void BindButton_InvokesClicked_AndRefusesWhenBlockedOrDisabled()
        {
            var container = new VisualElement();
            var button = new Button();
            container.Add(button);
            _root!.Add(container);

            var clicked = 0;
            button.clicked += () => clicked++;

            using var blocker = new UiInputBlocker(container);
            using var router = SignalHost.Create().WithImmediateExecution().Build();
            var logger = new RecordingLogger<UiToolkitSignalBinder>();
            using var binder = new UiToolkitSignalBinder(router, logger);
            using var reg = binder.BindButton("ui.ok", button, "OK");

            Assert.That(router.TryGetNode("ui.ok", out var node), Is.True);
            Assert.That(node!.IsEnabled, Is.True);

            var ok = router.InvokeAsync("ui.ok").GetAwaiter().GetResult();
            Assert.That(ok.IsSuccess, Is.True);
            Assert.That(clicked, Is.EqualTo(1));

            blocker.IsBlocked = true;
            Assert.That(router.TryGetNode("ui.ok", out var blockedNode), Is.True);
            Assert.That(blockedNode!.IsEnabled, Is.False);

            var refused = router.InvokeAsync("ui.ok").GetAwaiter().GetResult();
            Assert.That(refused.Status, Is.EqualTo(SignalCommandStatus.Rejected));
            Assert.That(refused.Result.Message, Does.Contain("not interactable"));
            Assert.That(logger.WarningCount, Is.EqualTo(1));
        }

        [Test]
        public void BindToggle_SetsValueAndRefusesWrongTypeOrBlocked()
        {
            var container = new VisualElement();
            var toggle = new Toggle();
            container.Add(toggle);
            _root!.Add(container);

            using var blocker = new UiInputBlocker(container);
            using var router = SignalHost.Create().WithImmediateExecution().Build();
            using var binder = new UiToolkitSignalBinder(router);
            using var reg = binder.BindToggle("ui.toggle.a", toggle);

            var wrongType = router.SetValueAsync("ui.toggle.a", SignalValue.From("invalid")).GetAwaiter().GetResult();
            Assert.That(wrongType.Status, Is.EqualTo(SignalCommandStatus.Rejected));
            Assert.That(wrongType.Result.Message, Does.Contain("boolean"));

            var ok = router.SetValueAsync("ui.toggle.a", SignalValue.From(true)).GetAwaiter().GetResult();
            Assert.That(ok.IsSuccess, Is.True);
            Assert.That(toggle.value, Is.True);

            blocker.IsBlocked = true;
            var refused = router.SetValueAsync("ui.toggle.a", SignalValue.From(false)).GetAwaiter().GetResult();
            Assert.That(refused.Status, Is.EqualTo(SignalCommandStatus.Rejected));
            Assert.That(refused.Result.Message, Does.Contain("not interactable"));
        }

        [Test]
        public void BindSliderAndSliderInt_NormalizesAndValidatesRange()
        {
            var slider = new Slider(0f, 10f);
            var sliderInt = new SliderInt(1, 5);
            _root!.Add(slider);
            _root.Add(sliderInt);

            using var router = SignalHost.Create().WithImmediateExecution().Build();
            using var binder = new UiToolkitSignalBinder(router);
            using var sliderReg = binder.BindSlider("ui.volume", slider);
            using var intReg = binder.BindSliderInt("ui.level", sliderInt);

            Assert.That(
                router.SetValueAsync("ui.volume", SignalValue.From(6.5)).GetAwaiter().GetResult().IsSuccess,
                Is.True
            );
            Assert.That(slider.value, Is.EqualTo(6.5f).Within(0.001f));
            Assert.That(
                router.SetValueAsync("ui.volume", SignalValue.From(99.0)).GetAwaiter().GetResult().IsSuccess,
                Is.False
            );

            Assert.That(
                router.SetValueAsync("ui.level", SignalValue.From(3.0)).GetAwaiter().GetResult().IsSuccess,
                Is.True
            );
            Assert.That(sliderInt.value, Is.EqualTo(3));
            Assert.That(
                router.SetValueAsync("ui.level", SignalValue.From(2.6)).GetAwaiter().GetResult().IsSuccess,
                Is.True
            );
            Assert.That(sliderInt.value, Is.EqualTo(3));
            Assert.That(
                router.SetValueAsync("ui.level", SignalValue.From(99.0)).GetAwaiter().GetResult().IsSuccess,
                Is.False
            );
        }

        [Test]
        public void BindRadioButtonGroupDropdownAndToggleButtonGroup_SelectsOptions()
        {
            var radio = new RadioButtonGroup("Mode", new List<string> { "Easy", "Hard" });
            var dropdown = new DropdownField("Lang", new List<string> { "ja", "en" }, 0);
            var toggleButtonGroup = new ToggleButtonGroup("Tab");
            toggleButtonGroup.Add(new Button { text = "A" });
            toggleButtonGroup.Add(new Button { text = "B" });
            _root!.Add(radio);
            _root.Add(dropdown);
            _root.Add(toggleButtonGroup);

            using var router = SignalHost.Create().WithImmediateExecution().Build();
            using var binder = new UiToolkitSignalBinder(router);
            using var r1 = binder.BindRadioButtonGroup("ui.mode", radio, new[] { "easy", "hard" });
            using var r2 = binder.BindDropdown("ui.lang", dropdown);
            using var r3 = binder.BindToggleButtonGroup("ui.tab", toggleButtonGroup, new[] { "a", "b" });

            Assert.That(
                router.SetValueAsync("ui.mode", SignalValue.From("hard")).GetAwaiter().GetResult().IsSuccess,
                Is.True
            );
            Assert.That(radio.value, Is.EqualTo(1));
            Assert.That(
                router.SetValueAsync("ui.mode", SignalValue.From("unknown")).GetAwaiter().GetResult().IsSuccess,
                Is.False
            );

            Assert.That(
                router.SetValueAsync("ui.lang", SignalValue.From("en")).GetAwaiter().GetResult().IsSuccess,
                Is.True
            );
            Assert.That(dropdown.value, Is.EqualTo("en"));

            Assert.That(
                router.SetValueAsync("ui.tab", SignalValue.From("b")).GetAwaiter().GetResult().IsSuccess,
                Is.True
            );
            Assert.That(toggleButtonGroup.value[1], Is.True);
            Assert.That(router.TryGetNode("ui.tab", out var tabNode), Is.True);
            Assert.That(tabNode!.Value, Is.EqualTo(SignalValue.From("b")));
        }

        [Test]
        public void Dispose_UnregistersControlsAndThrowsOnFurtherBind()
        {
            var button = new Button();
            _root!.Add(button);

            using var router = SignalHost.Create().WithImmediateExecution().Build();
            var binder = new UiToolkitSignalBinder(router);
            binder.BindButton("ui.close", button);
            Assert.That(router.TryGetNode("ui.close", out _), Is.True);

            binder.Dispose();
            Assert.That(router.TryGetNode("ui.close", out _), Is.False);
            Assert.Throws<ObjectDisposedException>(() => binder.BindButton("ui.again", button));
        }

        [Test]
        public void BindTextField_SetsValueAndRefusesWrongTypeOrBlocked()
        {
            var container = new VisualElement();
            var field = new TextField("Name") { value = "init" };
            container.Add(field);
            _root!.Add(container);

            using var blocker = new UiInputBlocker(container);
            using var router = SignalHost.Create().WithImmediateExecution().Build();
            using var binder = new UiToolkitSignalBinder(router);
            using var reg = binder.BindTextField("ui.name", field);

            var wrongType = router.SetValueAsync("ui.name", SignalValue.From(123)).GetAwaiter().GetResult();
            Assert.That(wrongType.Status, Is.EqualTo(SignalCommandStatus.Rejected));

            var ok = router.SetValueAsync("ui.name", SignalValue.From("Alice")).GetAwaiter().GetResult();
            Assert.That(ok.IsSuccess, Is.True);
            Assert.That(field.value, Is.EqualTo("Alice"));

            blocker.IsBlocked = true;
            var refused = router.SetValueAsync("ui.name", SignalValue.From("Bob")).GetAwaiter().GetResult();
            Assert.That(refused.Status, Is.EqualTo(SignalCommandStatus.Rejected));
        }

        [Test]
        public void BindTextField_RejectsInitiallyMaskedField()
        {
            const string secretValue = "initial-secret-value";
            var field = new TextField("Secret") { value = secretValue, isPasswordField = true };
            _root!.Add(field);

            using var router = SignalHost.Create().WithImmediateExecution().Build();
            using var binder = new UiToolkitSignalBinder(router);

            var ex = Assert.Throws<ArgumentException>(() => binder.BindTextField("ui.secret", field));
            Assert.That(ex!.Message, Does.Not.Contain(secretValue));
            Assert.That(router.TryGetNode("ui.secret", out _), Is.False);
        }

        [Test]
        public void BindTextField_WhenMaskedAfterBind_HidesValueInSnapshotAndJson()
        {
            const string secretValue = "s3cr3t-p@ssword-123";
            var field = new TextField("Secret") { value = secretValue };
            _root!.Add(field);

            using var router = SignalHost.Create().WithImmediateExecution().Build();
            using var binder = new UiToolkitSignalBinder(router);
            using var reg = binder.BindTextField("ui.secret", field, "Secret");

            Assert.That(router.TryGetNode("ui.secret", out var beforeNode), Is.True);
            Assert.That(beforeNode!.IsEnabled, Is.True);
            Assert.That(beforeNode.Value, Is.EqualTo(SignalValue.From(secretValue)));
            Assert.That(beforeNode.SupportsAction(SignalActions.SetValue), Is.True);

            field.isPasswordField = true;

            Assert.That(router.TryGetNode("ui.secret", out var maskedNode), Is.True);
            Assert.That(maskedNode!.IsEnabled, Is.False);
            Assert.That(maskedNode.Actions, Is.Empty);
            Assert.That(maskedNode.Value, Is.EqualTo(SignalValue.None));

            var snapshot = router.CaptureSnapshot();
            Assert.That(snapshot.TryGetNode("ui.secret", out var capturedNode), Is.True);
            Assert.That(capturedNode!.IsEnabled, Is.False);
            Assert.That(capturedNode.Actions, Is.Empty);
            Assert.That(capturedNode.Value, Is.EqualTo(SignalValue.None));

            var json = router.CaptureJson();
            Assert.That(json, Does.Not.Contain(secretValue));
        }

        [Test]
        public void BindTextField_WhenMaskedAfterBind_RejectsSetValueWithoutLeakingValues()
        {
            const string currentSecret = "current-secret-456";
            const string nextSecret = "attempted-secret-789";
            var field = new TextField("Secret") { value = currentSecret };
            _root!.Add(field);

            using var router = SignalHost.Create().WithImmediateExecution().Build();
            var logger = new RecordingLogger<UiToolkitSignalBinder>();
            using var binder = new UiToolkitSignalBinder(router, logger);
            using var reg = binder.BindTextField("ui.secret", field);

            field.isPasswordField = true;

            var refused = router.SetValueAsync("ui.secret", SignalValue.From(nextSecret)).GetAwaiter().GetResult();
            Assert.That(refused.Status, Is.EqualTo(SignalCommandStatus.Rejected));
            Assert.That(field.value, Is.EqualTo(currentSecret));
            Assert.That(refused.Result.Message, Does.Not.Contain(currentSecret));
            Assert.That(refused.Result.Message, Does.Not.Contain(nextSecret));
            Assert.That(logger.WarningCount, Is.EqualTo(1));
            Assert.That(logger.Messages, Has.Count.EqualTo(1));
            Assert.That(logger.Messages[0], Does.Not.Contain(currentSecret));
            Assert.That(logger.Messages[0], Does.Not.Contain(nextSecret));
        }

        [Test]
        public void BindTextField_WhenMaskedAfterBind_RedrawAndValueMutationHideSyntheticValuesAcrossSnapshotJsonAndLogs()
        {
            const string initialSynthetic = "synthetic-mask-initial-001";
            const string updatedSynthetic = "synthetic-mask-updated-002";
            const string attemptedSynthetic = "synthetic-mask-attempt-003";
            var field = new TextField("Secret") { value = initialSynthetic };
            _root!.Add(field);

            using var router = SignalHost.Create().WithImmediateExecution().Build();
            var logger = new RecordingLogger<UiToolkitSignalBinder>();
            using var binder = new UiToolkitSignalBinder(router, logger);
            using var reg = binder.BindTextField("ui.secret", field, "Secret");

            field.isPasswordField = true;
            field.value = updatedSynthetic;
            field.MarkDirtyRepaint();

            Assert.That(router.TryGetNode("ui.secret", out var maskedNode), Is.True);
            Assert.That(maskedNode!.IsEnabled, Is.False);
            Assert.That(maskedNode.Value, Is.EqualTo(SignalValue.None));

            var snapshot = router.CaptureSnapshot();
            Assert.That(snapshot.TryGetNode("ui.secret", out var capturedNode), Is.True);
            Assert.That(capturedNode!.Value, Is.EqualTo(SignalValue.None));

            var json = router.CaptureJson();
            Assert.That(json, Does.Not.Contain(initialSynthetic));
            Assert.That(json, Does.Not.Contain(updatedSynthetic));

            var refused = router
                .SetValueAsync("ui.secret", SignalValue.From(attemptedSynthetic))
                .GetAwaiter()
                .GetResult();
            Assert.That(refused.Status, Is.EqualTo(SignalCommandStatus.Rejected));
            Assert.That(field.value, Is.EqualTo(updatedSynthetic));
            Assert.That(refused.Result.Message, Does.Not.Contain(initialSynthetic));
            Assert.That(refused.Result.Message, Does.Not.Contain(updatedSynthetic));
            Assert.That(refused.Result.Message, Does.Not.Contain(attemptedSynthetic));
            Assert.That(logger.WarningCount, Is.EqualTo(1));
            foreach (var message in logger.Messages)
            {
                Assert.That(message, Does.Not.Contain(initialSynthetic));
                Assert.That(message, Does.Not.Contain(updatedSynthetic));
                Assert.That(message, Does.Not.Contain(attemptedSynthetic));
            }
        }

        private sealed class RecordingLogger<T> : ILogger<T>
        {
            public int WarningCount { get; private set; }
            public System.Collections.Generic.List<string> Messages { get; } = new();

            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter
            )
            {
                if (logLevel == LogLevel.Warning)
                    WarningCount++;
                Messages.Add(formatter(state, exception));
            }
        }
    }
}
#endif
