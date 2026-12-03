using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using VContainer;
using VContainer.Unity;

namespace UnityKits.RefinedUGUI.Tests
{
    public class RefinedScopeLifecycleTests
    {
        private readonly List<GameObject> _roots = new();

        private GameObject _eventSystemObject;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _eventSystemObject = new GameObject("EventSystem");
            _eventSystemObject.AddComponent<EventSystem>();
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            foreach (var root in _roots)
            {
                Object.Destroy(root);
            }

            _roots.Clear();
            Object.Destroy(_eventSystemObject);
            yield return null;
        }

        [UnityTest]
        public IEnumerator RuntimeAdd_InjectsRegistersAndNotifies()
        {
            var scope = CreateRoot<TestScope>();
            var structure = scope.gameObject.AddComponent<RefinedStructure>();
            yield return null;

            var emissions = 0;
            var subscription = structure.StructureChanged.Subscribe(_ =>
            {
                emissions++;
            });

            var added = CreateInactiveSubtree(scope.transform, out var target, out var button);
            added.SetActive(true);

            Assert.IsNotNull(target.Service);
            Assert.IsTrue(structure.Members.Contains(button));
            Assert.AreEqual(1, emissions);
            subscription.Dispose();
        }

        [UnityTest]
        public IEnumerator RuntimeAdd_DeepUnderIntermediate_InjectsAndRegisters()
        {
            var scope = CreateRoot<TestScope>();
            var structure = scope.gameObject.AddComponent<RefinedStructure>();
            var container = new GameObject("Container");
            container.transform.SetParent(scope.transform);
            yield return null;

            var added = CreateInactiveSubtree(container.transform, out var target, out var button);
            added.SetActive(true);

            Assert.IsNotNull(target.Service);
            Assert.IsTrue(structure.Members.Contains(button));
        }

        [UnityTest]
        public IEnumerator Removal_UnregistersAndNotifies()
        {
            var scope = CreateRoot<TestScope>();
            var structure = scope.gameObject.AddComponent<RefinedStructure>();
            yield return null;

            var emissions = 0;
            var subscription = structure.StructureChanged.Subscribe(_ =>
            {
                emissions++;
            });

            var added = CreateInactiveSubtree(scope.transform, out _, out var button);
            added.SetActive(true);
            yield return null;
            Assert.IsTrue(structure.Members.Contains(button));

            var emissionsBeforeRemoval = emissions;
            Object.Destroy(added);
            yield return null;
            yield return null;

            Assert.IsFalse(structure.Members.Contains(button));
            Assert.Greater(emissions, emissionsBeforeRemoval);
            subscription.Dispose();
        }

        [UnityTest]
        public IEnumerator GroupInsertedAboveMembers_RefreshesTheirHierarchyState()
        {
            var scope = CreateRoot<RefinedScope>();
            var structure = scope.gameObject.AddComponent<RefinedStructure>();
            var holder = new GameObject("Holder");
            holder.transform.SetParent(scope.transform);
            var wrapper = new GameObject("Wrapper");
            wrapper.transform.SetParent(holder.transform);
            var buttonObject = new GameObject("Button");
            buttonObject.transform.SetParent(wrapper.transform);
            var button = buttonObject.AddComponent<RefinedButton>();
            yield return null;

            Assert.IsTrue(button.IsInteractableInHierarchy.CurrentValue);

            var groupObject = new GameObject("Group");
            var group = groupObject.AddComponent<RefinedGroup>();
            group.Interactable = false;
            groupObject.transform.SetParent(holder.transform);
            wrapper.transform.SetParent(groupObject.transform);
            yield return null;

            Assert.IsFalse(button.IsInteractableInHierarchy.CurrentValue);
            Assert.IsTrue(structure.Members.Contains(group));
        }

        [UnityTest]
        public IEnumerator ScreenRoot_ResolvesSceneRegisteredService()
        {
            var sceneScope = CreateRoot<ServiceScope>();
            var screenScope = CreateRoot<RefinedScope>();
            var targetObject = new GameObject("Target");
            var target = targetObject.AddComponent<InjectTarget>();
            targetObject.transform.SetParent(screenScope.transform);
            yield return null;

            Assert.AreSame(sceneScope, screenScope.Parent);
            Assert.IsNotNull(target.Service);
            Assert.AreSame(sceneScope.Container.Resolve<TestService>(), target.Service);
        }

        [UnityTest]
        public IEnumerator NestedScope_RuntimeAdd_InjectsFromNestedContainer()
        {
            var outer = CreateRoot<RefinedScope>();
            var outerStructure = outer.gameObject.AddComponent<RefinedStructure>();
            var nestedObject = new GameObject("Nested");
            nestedObject.transform.SetParent(outer.transform);
            var nested = nestedObject.AddComponent<TestScope>();
            var nestedStructure = nestedObject.AddComponent<RefinedStructure>();
            yield return null;

            var added = CreateInactiveSubtree(nested.transform, out var target, out var button);
            added.SetActive(true);

            Assert.IsNotNull(target.Service);
            Assert.IsTrue(nestedStructure.Members.Contains(button));
            Assert.IsFalse(outerStructure.Members.Contains(button));
        }

        [UnityTest]
        public IEnumerator Navigation_StaysWithinScope()
        {
            var scopeA = CreateRoot<RefinedScope>();
            scopeA.gameObject.AddComponent<RefinedStructure>();
            var left = CreatePressable(scopeA.transform, "Left", new Vector3(0f, 0f, 0f));
            var right = CreatePressable(scopeA.transform, "Right", new Vector3(2f, 0f, 0f));
            var scopeB = CreateRoot<RefinedScope>();
            scopeB.gameObject.AddComponent<RefinedStructure>();
            CreatePressable(scopeB.transform, "Other", new Vector3(1f, 0f, 0f));
            yield return null;

            EventSystem.current.SetSelectedGameObject(left.gameObject);
            var eventData = new AxisEventData(EventSystem.current) { moveDir = MoveDirection.Right };
            ((IMoveHandler)left).OnMove(eventData);

            Assert.AreEqual(right.gameObject, EventSystem.current.currentSelectedGameObject);
        }

        private GameObject CreateInactiveSubtree(Transform parent, out InjectTarget target, out RefinedButton button)
        {
            var added = new GameObject("Added");
            added.SetActive(false);
            target = added.AddComponent<InjectTarget>();
            button = added.AddComponent<RefinedButton>();
            added.transform.SetParent(parent);
            return added;
        }

        private Pressable CreatePressable(Transform parent, string name, Vector3 position)
        {
            var gameObject = new GameObject(name);
            gameObject.transform.position = position;
            gameObject.transform.SetParent(parent);
            return gameObject.AddComponent<RefinedButton>();
        }

        private T CreateRoot<T>()
            where T : Component
        {
            var gameObject = new GameObject(typeof(T).Name);
            _roots.Add(gameObject);
            return gameObject.AddComponent<T>();
        }

        private sealed class TestService { }

        private sealed class TestScope : RefinedScope
        {
            protected override void ConfigureScope(IContainerBuilder builder)
            {
                builder.Register<TestService>(Lifetime.Singleton);
            }
        }

        private sealed class ServiceScope : LifetimeScope
        {
            protected override void Configure(IContainerBuilder builder)
            {
                builder.Register<TestService>(Lifetime.Singleton);
            }
        }

        private sealed class InjectTarget : MonoBehaviour
        {
            public TestService Service { get; private set; }

            public int ConstructCount { get; private set; }

            [Inject]
            public void Construct(TestService service)
            {
                Service = service;
                ConstructCount++;
            }
        }
    }
}
