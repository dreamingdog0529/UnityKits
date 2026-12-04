using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.RefinedUGUI.Tests
{
    public class RefinedToggleLifecycleTests
    {
        [UnityTest]
        public IEnumerator Destroy_SelectedMember_ClearsSelectionAndUnregisters()
        {
            var groupObject = new GameObject("ToggleGroup");
            var group = groupObject.AddComponent<RefinedToggleGroup>();
            var toggleObject = new GameObject("Toggle");
            var toggle = toggleObject.AddComponent<RefinedToggle>();
            toggle.Group = group;
            var selections = new List<RefinedToggle?>();
            group.SelectedToggle.Skip(1).Subscribe(selections.Add);

            yield return null;

            group.Select(toggle);
            Assert.AreSame(toggle, group.SelectedToggle.CurrentValue);

            Object.Destroy(toggleObject);
            yield return null;

            Assert.IsNull(group.SelectedToggle.CurrentValue);
            Assert.IsEmpty(group.Members);
            Assert.AreEqual(2, selections.Count);
            Assert.IsNull(selections[1]);

            Object.Destroy(groupObject);
        }

        [UnityTest]
        public IEnumerator Destroy_NonSelectedMember_KeepsSelection()
        {
            var groupObject = new GameObject("ToggleGroup");
            var group = groupObject.AddComponent<RefinedToggleGroup>();
            var selectedObject = new GameObject("Toggle");
            var selected = selectedObject.AddComponent<RefinedToggle>();
            selected.Group = group;
            var otherObject = new GameObject("Toggle");
            var other = otherObject.AddComponent<RefinedToggle>();
            other.Group = group;

            yield return null;

            group.Select(selected);

            Object.Destroy(otherObject);
            yield return null;

            Assert.AreSame(selected, group.SelectedToggle.CurrentValue);
            Assert.AreEqual(new[] { selected }, group.Members);

            Object.Destroy(selectedObject);
            Object.Destroy(groupObject);
        }
    }
}
