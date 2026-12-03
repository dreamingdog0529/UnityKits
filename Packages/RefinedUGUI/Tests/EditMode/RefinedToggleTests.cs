using System.Collections.Generic;
using NUnit.Framework;
using R3;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;

namespace UnityKits.RefinedUGUI.Tests
{
    public class RefinedToggleTests
    {
        private readonly List<GameObject> _roots = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var root in _roots)
            {
                Object.DestroyImmediate(root);
            }

            _roots.Clear();
        }

        [Test]
        public void InitialState_IsOffAndUngrouped()
        {
            var toggle = CreateToggle();

            Assert.IsFalse(toggle.IsOn.CurrentValue);
            Assert.IsNull(toggle.Group);
        }

        [Test]
        public void Click_Ungrouped_TogglesOnAndOff()
        {
            var toggle = CreateToggle();
            var states = RecordStates(toggle);

            Click(toggle);
            Assert.IsTrue(toggle.IsOn.CurrentValue);
            Assert.AreEqual(new[] { true }, states);

            Click(toggle);
            Assert.IsFalse(toggle.IsOn.CurrentValue);
            Assert.AreEqual(new[] { true, false }, states);
        }

        [Test]
        public void SetIsOn_Ungrouped_NotifiesOncePerActualChange()
        {
            var toggle = CreateToggle();
            var states = RecordStates(toggle);

            toggle.SetIsOn(true);
            toggle.SetIsOn(true);
            Assert.AreEqual(new[] { true }, states);

            toggle.SetIsOn(false);
            Assert.AreEqual(new[] { true, false }, states);
        }

        [Test]
        public void Click_Grouped_SelectsAndNotifiesGroup()
        {
            var group = CreateGroup();
            var toggle = CreateGroupedToggle(group);
            var selections = RecordSelections(group);
            var states = RecordStates(toggle);

            Click(toggle);

            Assert.IsTrue(toggle.IsOn.CurrentValue);
            Assert.AreSame(toggle, group.SelectedToggle.CurrentValue);
            Assert.AreEqual(new[] { toggle }, selections);
            Assert.AreEqual(new[] { true }, states);
        }

        [Test]
        public void Click_OtherMember_MovesSelection()
        {
            var group = CreateGroup();
            var first = CreateGroupedToggle(group);
            var second = CreateGroupedToggle(group);
            var selections = RecordSelections(group);
            var firstStates = RecordStates(first);
            var secondStates = RecordStates(second);

            Click(first);
            Click(second);

            Assert.IsFalse(first.IsOn.CurrentValue);
            Assert.IsTrue(second.IsOn.CurrentValue);
            Assert.AreSame(second, group.SelectedToggle.CurrentValue);
            Assert.AreEqual(new[] { first, second }, selections);
            Assert.AreEqual(new[] { true, false }, firstStates);
            Assert.AreEqual(new[] { true }, secondStates);
        }

        [Test]
        public void Click_SelectedMember_EmptyNotAllowed_KeepsSelection()
        {
            var group = CreateGroup();
            var toggle = CreateGroupedToggle(group);
            var selections = RecordSelections(group);
            var states = RecordStates(toggle);

            Click(toggle);
            Click(toggle);

            Assert.IsTrue(toggle.IsOn.CurrentValue);
            Assert.AreSame(toggle, group.SelectedToggle.CurrentValue);
            Assert.AreEqual(new[] { toggle }, selections);
            Assert.AreEqual(new[] { true }, states);
        }

        [Test]
        public void Click_SelectedMember_EmptyAllowed_ClearsSelection()
        {
            var group = CreateGroup(allowEmptySelection: true);
            var toggle = CreateGroupedToggle(group);
            var selections = RecordSelections(group);
            var states = RecordStates(toggle);

            Click(toggle);
            Click(toggle);

            Assert.IsFalse(toggle.IsOn.CurrentValue);
            Assert.IsNull(group.SelectedToggle.CurrentValue);
            Assert.AreEqual(new[] { toggle, null }, selections);
            Assert.AreEqual(new[] { true, false }, states);
        }

        [Test]
        public void SetIsOnTrue_Grouped_RoutesThroughGroup()
        {
            var group = CreateGroup();
            var first = CreateGroupedToggle(group);
            var second = CreateGroupedToggle(group);

            first.SetIsOn(true);
            Assert.AreSame(first, group.SelectedToggle.CurrentValue);

            second.SetIsOn(true);
            Assert.IsFalse(first.IsOn.CurrentValue);
            Assert.IsTrue(second.IsOn.CurrentValue);
            Assert.AreSame(second, group.SelectedToggle.CurrentValue);
        }

        [Test]
        public void SetIsOnFalse_Selected_EmptyNotAllowed_Refused()
        {
            var group = CreateGroup();
            var toggle = CreateGroupedToggle(group);
            var selections = RecordSelections(group);
            var states = RecordStates(toggle);

            toggle.SetIsOn(true);
            toggle.SetIsOn(false);

            Assert.IsTrue(toggle.IsOn.CurrentValue);
            Assert.AreSame(toggle, group.SelectedToggle.CurrentValue);
            Assert.AreEqual(new[] { toggle }, selections);
            Assert.AreEqual(new[] { true }, states);
        }

        [Test]
        public void SetIsOnFalse_Selected_EmptyAllowed_ClearsSelection()
        {
            var group = CreateGroup(allowEmptySelection: true);
            var toggle = CreateGroupedToggle(group);
            var selections = RecordSelections(group);

            toggle.SetIsOn(true);
            toggle.SetIsOn(false);

            Assert.IsFalse(toggle.IsOn.CurrentValue);
            Assert.IsNull(group.SelectedToggle.CurrentValue);
            Assert.AreEqual(new[] { toggle, null }, selections);
        }

        [Test]
        public void GroupAssignment_MovesMembershipAndClearsOldSelection()
        {
            var firstGroup = CreateGroup();
            var secondGroup = CreateGroup();
            var toggle = CreateGroupedToggle(firstGroup);
            var firstSelections = RecordSelections(firstGroup);

            toggle.SetIsOn(true);
            toggle.Group = secondGroup;

            Assert.IsEmpty(firstGroup.Members);
            Assert.IsNull(firstGroup.SelectedToggle.CurrentValue);
            Assert.AreEqual(new[] { toggle, null }, firstSelections);
            Assert.AreEqual(new[] { toggle }, secondGroup.Members);
            Assert.AreSame(toggle, secondGroup.SelectedToggle.CurrentValue);
        }

        [Test]
        public void RegisterWhileOn_TakesSelectionFromCurrentMember()
        {
            var group = CreateGroup();
            var current = CreateGroupedToggle(group);
            current.SetIsOn(true);

            var newcomer = CreateToggle();
            newcomer.SetIsOn(true);
            newcomer.Group = group;

            Assert.IsFalse(current.IsOn.CurrentValue);
            Assert.IsTrue(newcomer.IsOn.CurrentValue);
            Assert.AreSame(newcomer, group.SelectedToggle.CurrentValue);
        }

        [Test]
        public void SerializedGroupAndOn_RegistersAtAwakeAndTakesSelection()
        {
            var group = CreateGroup();
            var current = CreateGroupedToggle(group);
            current.SetIsOn(true);

            var gameObject = new GameObject("Toggle");
            _roots.Add(gameObject);
            var toggle = gameObject.AddComponent<TestToggle>();
            var serialized = new SerializedObject(toggle);
            serialized.FindProperty("_group").objectReferenceValue = group;
            serialized.FindProperty("_isOn").boolValue = true;
            serialized.ApplyModifiedPropertiesWithoutUndo();

            toggle.InvokeAwake();

            Assert.AreEqual(2, group.Members.Count);
            Assert.AreSame(toggle, group.Members[1]);
            Assert.IsFalse(current.IsOn.CurrentValue);
            Assert.AreSame(toggle, group.SelectedToggle.CurrentValue);
        }

        [Test]
        public void NonInteractableMember_CannotTakeSelectionByClick_ButSelectWorks()
        {
            var group = CreateGroup();
            var toggle = CreateGroupedToggle(group);
            toggle.IsInteractable = false;

            Click(toggle);
            Assert.IsFalse(toggle.IsOn.CurrentValue);
            Assert.IsNull(group.SelectedToggle.CurrentValue);

            group.Select(toggle);
            Assert.IsTrue(toggle.IsOn.CurrentValue);
            Assert.AreSame(toggle, group.SelectedToggle.CurrentValue);
        }

        [Test]
        public void SelectedMemberBecomesNonInteractable_KeepsSelection()
        {
            var group = CreateGroup();
            var toggle = CreateGroupedToggle(group);
            toggle.SetIsOn(true);

            toggle.IsInteractable = false;

            Assert.IsTrue(toggle.IsOn.CurrentValue);
            Assert.AreSame(toggle, group.SelectedToggle.CurrentValue);
        }

        [Test]
        public void MemberUnderNonInteractableRefinedGroup_CannotTakeSelectionByClick_ButSelectWorks()
        {
            var group = CreateGroup();
            var refinedGroup = CreateRefinedGroupParent();
            var toggle = CreateGroupedToggle(group, refinedGroup.transform);
            refinedGroup.Interactable = false;

            Click(toggle);
            Assert.IsFalse(toggle.IsOn.CurrentValue);
            Assert.IsNull(group.SelectedToggle.CurrentValue);

            group.Select(toggle);
            Assert.IsTrue(toggle.IsOn.CurrentValue);
            Assert.AreSame(toggle, group.SelectedToggle.CurrentValue);
        }

        [Test]
        public void MemberUnderBlockingRefinedGroup_CannotTakeSelectionByClick()
        {
            var group = CreateGroup();
            var refinedGroup = CreateRefinedGroupParent();
            var toggle = CreateGroupedToggle(group, refinedGroup.transform);
            refinedGroup.BlocksRaycasts = false;

            Click(toggle);

            Assert.IsFalse(toggle.IsOn.CurrentValue);
            Assert.IsNull(group.SelectedToggle.CurrentValue);
        }

        private sealed class TestToggle : RefinedToggle
        {
            public void InvokeAwake()
            {
                Awake();
            }
        }

        private RefinedToggleGroup CreateGroup(bool allowEmptySelection = false)
        {
            var gameObject = new GameObject("ToggleGroup");
            _roots.Add(gameObject);
            var group = gameObject.AddComponent<RefinedToggleGroup>();
            group.AllowEmptySelection = allowEmptySelection;
            return group;
        }

        private RefinedGroup CreateRefinedGroupParent()
        {
            var gameObject = new GameObject("RefinedGroup");
            _roots.Add(gameObject);
            return gameObject.AddComponent<RefinedGroup>();
        }

        private RefinedToggle CreateToggle()
        {
            var gameObject = new GameObject("Toggle");
            _roots.Add(gameObject);
            return gameObject.AddComponent<RefinedToggle>();
        }

        private RefinedToggle CreateGroupedToggle(RefinedToggleGroup group, Transform parent = null)
        {
            var gameObject = new GameObject("Toggle");
            if (parent == null)
            {
                _roots.Add(gameObject);
            }
            else
            {
                gameObject.transform.SetParent(parent);
            }

            var toggle = gameObject.AddComponent<RefinedToggle>();
            toggle.Group = group;
            return toggle;
        }

        private static List<bool> RecordStates(RefinedToggle toggle)
        {
            var states = new List<bool>();
            toggle.IsOn.Skip(1).Subscribe(states.Add);
            return states;
        }

        private static List<RefinedToggle> RecordSelections(RefinedToggleGroup group)
        {
            var selections = new List<RefinedToggle>();
            group.SelectedToggle.Skip(1).Subscribe(selections.Add);
            return selections;
        }

        private static void Click(RefinedToggle toggle)
        {
            ((IPointerEnterHandler)toggle).OnPointerEnter(new PointerEventData(null));
            ((IPointerDownHandler)toggle).OnPointerDown(new PointerEventData(null));
            ((IPointerUpHandler)toggle).OnPointerUp(new PointerEventData(null));
        }
    }
}
