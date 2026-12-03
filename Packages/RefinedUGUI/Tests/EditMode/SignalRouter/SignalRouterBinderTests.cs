using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityKits.RefinedUGUI.SignalRouter;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Recording;
using UnityKits.SignalRouter.Replay;

namespace UnityKits.RefinedUGUI.Tests
{
    public class SignalRouterBinderTests
    {
        private readonly List<GameObject> _roots = new();
        private readonly List<SignalKernel> _kernels = new();
        private readonly List<SignalRouterBinder> _binders = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var binder in _binders)
            {
                binder.Dispose();
            }

            _binders.Clear();
            foreach (var kernel in _kernels)
            {
                kernel.Dispose();
            }

            _kernels.Clear();
            foreach (var root in _roots)
            {
                UnityEngine.Object.DestroyImmediate(root);
            }

            _roots.Clear();
        }

        [Test]
        public void AddRefinedUguiState_RegistersTheUiDocumentSchema()
        {
            var kernel = new SignalKernelBuilder().AddRefinedUguiState().Build();
            _kernels.Add(kernel);

            StateDocumentSchema uiSchema = null;
            foreach (var schema in kernel.State.Schemas)
            {
                if (schema.DocumentId == SignalRouterBinder.DefaultStateDocumentId)
                {
                    uiSchema = schema;
                }
            }

            Assert.IsNotNull(uiSchema);
            Assert.AreEqual(2, uiSchema.Fields.Count);
            Assert.AreEqual("controls", uiSchema.Fields[0].Name);
            Assert.AreEqual(StateFieldKind.String, uiSchema.Fields[0].Kind);
            Assert.AreEqual("controlCount", uiSchema.Fields[1].Name);
            Assert.AreEqual(StateFieldKind.Int32, uiSchema.Fields[1].Kind);
        }

        [Test]
        public void ButtonInvoke_ThroughTheKernel_ClicksTheButtonAndSucceeds()
        {
            var button = CreateButton();
            var clicks = 0;
            button.Clicked.Subscribe(_ => clicks++);
            var binder = CreateBinder();
            using var binding = binder.BindButton("play", button);
            var kernel = CreateKernel(binder);

            var result = Invoke(kernel, "play");

            Assert.AreEqual(OutcomeKind.Succeeded, result.Outcome);
            Assert.AreEqual(1, clicks);
            Assert.IsTrue(ControlsJson(kernel).Contains("\"play\":{\"kind\":\"button\",\"interactable\":true}"));
        }

        [Test]
        public void ButtonInvoke_WhenNotInteractable_IsRefusedAndDoesNotClick()
        {
            var button = CreateButton();
            button.IsInteractable = false;
            var clicks = 0;
            button.Clicked.Subscribe(_ => clicks++);
            var binder = CreateBinder();
            using var binding = binder.BindButton("play", button);
            var kernel = CreateKernel(binder);

            var result = Invoke(kernel, "play");

            Assert.AreEqual(OutcomeKind.Refused, result.Outcome);
            Assert.IsFalse(string.IsNullOrEmpty(result.Reason));
            Assert.AreEqual(0, clicks);
        }

        [Test]
        public void ButtonBecomingNonInteractable_UpdatesTheUiSnapshot()
        {
            var button = CreateButton();
            var binder = CreateBinder();
            using var binding = binder.BindButton("play", button);
            var kernel = CreateKernel(binder);
            Assert.IsTrue(ControlsJson(kernel).Contains("\"interactable\":true"));

            button.IsInteractable = false;

            Assert.IsTrue(ControlsJson(kernel).Contains("\"play\":{\"kind\":\"button\",\"interactable\":false}"));
        }

        [Test]
        public void ButtonWhenInputBlockedFlips_TheUiSnapshotFollows()
        {
            var groupRoot = new GameObject("Group");
            _roots.Add(groupRoot);
            var group = groupRoot.AddComponent<RefinedGroup>();
            var button = CreateButton();
            button.transform.SetParent(groupRoot.transform, false);
            var binder = CreateBinder();
            using var binding = binder.BindButton("play", button);
            var kernel = CreateKernel(binder);
            Assert.IsTrue(ControlsJson(kernel).Contains("\"interactable\":true"));

            group.BlocksRaycasts = false;

            Assert.IsTrue(ControlsJson(kernel).Contains("\"play\":{\"kind\":\"button\",\"interactable\":false}"), "the snapshot follows a block flip without any interactable change");

            group.BlocksRaycasts = true;

            Assert.IsTrue(ControlsJson(kernel).Contains("\"play\":{\"kind\":\"button\",\"interactable\":true}"));
        }

        [Test]
        public void ButtonInvoke_AfterTheControlIsDestroyed_IsRefused()
        {
            var button = CreateButton();
            var binder = CreateBinder();
            using var binding = binder.BindButton("play", button);
            var kernel = CreateKernel(binder);
            UnityEngine.Object.DestroyImmediate(button.gameObject);

            var result = Invoke(kernel, "play");

            Assert.AreEqual(OutcomeKind.Refused, result.Outcome);
            Assert.IsFalse(string.IsNullOrEmpty(result.Reason));
        }

        [Test]
        public void ToggleSetValue_ThroughTheKernel_SetsIsOnAndSucceeds()
        {
            var toggle = CreateToggle();
            var binder = CreateBinder();
            using var binding = binder.BindToggle("sound", toggle);
            var kernel = CreateKernel(binder);

            var result = SetValue(kernel, "sound", StateValue.FromBoolean(true));

            Assert.AreEqual(OutcomeKind.Succeeded, result.Outcome);
            Assert.IsTrue(toggle.IsOn.CurrentValue);
            Assert.IsTrue(ControlsJson(kernel).Contains("\"sound\":{\"kind\":\"toggle\",\"interactable\":true,\"value\":true}"));
        }

        [Test]
        public void ToggleInvoke_TogglesTheValue()
        {
            var toggle = CreateToggle();
            var binder = CreateBinder();
            using var binding = binder.BindToggle("sound", toggle);
            var kernel = CreateKernel(binder);

            Assert.AreEqual(OutcomeKind.Succeeded, Invoke(kernel, "sound").Outcome);
            Assert.IsTrue(toggle.IsOn.CurrentValue);

            Assert.AreEqual(OutcomeKind.Succeeded, Invoke(kernel, "sound").Outcome);
            Assert.IsFalse(toggle.IsOn.CurrentValue);
        }

        [Test]
        public void ToggleSetValue_WhenNotInteractable_IsRefused()
        {
            var toggle = CreateToggle();
            toggle.IsInteractable = false;
            var binder = CreateBinder();
            using var binding = binder.BindToggle("sound", toggle);
            var kernel = CreateKernel(binder);

            var result = SetValue(kernel, "sound", StateValue.FromBoolean(true));

            Assert.AreEqual(OutcomeKind.Refused, result.Outcome);
            Assert.IsFalse(toggle.IsOn.CurrentValue);
        }

        [Test]
        public void ToggleSetValue_WithANonBoolean_IsRejectedAndLeavesTheToggle()
        {
            var toggle = CreateToggle();
            var binder = CreateBinder();
            using var binding = binder.BindToggle("sound", toggle);
            var kernel = CreateKernel(binder);

            var result = SetValue(kernel, "sound", StateValue.FromString("on"));

            Assert.AreEqual(OutcomeKind.Rejected, result.Outcome);
            Assert.IsFalse(toggle.IsOn.CurrentValue);
        }

        [Test]
        public void ToggleValueChange_UpdatesTheUiSnapshot()
        {
            var toggle = CreateToggle();
            var binder = CreateBinder();
            using var binding = binder.BindToggle("sound", toggle);
            var kernel = CreateKernel(binder);
            Assert.IsTrue(ControlsJson(kernel).Contains("\"value\":false"));

            toggle.SetIsOn(true);

            Assert.IsTrue(ControlsJson(kernel).Contains("\"sound\":{\"kind\":\"toggle\",\"interactable\":true,\"value\":true}"));
        }

        [Test]
        public void ToggleSetValue_WhenTheGroupRefusesDeselection_FailsAndStaysOn()
        {
            var group = CreateGroup();
            var first = CreateGroupedToggle(group);
            CreateGroupedToggle(group);
            var binder = CreateBinder();
            using var firstBinding = binder.BindToggle("first", first);
            var kernel = CreateKernel(binder);
            first.SetIsOn(true);

            var result = SetValue(kernel, "first", StateValue.FromBoolean(false));

            Assert.AreEqual(OutcomeKind.Failed, result.Outcome);
            Assert.IsTrue(first.IsOn.CurrentValue);
            Assert.AreSame(first, group.SelectedToggle.CurrentValue);
        }

        [Test]
        public void SliderSetValue_ThroughTheKernel_SetsTheValueAndSucceeds()
        {
            var slider = CreateSlider();
            var binder = CreateBinder();
            using var binding = binder.BindSlider("volume", slider);
            var kernel = CreateKernel(binder);

            var result = SetValue(kernel, "volume", StateValue.FromDouble(0.75));

            Assert.AreEqual(OutcomeKind.Succeeded, result.Outcome);
            Assert.AreEqual(0.75f, slider.Value.CurrentValue, 0.0001f);
        }

        [Test]
        public void SliderSetValue_OutOfRange_ClampsToTheRange()
        {
            var slider = CreateSlider();
            var binder = CreateBinder();
            using var binding = binder.BindSlider("volume", slider);
            var kernel = CreateKernel(binder);

            var result = SetValue(kernel, "volume", StateValue.FromDouble(2.0));

            Assert.AreEqual(OutcomeKind.Succeeded, result.Outcome);
            Assert.AreEqual(1f, slider.Value.CurrentValue);
        }

        [Test]
        public void SliderSetValue_WholeNumbers_SnapsToTheStep()
        {
            var slider = CreateSlider();
            slider.WholeNumbers = true;
            var binder = CreateBinder();
            using var binding = binder.BindSlider("volume", slider);
            var kernel = CreateKernel(binder);
            Assert.IsTrue(ControlsJson(kernel).Contains("\"step\":1"));

            var result = SetValue(kernel, "volume", StateValue.FromDouble(0.6));

            Assert.AreEqual(OutcomeKind.Succeeded, result.Outcome);
            Assert.AreEqual(1f, slider.Value.CurrentValue);
        }

        [Test]
        public void SliderSetValue_WhenNotInteractable_IsRefused()
        {
            var slider = CreateSlider();
            slider.IsInteractable = false;
            var binder = CreateBinder();
            using var binding = binder.BindSlider("volume", slider);
            var kernel = CreateKernel(binder);

            var result = SetValue(kernel, "volume", StateValue.FromDouble(0.5));

            Assert.AreEqual(OutcomeKind.Refused, result.Outcome);
            Assert.AreEqual(0f, slider.Value.CurrentValue);
        }

        [Test]
        public void SliderSetValue_WithAString_IsRejectedAndLeavesTheValue()
        {
            var slider = CreateSlider();
            var binder = CreateBinder();
            using var binding = binder.BindSlider("volume", slider);
            var kernel = CreateKernel(binder);

            var result = SetValue(kernel, "volume", StateValue.FromString("loud"));

            Assert.AreEqual(OutcomeKind.Rejected, result.Outcome);
            Assert.AreEqual(0f, slider.Value.CurrentValue);
        }

        [Test]
        public void SliderSetValue_WithoutTheValueArgument_IsRejected()
        {
            var slider = CreateSlider();
            var binder = CreateBinder();
            using var binding = binder.BindSlider("volume", slider);
            var kernel = CreateKernel(binder);

            var result = Complete(kernel, kernel.Submit("volume", RefinedUguiCapabilities.SetValue));

            Assert.AreEqual(OutcomeKind.Rejected, result.Outcome);
            Assert.AreEqual(0f, slider.Value.CurrentValue);
        }

        [Test]
        public void SliderSnapshot_CarriesValueMinMaxAndNoStepForContinuousSliders()
        {
            var slider = CreateSlider();
            slider.SetValue(0.5f);
            var binder = CreateBinder();
            using var binding = binder.BindSlider("volume", slider);
            var kernel = CreateKernel(binder);

            var controls = ControlsJson(kernel);

            Assert.IsTrue(controls.Contains("\"volume\":{\"kind\":\"slider\",\"interactable\":true,\"value\":0.5,\"min\":0,\"max\":1}"), controls);
        }

        [Test]
        public void SliderValueChange_UpdatesTheUiSnapshot()
        {
            var slider = CreateSlider();
            var binder = CreateBinder();
            using var binding = binder.BindSlider("volume", slider);
            var kernel = CreateKernel(binder);
            Assert.IsTrue(ControlsJson(kernel).Contains("\"value\":0"));

            slider.SetValue(0.5f);

            Assert.IsTrue(ControlsJson(kernel).Contains("\"value\":0.5"));
        }

        [Test]
        public void GroupSnapshot_ListsBoundMembersAsOptionsAndTheSelectionAsValue()
        {
            var group = CreateGroup();
            var first = CreateGroupedToggle(group);
            var second = CreateGroupedToggle(group);
            var binder = CreateBinder();
            using var firstBinding = binder.BindToggle("first", first);
            using var secondBinding = binder.BindToggle("second", second);
            using var groupBinding = binder.BindToggleGroup("tabs", group);
            var kernel = CreateKernel(binder);

            var controls = ControlsJson(kernel);
            Assert.IsTrue(controls.Contains("\"tabs\":{\"kind\":\"toggle-group\",\"interactable\":true,\"value\":null,\"options\":[\"first\",\"second\"]}"), controls);

            group.Select(second);

            Assert.IsTrue(ControlsJson(kernel).Contains("\"tabs\":{\"kind\":\"toggle-group\",\"interactable\":true,\"value\":\"second\",\"options\":[\"first\",\"second\"]}"));
        }

        [Test]
        public void GroupSetValue_SelectsTheNamedMemberAndSucceeds()
        {
            var group = CreateGroup();
            var first = CreateGroupedToggle(group);
            var second = CreateGroupedToggle(group);
            var binder = CreateBinder();
            using var firstBinding = binder.BindToggle("first", first);
            using var secondBinding = binder.BindToggle("second", second);
            using var groupBinding = binder.BindToggleGroup("tabs", group);
            var kernel = CreateKernel(binder);

            var result = SetValue(kernel, "tabs", StateValue.FromString("second"));

            Assert.AreEqual(OutcomeKind.Succeeded, result.Outcome);
            Assert.AreSame(second, group.SelectedToggle.CurrentValue);
            Assert.IsTrue(second.IsOn.CurrentValue);
            Assert.IsFalse(first.IsOn.CurrentValue);
        }

        [Test]
        public void GroupSetValue_WithAnUnknownOption_IsRejectedAndKeepsTheSelection()
        {
            var group = CreateGroup();
            var first = CreateGroupedToggle(group);
            var binder = CreateBinder();
            using var firstBinding = binder.BindToggle("first", first);
            using var groupBinding = binder.BindToggleGroup("tabs", group);
            var kernel = CreateKernel(binder);
            group.Select(first);

            var result = SetValue(kernel, "tabs", StateValue.FromString("missing"));

            Assert.AreEqual(OutcomeKind.Rejected, result.Outcome);
            Assert.IsFalse(string.IsNullOrEmpty(result.Reason));
            Assert.AreSame(first, group.SelectedToggle.CurrentValue);
        }

        [Test]
        public void GroupSetValue_WhenTheTargetMemberIsNotInteractable_IsRefused()
        {
            var group = CreateGroup();
            var first = CreateGroupedToggle(group);
            var second = CreateGroupedToggle(group);
            second.IsInteractable = false;
            var binder = CreateBinder();
            using var firstBinding = binder.BindToggle("first", first);
            using var secondBinding = binder.BindToggle("second", second);
            using var groupBinding = binder.BindToggleGroup("tabs", group);
            var kernel = CreateKernel(binder);
            group.Select(first);

            var result = SetValue(kernel, "tabs", StateValue.FromString("second"));

            Assert.AreEqual(OutcomeKind.Refused, result.Outcome);
            Assert.AreSame(first, group.SelectedToggle.CurrentValue);
        }

        [Test]
        public void BindingAndUnbindingAMember_UpdatesTheGroupOptions()
        {
            var group = CreateGroup();
            var first = CreateGroupedToggle(group);
            var second = CreateGroupedToggle(group);
            var binder = CreateBinder();
            using var firstBinding = binder.BindToggle("first", first);
            using var groupBinding = binder.BindToggleGroup("tabs", group);
            var kernel = CreateKernel(binder);
            Assert.IsTrue(ControlsJson(kernel).Contains("\"options\":[\"first\"]"));

            var secondBinding = binder.BindToggle("second", second);
            Assert.IsTrue(ControlsJson(kernel).Contains("\"options\":[\"first\",\"second\"]"));

            secondBinding.Dispose();
            Assert.IsTrue(ControlsJson(kernel).Contains("\"options\":[\"first\"]"));
        }

        [Test]
        public void Bind_WithADuplicateNodeId_Throws()
        {
            var binder = CreateBinder();
            using var binding = binder.BindButton("play", CreateButton());

            Assert.Throws<ArgumentException>(() => binder.BindButton("play", CreateButton()));
        }

        [Test]
        public void Bind_WithABlankNodeId_Throws()
        {
            var binder = CreateBinder();

            Assert.Throws<ArgumentException>(() => binder.BindButton(" ", CreateButton()));
        }

        [Test]
        public void Bind_WithANullControl_Throws()
        {
            var binder = CreateBinder();

            Assert.Throws<ArgumentNullException>(() => binder.BindButton("play", null));
        }

        [Test]
        public void BindToggle_WithTheSameToggleTwice_Throws()
        {
            var toggle = CreateToggle();
            var binder = CreateBinder();
            using var binding = binder.BindToggle("sound", toggle);

            Assert.Throws<InvalidOperationException>(() => binder.BindToggle("music", toggle));
        }

        [Test]
        public void BindToggleGroup_WithTheSameGroupTwice_Throws()
        {
            var group = CreateGroup();
            var binder = CreateBinder();
            using var binding = binder.BindToggleGroup("tabs", group);

            Assert.Throws<InvalidOperationException>(() => binder.BindToggleGroup("pages", group));
        }

        [Test]
        public void DisposingABinding_UnregistersTheNodeAndRemovesItFromTheSnapshot()
        {
            var slider = CreateSlider();
            var binder = CreateBinder();
            var binding = binder.BindSlider("volume", slider);
            var kernel = CreateKernel(binder);
            Assert.IsTrue(binder.Contains("volume"));
            Assert.AreEqual(1, ControlCount(kernel));

            binding.Dispose();

            Assert.IsFalse(binder.Contains("volume"));
            Assert.IsFalse(kernel.Nodes.TryGet("volume", out _));
            Assert.AreEqual(0, ControlCount(kernel));
            Assert.AreEqual("{}", ControlsJson(kernel));

            slider.SetValue(0.5f);
            Assert.AreEqual("{}", ControlsJson(kernel), "a disposed binding no longer publishes");
        }

        [Test]
        public void DisposingTheBinder_UnregistersEverythingAndPublishesTheEmptyState()
        {
            var binder = CreateBinder();
            binder.BindButton("play", CreateButton());
            binder.BindToggle("sound", CreateToggle());
            var kernel = CreateKernel(binder);
            Assert.AreEqual(2, ControlCount(kernel));

            binder.Dispose();

            Assert.IsFalse(kernel.Nodes.TryGet("play", out _));
            Assert.IsFalse(kernel.Nodes.TryGet("sound", out _));
            Assert.AreEqual(0, ControlCount(kernel));
            Assert.AreEqual("{}", ControlsJson(kernel));
        }

        [Test]
        public void RebindingTheSameNodeIdAfterDisposingTheBinding_Succeeds()
        {
            var binder = CreateBinder();
            var binding = binder.BindButton("play", CreateButton());
            var kernel = CreateKernel(binder);
            binding.Dispose();

            var clicks = 0;
            var button = CreateButton();
            button.Clicked.Subscribe(_ => clicks++);
            using var rebound = binder.BindButton("play", button);
            var result = Invoke(kernel, "play");

            Assert.AreEqual(OutcomeKind.Succeeded, result.Outcome);
            Assert.AreEqual(1, clicks);
        }

        [Test]
        public void ControlsBoundBeforeAttach_AreRegisteredAndPublishedOnAttach()
        {
            var button = CreateButton();
            var clicks = 0;
            button.Clicked.Subscribe(_ => clicks++);
            var binder = CreateBinder();
            using var binding = binder.BindButton("play", button);

            var kernel = CreateKernel(binder);

            Assert.IsTrue(kernel.Nodes.TryGet("play", out _));
            Assert.AreEqual(1, ControlCount(kernel));
            Assert.AreEqual(OutcomeKind.Succeeded, Invoke(kernel, "play").Outcome);
            Assert.AreEqual(1, clicks);
        }

        [Test]
        public void ABindingDisposedBeforeAttach_IsNotRegisteredOnAttach()
        {
            var binder = CreateBinder();
            var binding = binder.BindButton("play", CreateButton());
            binding.Dispose();

            var kernel = CreateKernel(binder);

            Assert.IsFalse(kernel.Nodes.TryGet("play", out _));
            Assert.AreEqual(0, ControlCount(kernel));
        }

        [Test]
        public void AttachingTwice_Throws()
        {
            var binder = CreateBinder();
            CreateKernel(binder);
            var other = new SignalKernelBuilder().AddRefinedUguiState().Build();
            _kernels.Add(other);

            Assert.Throws<InvalidOperationException>(() => binder.Attach(other));
        }

        [Test]
        public void AttachingWithoutTheStateDocument_FailsImmediately()
        {
            var binder = CreateBinder();
            var kernel = new SignalKernelBuilder().Build();
            _kernels.Add(kernel);

            var exception = Assert.Throws<InvalidOperationException>(() => binder.Attach(kernel));
            Assert.IsTrue(exception.Message.Contains("AddRefinedUguiState"), exception.Message);
        }

        [Test]
        public void ANullStateDocumentId_OptsOutOfStatePublishing()
        {
            var binder = new SignalRouterBinder((string)null);
            _binders.Add(binder);
            var button = CreateButton();
            var clicks = 0;
            button.Clicked.Subscribe(_ => clicks++);
            using var binding = binder.BindButton("play", button);
            var kernel = new SignalKernelBuilder().Build();
            _kernels.Add(kernel);
            binder.Attach(kernel);
            kernel.Start(binder);

            Assert.AreEqual(OutcomeKind.Succeeded, Invoke(kernel, "play").Outcome);
            Assert.AreEqual(1, clicks);
            Assert.IsNull(kernel.State.GetDocument(SignalRouterBinder.DefaultStateDocumentId));
        }

        [Test]
        public void AnUnboundNode_IsNotCoveredWithAReason()
        {
            var binder = CreateBinder();
            var kernel = CreateKernel(binder, builder => builder.AddInvokeNode("game.start"));

            var result = Invoke(kernel, "game.start");

            Assert.AreEqual(OutcomeKind.NotCovered, result.Outcome);
            Assert.IsFalse(string.IsNullOrEmpty(result.Reason));
            Assert.IsTrue(result.Reason.Contains("game.start"), result.Reason);
        }

        [Test]
        public void ComposingWithAFallbackExecutor_RoutesUiAndNonUiNodes()
        {
            var button = CreateButton();
            var clicks = 0;
            button.Clicked.Subscribe(_ => clicks++);
            var binder = CreateBinder();
            using var binding = binder.BindButton("play", button);
            var fallback = new FallbackExecutor(binder);
            var kernel = CreateKernel(binder, builder => builder.AddInvokeNode("game.start"), fallback);

            Assert.AreEqual(OutcomeKind.Succeeded, Invoke(kernel, "play").Outcome);
            Assert.AreEqual(OutcomeKind.Succeeded, Invoke(kernel, "game.start").Outcome);

            Assert.AreEqual(1, clicks);
            Assert.AreEqual(new[] { "game.start" }, fallback.FallbackNodes);
        }

        [Test]
        public void ControlsJson_IsDeterministicRegardlessOfBindOrder()
        {
            var firstBinder = CreateBinder();
            using var firstSlider = firstBinder.BindSlider("volume", CreateSlider());
            using var firstButton = firstBinder.BindButton("play", CreateButton());
            var firstKernel = CreateKernel(firstBinder);

            var secondBinder = CreateBinder();
            using var secondButton = secondBinder.BindButton("play", CreateButton());
            using var secondSlider = secondBinder.BindSlider("volume", CreateSlider());
            var secondKernel = CreateKernel(secondBinder);

            Assert.AreEqual(ControlsJson(firstKernel), ControlsJson(secondKernel));
            Assert.AreEqual(2, ControlCount(firstKernel));
            Assert.AreEqual(2, ControlCount(secondKernel));
        }

        [Test]
        public void NotificationsWithoutAChange_DoNotRepublishTheState()
        {
            var slider = CreateSlider();
            slider.SetValue(0.5f);
            var toggle = CreateToggle();
            var binder = CreateBinder();
            using var sliderBinding = binder.BindSlider("volume", slider);
            using var toggleBinding = binder.BindToggle("sound", toggle);
            var kernel = CreateKernel(binder);
            var revision = kernel.State.Revision;

            slider.SetValue(0.5f);
            toggle.SetIsOn(false);

            Assert.AreEqual(revision, kernel.State.Revision);
        }

        [Test]
        public void RecordedButtonInvocation_ReplaysToAMatch()
        {
            var button = CreateButton();
            var clicks = 0;
            button.Clicked.Subscribe(_ => clicks++);
            var binder = CreateBinder();
            using var binding = binder.BindButton("play", button);
            var kernel = CreateKernel(binder);
            var path = Path.Combine(Path.GetTempPath(), "refinedugui-signalrouter-" + Guid.NewGuid().ToString("N") + ".ndjson");
            try
            {
                RecordingSummary summary;
                using (var recording = kernel.StartRecording(path))
                {
                    Assert.AreEqual(OutcomeKind.Succeeded, Invoke(kernel, "play").Outcome);
                    summary = recording.Stop();
                }

                Assert.IsTrue(summary.IsComplete);

                var replay = ReplayRunner.Replay(path, builder =>
                {
                    builder.AddNode("play", node => node.AddCapability(RefinedUguiCapabilities.Invoke));
                    builder.AddRefinedUguiState();
                });

                Assert.IsTrue(replay.IsMatch, replay.FirstMismatch == null ? string.Empty : replay.FirstMismatch.ExpectedSummary + " vs " + replay.FirstMismatch.ActualSummary);
            }
            finally
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }

            Assert.AreEqual(1, clicks);
        }

        private SignalRouterBinder CreateBinder()
        {
            var binder = new SignalRouterBinder();
            _binders.Add(binder);
            return binder;
        }

        private SignalKernel CreateKernel(SignalRouterBinder binder, Action<SignalKernelBuilder> configure = null, ISideEffectExecutor executor = null)
        {
            var builder = new SignalKernelBuilder();
            builder.AddRefinedUguiState();
            configure?.Invoke(builder);
            var kernel = builder.Build();
            _kernels.Add(kernel);
            binder.Attach(kernel);
            kernel.Start(executor ?? binder);
            return kernel;
        }

        private static OperationResult Complete(SignalKernel kernel, OperationId operationId)
        {
            for (var i = 0; i < 50 && kernel.GetOperation(operationId) == null; i++)
            {
                kernel.Tick();
            }

            var result = kernel.GetOperation(operationId);
            Assert.IsNotNull(result);
            return result;
        }

        private static OperationResult Invoke(SignalKernel kernel, string nodeId)
        {
            return Complete(kernel, kernel.Submit(nodeId, RefinedUguiCapabilities.Invoke));
        }

        private static OperationResult SetValue(SignalKernel kernel, string nodeId, StateValue value)
        {
            var arguments = new Dictionary<string, StateValue> { [RefinedUguiCapabilities.ValueArgument] = value };
            return Complete(kernel, kernel.Submit(nodeId, RefinedUguiCapabilities.SetValue, arguments));
        }

        private static string ControlsJson(SignalKernel kernel)
        {
            var document = kernel.State.GetDocument(SignalRouterBinder.DefaultStateDocumentId);
            Assert.IsNotNull(document);
            return document["controls"].StringValue;
        }

        private static int ControlCount(SignalKernel kernel)
        {
            var document = kernel.State.GetDocument(SignalRouterBinder.DefaultStateDocumentId);
            Assert.IsNotNull(document);
            return document["controlCount"].Int32Value;
        }

        private RefinedButton CreateButton()
        {
            var gameObject = new GameObject("Button");
            _roots.Add(gameObject);
            return gameObject.AddComponent<RefinedButton>();
        }

        private RefinedToggle CreateToggle()
        {
            var gameObject = new GameObject("Toggle");
            _roots.Add(gameObject);
            return gameObject.AddComponent<RefinedToggle>();
        }

        private RefinedSlider CreateSlider()
        {
            var gameObject = new GameObject("Slider");
            _roots.Add(gameObject);
            return gameObject.AddComponent<RefinedSlider>();
        }

        private RefinedToggleGroup CreateGroup()
        {
            var gameObject = new GameObject("Group");
            _roots.Add(gameObject);
            return gameObject.AddComponent<RefinedToggleGroup>();
        }

        private RefinedToggle CreateGroupedToggle(RefinedToggleGroup group)
        {
            var toggle = CreateToggle();
            toggle.Group = group;
            return toggle;
        }

        private sealed class FallbackExecutor : ISideEffectExecutor
        {
            private readonly SignalRouterBinder _binder;
            private readonly List<string> _fallbackNodes = new();

            internal FallbackExecutor(SignalRouterBinder binder)
            {
                _binder = binder;
            }

            internal IReadOnlyList<string> FallbackNodes => _fallbackNodes;

            public async ValueTask<SideEffectResult> ExecuteAsync(SideEffectRequest request, CancellationToken cancellationToken)
            {
                var result = await _binder.ExecuteAsync(request, cancellationToken);
                if (result.Kind != OutcomeKind.NotCovered)
                {
                    return result;
                }

                _fallbackNodes.Add(request.NodeId);
                return SideEffectResult.Succeeded();
            }
        }
    }
}
