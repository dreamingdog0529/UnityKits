using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using VContainer;
using Object = UnityEngine.Object;

namespace UnityKits.Navigation.Tests.EditMode
{
    public class SceneLifetimeScopeTests
    {
        private sealed class SampleRoute : ScreenRoute { }

        private sealed class SampleScreen : Screen<SampleRoute> { }

        private sealed class PlainScope : SceneLifetimeScope
        {
            public IObjectResolver BuildContainerForTest()
            {
                var builder = new ContainerBuilder();
                Configure(builder);
                return builder.Build();
            }
        }

        private sealed class OrderRecordingScope : SceneLifetimeScope
        {
            public List<string> Calls { get; } = new();

            protected override void RegisterEntrypoint(IContainerBuilder builder) => Calls.Add("RegisterEntrypoint");

            protected override void ConfigureScene(IContainerBuilder builder) => Calls.Add("ConfigureScene");

            public void BuildContainerForTest()
            {
                var builder = new ContainerBuilder();
                Configure(builder);
                builder.Build();
            }
        }

        private sealed class RegisteredScreensScope : SceneLifetimeScope
        {
            protected override void ConfigureScene(IContainerBuilder builder)
            {
                RegisterScreens(builder, new[] { ScreenRegistration.FromFactory<SampleRoute>(_ => UniTask.FromResult<Screen<SampleRoute>>(new SampleScreen())) });
            }

            public IObjectResolver BuildContainerForTest()
            {
                var builder = new ContainerBuilder();
                Configure(builder);
                return builder.Build();
            }
        }

        private sealed class AttachedNavigatorScope : SceneLifetimeScope
        {
            public IScreenNavigator NavigatorToAttach { get; set; } = null!;

            protected override void ConfigureScene(IContainerBuilder builder)
            {
                AttachScreenNavigator(builder, _ => NavigatorToAttach);
            }

            public IObjectResolver BuildContainerForTest()
            {
                var builder = new ContainerBuilder();
                Configure(builder);
                return builder.Build();
            }
        }

        private sealed class SampleAsyncCleanup : IUniTaskAsyncDisposable
        {
            public UniTask DisposeAsync() => UniTask.CompletedTask;
        }

        private sealed class AsyncCleanupScope : SceneLifetimeScope
        {
            public SampleAsyncCleanup FactoryInstance { get; } = new();

            protected override void ConfigureScene(IContainerBuilder builder)
            {
                builder.Register<SampleAsyncCleanup>(Lifetime.Singleton);
                RegisterAsyncCleanup<SampleAsyncCleanup>(builder);
                RegisterAsyncCleanup(builder, _ => FactoryInstance);
            }

            public IObjectResolver BuildContainerForTest()
            {
                var builder = new ContainerBuilder();
                Configure(builder);
                return builder.Build();
            }
        }

        private sealed class UnattachedNavigatorScope : SceneLifetimeScope
        {
            public IScreenNavigator NavigatorInstance { get; set; } = null!;

            protected override void ConfigureScene(IContainerBuilder builder)
            {
                builder.RegisterInstance(NavigatorInstance);
            }

            public IObjectResolver BuildContainerForTest()
            {
                var builder = new ContainerBuilder();
                Configure(builder);
                return builder.Build();
            }
        }

        [Test]
        public void Default_RegistersNoEntrypoint()
        {
            var gameObject = new GameObject("PlainScope");
            try
            {
                var scope = gameObject.AddComponent<PlainScope>();

                var resolver = scope.BuildContainerForTest();

                Assert.IsNull(resolver.ResolveOrDefault<SceneEntrypoint>());
            }
            finally
            {
                Object.DestroyImmediate(gameObject);
            }
        }

        [Test]
        public void ConfigureScene_RunsAfterRegisterEntrypoint()
        {
            var gameObject = new GameObject("OrderRecordingScope");
            try
            {
                var scope = gameObject.AddComponent<OrderRecordingScope>();
                scope.Calls.Clear();

                scope.BuildContainerForTest();

                Assert.AreEqual(new[] { "RegisterEntrypoint", "ConfigureScene" }, scope.Calls.ToArray());
            }
            finally
            {
                Object.DestroyImmediate(gameObject);
            }
        }

        [Test]
        public void RegisterScreens_RegistersAndAttachesScreenNavigator()
        {
            var gameObject = new GameObject("RegisteredScreensScope");
            try
            {
                var scope = gameObject.AddComponent<RegisteredScreensScope>();
                var resolver = scope.BuildContainerForTest();

                var asInterface = resolver.Resolve<IScreenNavigator>();
                var asSelf = resolver.Resolve<ScreenNavigator>();
                var attached = resolver.ResolveOrDefault<AttachedScreenNavigator>();

                Assert.AreSame(asInterface, asSelf);
                Assert.NotNull(attached);
                Assert.AreSame(asInterface, attached!.Navigator);

                asSelf.DisposeAsync().GetAwaiter().GetResult();
            }
            finally
            {
                Object.DestroyImmediate(gameObject);
            }
        }

        [Test]
        public void AttachScreenNavigator_RegistersAndAttachesCustomNavigator()
        {
            var gameObject = new GameObject("AttachedNavigatorScope");
            var custom = new ScreenNavigator(Array.Empty<ScreenRegistration>());
            try
            {
                var scope = gameObject.AddComponent<AttachedNavigatorScope>();
                scope.NavigatorToAttach = custom;
                var resolver = scope.BuildContainerForTest();

                Assert.AreSame(custom, resolver.Resolve<IScreenNavigator>());
                var attached = resolver.ResolveOrDefault<AttachedScreenNavigator>();
                Assert.NotNull(attached);
                Assert.AreSame(custom, attached!.Navigator);
            }
            finally
            {
                custom.DisposeAsync().GetAwaiter().GetResult();
                Object.DestroyImmediate(gameObject);
            }
        }

        [Test]
        public void RawContainerRegistration_DoesNotImplicitlyAttachScreenNavigator()
        {
            var gameObject = new GameObject("UnattachedNavigatorScope");
            var custom = new ScreenNavigator(Array.Empty<ScreenRegistration>());
            try
            {
                var scope = gameObject.AddComponent<UnattachedNavigatorScope>();
                scope.NavigatorInstance = custom;
                var resolver = scope.BuildContainerForTest();

                Assert.AreSame(custom, resolver.Resolve<IScreenNavigator>());
                Assert.IsNull(resolver.ResolveOrDefault<AttachedScreenNavigator>());
            }
            finally
            {
                custom.DisposeAsync().GetAwaiter().GetResult();
                Object.DestroyImmediate(gameObject);
            }
        }

        [Test]
        public void RegisterAsyncCleanup_ResolvesRegisteredCleanupsInRegistrationOrder()
        {
            var gameObject = new GameObject("AsyncCleanupScope");
            try
            {
                var scope = gameObject.AddComponent<AsyncCleanupScope>();
                var resolver = scope.BuildContainerForTest();

                var cleanups = scope.ResolveAsyncCleanups(resolver);

                Assert.AreEqual(2, cleanups.Count);
                Assert.AreSame(resolver.Resolve<SampleAsyncCleanup>(), cleanups[0]);
                Assert.AreSame(scope.FactoryInstance, cleanups[1]);
            }
            finally
            {
                Object.DestroyImmediate(gameObject);
            }
        }
    }
}
