using System.Collections.Generic;
using NUnit.Framework;
using R3;
using UnityEngine;

namespace UnityKits.RefinedUGUI.Tests
{
    public class RefinedToggleSurfaceTests
    {
        private readonly List<GameObject> _roots = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var root in _roots)
            {
                Object.Destroy(root);
            }

            _roots.Clear();
        }

        [Test]
        public void IsOn_EmitsCurrentValueThenPerStateChange()
        {
            var toggle = CreateToggle();
            var states = new List<bool>();
            using var subscription = toggle.IsOn.Subscribe(states.Add);

            toggle.SetIsOn(true);
            toggle.SetIsOn(true);
            toggle.SetIsOn(false);

            Assert.AreEqual(new[] { false, true, false }, states);
        }

        [Test]
        public void IsOn_Disposed_StopsEmitting()
        {
            var toggle = CreateToggle();
            var states = new List<bool>();
            var subscription = toggle.IsOn.Subscribe(states.Add);

            toggle.SetIsOn(true);
            subscription.Dispose();
            toggle.SetIsOn(false);

            Assert.AreEqual(new[] { false, true }, states);
        }

        [Test]
        public void SelectedToggleState_EmitsCurrentValueThenNewSelection()
        {
            var group = CreateGroup();
            var first = CreateGroupedToggle(group);
            var second = CreateGroupedToggle(group);
            var selections = new List<RefinedToggle?>();
            using var subscription = group.SelectedToggle.Subscribe(selections.Add);

            group.Select(first);
            group.Select(second);

            Assert.AreEqual(new RefinedToggle?[] { null, first, second }, selections);
        }

        private RefinedToggleGroup CreateGroup()
        {
            var gameObject = new GameObject("ToggleGroup");
            _roots.Add(gameObject);
            return gameObject.AddComponent<RefinedToggleGroup>();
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
    }
}
