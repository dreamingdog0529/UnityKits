using System.Collections.Generic;
using NUnit.Framework;
using R3;
using UnityEngine;

namespace RefinedUGUI.Tests
{
    public class RefinedToggleAdapterTests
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
        public void OnIsOnChangedAsObservable_EmitsPerStateChange()
        {
            var toggle = CreateToggle();
            var states = new List<bool>();
            using var subscription = toggle.OnIsOnChangedAsObservable().Subscribe(states.Add);

            toggle.IsOn = true;
            toggle.IsOn = true;
            toggle.IsOn = false;

            Assert.AreEqual(new[] { true, false }, states);
        }

        [Test]
        public void OnIsOnChangedAsObservable_Disposed_StopsEmitting()
        {
            var toggle = CreateToggle();
            var states = new List<bool>();
            var subscription = toggle.OnIsOnChangedAsObservable().Subscribe(states.Add);

            toggle.IsOn = true;
            subscription.Dispose();
            toggle.IsOn = false;

            Assert.AreEqual(new[] { true }, states);
        }

        [Test]
        public void OnSelectionChangedAsObservable_EmitsNewSelection()
        {
            var group = CreateGroup();
            var first = CreateGroupedToggle(group);
            var second = CreateGroupedToggle(group);
            var selections = new List<RefinedToggle>();
            using var subscription = group.OnSelectionChangedAsObservable().Subscribe(selections.Add);

            group.Select(first);
            group.Select(second);

            Assert.AreEqual(new[] { first, second }, selections);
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
