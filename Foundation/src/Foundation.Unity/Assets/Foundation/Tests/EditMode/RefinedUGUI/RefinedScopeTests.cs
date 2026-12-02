using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using R3;
using UnityEngine;
using VContainer;
using VContainer.Unity;

namespace RefinedUGUI.Tests
{
    public class RefinedScopeTests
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
            var scope = CreateScope();
            var button = CreateChild<RefinedButton>(scope.transform);
            var group = CreateChild<RefinedGroup>(scope.transform);
            var toggleGroup = CreateChild<RefinedToggleGroup>(scope.transform);

            scope.Rebuild();

            Assert.IsTrue(scope.Members.Contains(button));
            Assert.IsTrue(scope.Members.Contains(group));
            Assert.IsTrue(scope.Members.Contains(toggleGroup));
        }

        [Test]
        public void Rebuild_NestedScope_MembersBelongToNearestScope()
        {
            var outer = CreateScope();
            var nested = CreateChild<TestScope>(outer.transform);
            var button = CreateChild<RefinedButton>(nested.transform);

            outer.Rebuild();
            nested.Rebuild();

            Assert.IsFalse(outer.Members.Contains(button));
            Assert.IsTrue(nested.Members.Contains(button));
        }

        [Test]
        public void Rebuild_EmitsStructureChangedOnlyWhenMembershipChanges()
        {
            var scope = CreateScope();
            var emissions = 0;
            using var subscription = scope.StructureChanged.Subscribe(_ =>
            {
                emissions++;
            });

            scope.Rebuild();
            Assert.AreEqual(0, emissions);

            CreateChild<RefinedButton>(scope.transform);
            scope.Rebuild();
            Assert.AreEqual(1, emissions);

            scope.Rebuild();
            Assert.AreEqual(1, emissions);
        }

        [Test]
        public void Rebuild_InjectsSubtreeFromContainer()
        {
            var scope = CreateScope();
            scope.Build();

            var target = CreateChild<InjectTarget>(scope.transform);
            CreateChild<RefinedButton>(scope.transform);
            scope.Rebuild();

            Assert.IsNotNull(target.Service);
            Assert.AreEqual(1, target.ConstructCount);

            scope.Rebuild();
            Assert.AreEqual(1, target.ConstructCount);
        }

        [Test]
        public void Build_ParentsToAncestorLifetimeScopeAndResolvesThroughIt()
        {
            var sceneScope = CreateRoot<ServiceScope>();
            var scope = CreateChild<RefinedScope>(sceneScope.transform);

            sceneScope.Build();
            scope.Build();

            Assert.AreSame(sceneScope, scope.Parent);
            Assert.AreSame(sceneScope.Container.Resolve<TestService>(), scope.Container.Resolve<TestService>());
        }

        [Test]
        public void Build_ScreenRootBesideSceneScope_ParentsThroughSceneRoots()
        {
            var sceneScope = CreateRoot<ServiceScope>();
            var scope = CreateRoot<TestScope>();

            sceneScope.Build();
            scope.Build();

            Assert.AreSame(sceneScope, scope.Parent);
        }

        [Test]
        public void Build_DoesNotParentToSiblingRefinedScope()
        {
            CreateRoot<TestScope>();
            var scope = CreateRoot<TestScope>();

            scope.Build();

            Assert.IsFalse(scope.Parent is RefinedScope);
        }

        private TestScope CreateScope()
        {
            return CreateRoot<TestScope>();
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
