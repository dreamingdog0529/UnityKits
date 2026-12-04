using System;
using System.Collections.Generic;
using NUnit.Framework;
using R3;
using UnityEngine;

namespace UnityKits.RefinedUGUI.Tests
{
    public class RefinedToggleGroupTests
    {
        private readonly List<GameObject> _roots = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var root in _roots)
            {
                UnityEngine.Object.DestroyImmediate(root);
            }

            _roots.Clear();
        }

        [Test]
        public void InitialState_NoMembersNoSelectionAndEmptyNotAllowed()
        {
            var group = CreateGroup();

            Assert.IsEmpty(group.Members);
            Assert.IsNull(group.SelectedToggle.CurrentValue);
            Assert.IsFalse(group.AllowEmptySelection);
        }

        [Test]
        public void Select_Member_SetsSelectionAndNotifiesOncePerChange()
        {
            var group = CreateGroup();
            var toggle = CreateGroupedToggle(group);
            var selections = RecordSelections(group);

            group.Select(toggle);
            Assert.AreSame(toggle, group.SelectedToggle.CurrentValue);
            Assert.IsTrue(toggle.IsOn.CurrentValue);
            Assert.AreEqual(new[] { toggle }, selections);

            group.Select(toggle);
            Assert.AreEqual(new[] { toggle }, selections);
        }

        [Test]
        public void Select_Null_Throws()
        {
            var group = CreateGroup();

            Assert.Throws<ArgumentNullException>(() => group.Select(null!));
        }

        [Test]
        public void Select_NonMember_Throws()
        {
            var group = CreateGroup();
            var outsider = CreateToggle();

            Assert.Throws<ArgumentException>(() => group.Select(outsider));
        }

        [Test]
        public void ClearSelection_NoSelection_DoesNothing()
        {
            var group = CreateGroup(allowEmptySelection: true);
            CreateGroupedToggle(group);
            var selections = RecordSelections(group);

            group.ClearSelection();

            Assert.IsNull(group.SelectedToggle.CurrentValue);
            Assert.IsEmpty(selections);
        }

        [Test]
        public void ClearSelection_EmptyNotAllowed_Refused()
        {
            var group = CreateGroup();
            var toggle = CreateGroupedToggle(group);
            var selections = RecordSelections(group);
            group.Select(toggle);

            group.ClearSelection();

            Assert.AreSame(toggle, group.SelectedToggle.CurrentValue);
            Assert.IsTrue(toggle.IsOn.CurrentValue);
            Assert.AreEqual(new[] { toggle }, selections);
        }

        [Test]
        public void ClearSelection_EmptyAllowed_ClearsAndNotifies()
        {
            var group = CreateGroup(allowEmptySelection: true);
            var toggle = CreateGroupedToggle(group);
            var selections = RecordSelections(group);
            group.Select(toggle);

            group.ClearSelection();

            Assert.IsNull(group.SelectedToggle.CurrentValue);
            Assert.IsFalse(toggle.IsOn.CurrentValue);
            Assert.AreEqual(new RefinedToggle?[] { toggle, null }, selections);
        }

        [Test]
        public void Unregister_SelectedMember_ClearsSelectionAndMemberKeepsItsState()
        {
            var group = CreateGroup();
            var toggle = CreateGroupedToggle(group);
            var selections = RecordSelections(group);
            group.Select(toggle);

            toggle.Group = null;

            Assert.IsEmpty(group.Members);
            Assert.IsNull(group.SelectedToggle.CurrentValue);
            Assert.AreEqual(new RefinedToggle?[] { toggle, null }, selections);
            Assert.IsTrue(toggle.IsOn.CurrentValue);
        }

        [Test]
        public void Unregister_NonSelectedMember_KeepsSelection()
        {
            var group = CreateGroup();
            var selected = CreateGroupedToggle(group);
            var other = CreateGroupedToggle(group);
            var selections = RecordSelections(group);
            group.Select(selected);

            other.Group = null;

            Assert.AreSame(selected, group.SelectedToggle.CurrentValue);
            Assert.AreEqual(new[] { selected }, selections);
            Assert.AreEqual(new[] { selected }, group.Members);
        }

        [Test]
        public void Members_ReflectRegistrationOrder()
        {
            var group = CreateGroup();
            var first = CreateGroupedToggle(group);
            var second = CreateGroupedToggle(group);
            var third = CreateGroupedToggle(group);

            Assert.AreEqual(new[] { first, second, third }, group.Members);
        }

        [Test]
        public void SelectionChange_MemberStateEventsFireBeforeGroupEvent()
        {
            var group = CreateGroup();
            var first = CreateGroupedToggle(group);
            var second = CreateGroupedToggle(group);
            var log = new List<string>();
            first.IsOn.Skip(1).Subscribe(isOn => log.Add(isOn ? "First:On" : "First:Off"));
            second.IsOn.Skip(1).Subscribe(isOn => log.Add(isOn ? "Second:On" : "Second:Off"));
            group
                .SelectedToggle.Skip(1)
                .Subscribe(selected =>
                    log.Add(
                        selected == first ? "Group:First"
                        : selected == second ? "Group:Second"
                        : "Group:None"
                    )
                );

            group.Select(first);
            group.Select(second);

            Assert.AreEqual(new[] { "First:On", "Group:First", "First:Off", "Second:On", "Group:Second" }, log);
        }

        private RefinedToggleGroup CreateGroup(bool allowEmptySelection = false)
        {
            var gameObject = new GameObject("ToggleGroup");
            _roots.Add(gameObject);
            var group = gameObject.AddComponent<RefinedToggleGroup>();
            group.AllowEmptySelection = allowEmptySelection;
            return group;
        }

        private RefinedToggle CreateToggle()
        {
            var gameObject = new GameObject("Toggle");
            _roots.Add(gameObject);
            return gameObject.AddComponent<RefinedToggle>();
        }

        private RefinedToggle CreateGroupedToggle(RefinedToggleGroup group)
        {
            var toggle = CreateToggle();
            toggle.Group = group;
            return toggle;
        }

        private static List<RefinedToggle?> RecordSelections(RefinedToggleGroup group)
        {
            var selections = new List<RefinedToggle?>();
            group.SelectedToggle.Skip(1).Subscribe(selections.Add);
            return selections;
        }
    }
}
