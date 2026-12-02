using System;
using System.Collections.Generic;
using NUnit.Framework;
using SignalRouter.Adapter.Unity;
using SignalRouter.Contracts;
using UnityEngine;

namespace RefinedUGUI.Tests
{
    public class SignalRouterBinderTests
    {
        private readonly List<GameObject> _roots = new();
        private ControlCatalog _catalog;
        private SignalRouter.SignalRouterBinder _binder;

        [SetUp]
        public void SetUp()
        {
            _catalog = new ControlCatalog(ValueArray<SecurityDomainId>.From(new[] { new SecurityDomainId("test-domain") }));
            _binder = new SignalRouter.SignalRouterBinder(_catalog);
        }

        [TearDown]
        public void TearDown()
        {
            _binder.Dispose();
            foreach (var root in _roots)
            {
                UnityEngine.Object.DestroyImmediate(root);
            }

            _roots.Clear();
        }

        [Test]
        public void BindButton_RegistersAButtonControlWithInvoke()
        {
            var button = CreateButton();

            using var binding = _binder.BindButton("ok-button", button);

            var descriptor = Describe("ok-button");
            Assert.IsNotNull(descriptor);
            Assert.AreEqual(ControlKind.Button, descriptor.Kind);
            Assert.AreEqual(ControlOperations.Invoke, descriptor.Operations);
            Assert.IsTrue(descriptor.Interactable);
        }

        [Test]
        public void ButtonControl_TryInvoke_ClicksTheButton()
        {
            var button = CreateButton();
            var clicks = 0;
            button.Clicked += _ => clicks++;
            using var binding = _binder.BindButton("ok-button", button);

            Assert.IsTrue(_catalog.TryGet("ok-button", out var control));
            var invoked = control.TryInvoke(out var error);

            Assert.IsTrue(invoked, error);
            Assert.AreEqual(1, clicks);
        }

        [Test]
        public void ButtonControl_TryInvoke_WhenNotInteractable_FailsWithoutClicking()
        {
            var button = CreateButton();
            button.IsInteractable = false;
            var clicks = 0;
            button.Clicked += _ => clicks++;
            using var binding = _binder.BindButton("ok-button", button);

            Assert.IsFalse(Describe("ok-button").Interactable);
            Assert.IsTrue(_catalog.TryGet("ok-button", out var control));
            var invoked = control.TryInvoke(out _);

            Assert.IsFalse(invoked);
            Assert.AreEqual(0, clicks);
        }

        [Test]
        public void ButtonBecomingNonInteractable_RefreshesThePublishedDescriptor()
        {
            var button = CreateButton();
            using var binding = _binder.BindButton("ok-button", button);
            Assert.IsTrue(Describe("ok-button").Interactable);

            button.IsInteractable = false;

            Assert.IsFalse(Describe("ok-button").Interactable);
        }

        [Test]
        public void ToggleStateChange_RefreshesThePublishedValue()
        {
            var toggle = CreateToggle();
            using var binding = _binder.BindToggle("sound-toggle", toggle);
            Assert.IsFalse(Describe("sound-toggle").Value.Value.AsBoolean);

            toggle.IsOn = true;

            Assert.IsTrue(Describe("sound-toggle").Value.Value.AsBoolean);
        }

        [Test]
        public void ToggleControl_TrySetValue_SetsIsOn()
        {
            var toggle = CreateToggle();
            using var binding = _binder.BindToggle("sound-toggle", toggle);
            Assert.IsTrue(_catalog.TryGet("sound-toggle", out var control));

            var applied = control.TrySetValue(FieldValue.Of(true), out var error);

            Assert.IsTrue(applied, error);
            Assert.IsTrue(toggle.IsOn);
        }

        [Test]
        public void ToggleControl_TrySetValue_WithANonBoolean_FailsAndLeavesTheToggle()
        {
            var toggle = CreateToggle();
            using var binding = _binder.BindToggle("sound-toggle", toggle);
            Assert.IsTrue(_catalog.TryGet("sound-toggle", out var control));

            var applied = control.TrySetValue(FieldValue.Of("on"), out _);

            Assert.IsFalse(applied);
            Assert.IsFalse(toggle.IsOn);
        }

        [Test]
        public void ToggleControl_TrySetValue_WhenTheGroupRefusesDeselection_FailsAndStaysOn()
        {
            var group = CreateGroup();
            var first = CreateGroupedToggle(group);
            var second = CreateGroupedToggle(group);
            using var firstBinding = _binder.BindToggle("first", first);
            using var secondBinding = _binder.BindToggle("second", second);
            first.IsOn = true;
            Assert.IsTrue(_catalog.TryGet("first", out var control));

            var applied = control.TrySetValue(FieldValue.Of(false), out _);

            Assert.IsFalse(applied);
            Assert.IsTrue(first.IsOn);
            Assert.AreSame(first, group.SelectedToggle);
        }

        [Test]
        public void GroupControl_PublishesOptionsAndSelection()
        {
            var group = CreateGroup();
            var first = CreateGroupedToggle(group);
            var second = CreateGroupedToggle(group);
            using var firstBinding = _binder.BindToggle("first", first);
            using var secondBinding = _binder.BindToggle("second", second);
            using var groupBinding = _binder.BindToggleGroup("tabs", group);

            var descriptor = Describe("tabs");
            Assert.AreEqual(ControlKind.Select, descriptor.Kind);
            Assert.AreEqual(new[] { "first", "second" }, ((SelectSpec)descriptor.Spec).Options);
            Assert.IsFalse(descriptor.Value.HasValue);

            group.Select(second);

            Assert.AreEqual("second", Describe("tabs").Value.Value.AsString);
        }

        [Test]
        public void GroupControl_TrySetValue_SelectsTheNamedMember()
        {
            var group = CreateGroup();
            var first = CreateGroupedToggle(group);
            var second = CreateGroupedToggle(group);
            using var firstBinding = _binder.BindToggle("first", first);
            using var secondBinding = _binder.BindToggle("second", second);
            using var groupBinding = _binder.BindToggleGroup("tabs", group);
            Assert.IsTrue(_catalog.TryGet("tabs", out var control));

            var applied = control.TrySetValue(FieldValue.Of("second"), out var error);

            Assert.IsTrue(applied, error);
            Assert.AreSame(second, group.SelectedToggle);
            Assert.IsTrue(second.IsOn);
            Assert.IsFalse(first.IsOn);
        }

        [Test]
        public void GroupControl_TrySetValue_WithAnUnknownId_FailsAndKeepsTheSelection()
        {
            var group = CreateGroup();
            var first = CreateGroupedToggle(group);
            using var firstBinding = _binder.BindToggle("first", first);
            using var groupBinding = _binder.BindToggleGroup("tabs", group);
            group.Select(first);
            Assert.IsTrue(_catalog.TryGet("tabs", out var control));

            var applied = control.TrySetValue(FieldValue.Of("missing"), out _);

            Assert.IsFalse(applied);
            Assert.AreSame(first, group.SelectedToggle);
        }

        [Test]
        public void BindToggleGroup_WithoutAnyBoundMember_Throws()
        {
            var group = CreateGroup();
            CreateGroupedToggle(group);

            Assert.Throws<InvalidOperationException>(() => _binder.BindToggleGroup("tabs", group));
        }

        [Test]
        public void BindingAToggleAfterTheGroup_RefreshesTheGroupOptions()
        {
            var group = CreateGroup();
            var first = CreateGroupedToggle(group);
            var second = CreateGroupedToggle(group);
            using var firstBinding = _binder.BindToggle("first", first);
            using var groupBinding = _binder.BindToggleGroup("tabs", group);
            Assert.AreEqual(new[] { "first" }, ((SelectSpec)Describe("tabs").Spec).Options);

            using var secondBinding = _binder.BindToggle("second", second);

            Assert.AreEqual(new[] { "first", "second" }, ((SelectSpec)Describe("tabs").Spec).Options);
        }

        [Test]
        public void DisposingABinding_UnregistersTheControl()
        {
            var button = CreateButton();
            var binding = _binder.BindButton("ok-button", button);
            Assert.IsTrue(_catalog.TryGet("ok-button", out _));

            binding.Dispose();

            Assert.IsFalse(_catalog.TryGet("ok-button", out _));
            Assert.IsNull(Describe("ok-button"));
        }

        [Test]
        public void DisposingTheBinder_UnregistersEverything()
        {
            var button = CreateButton();
            var toggle = CreateToggle();
            _binder.BindButton("ok-button", button);
            _binder.BindToggle("sound-toggle", toggle);

            _binder.Dispose();

            Assert.IsFalse(_catalog.TryGet("ok-button", out _));
            Assert.IsFalse(_catalog.TryGet("sound-toggle", out _));
        }

        private ControlDescriptor Describe(string id)
        {
            foreach (var descriptor in _catalog.Controls)
            {
                if (descriptor.Id == id)
                {
                    return descriptor;
                }
            }

            return null;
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
    }
}
