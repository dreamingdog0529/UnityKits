using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using R3;
using UnityEngine;

namespace UnityKits.RefinedUGUI.Tests
{
    public class RefinedStructureTests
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
        public void Rebuild_RegistersMembersInSubtree()
        {
            var structure = CreateRoot<RefinedStructure>();
            var button = CreateChild<RefinedButton>(structure.transform);
            var group = CreateChild<RefinedGroup>(structure.transform);
            var toggleGroup = CreateChild<RefinedToggleGroup>(structure.transform);

            structure.Rebuild();

            Assert.IsTrue(structure.Members.Contains(button));
            Assert.IsTrue(structure.Members.Contains(group));
            Assert.IsTrue(structure.Members.Contains(toggleGroup));
        }

        [Test]
        public void Rebuild_NestedStructure_MembersBelongToNearestStructure()
        {
            var outer = CreateRoot<RefinedStructure>();
            var nested = CreateChild<RefinedStructure>(outer.transform);
            var button = CreateChild<RefinedButton>(nested.transform);

            outer.Rebuild();
            nested.Rebuild();

            Assert.IsFalse(outer.Members.Contains(button));
            Assert.IsTrue(nested.Members.Contains(button));
        }

        [Test]
        public void Rebuild_NestedScope_MembersBelongToNestedSubtree()
        {
            var structure = CreateRoot<RefinedStructure>();
            var scope = CreateChild<RefinedScope>(structure.transform);
            var button = CreateChild<RefinedButton>(scope.transform);

            structure.Rebuild();

            Assert.IsFalse(structure.Members.Contains(button));
        }

        [Test]
        public void Rebuild_EmitsStructureChangedOnlyWhenMembershipChanges()
        {
            var structure = CreateRoot<RefinedStructure>();
            var emissions = 0;
            using var subscription = structure.StructureChanged.Subscribe(_ =>
            {
                emissions++;
            });

            structure.Rebuild();
            Assert.AreEqual(0, emissions);

            CreateChild<RefinedButton>(structure.transform);
            structure.Rebuild();
            Assert.AreEqual(1, emissions);

            structure.Rebuild();
            Assert.AreEqual(1, emissions);
        }

        private T CreateRoot<T>()
            where T : Component
        {
            var gameObject = new GameObject(typeof(T).Name);
            _roots.Add(gameObject);
            return gameObject.AddComponent<T>();
        }

        private T CreateChild<T>(Transform parent)
            where T : Component
        {
            var gameObject = new GameObject(typeof(T).Name);
            gameObject.transform.SetParent(parent);
            return gameObject.AddComponent<T>();
        }
    }
}
