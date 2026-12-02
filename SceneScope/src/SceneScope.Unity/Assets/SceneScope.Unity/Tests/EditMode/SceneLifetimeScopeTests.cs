using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using VContainer;

namespace UnityKits.SceneScope.Tests.EditMode
{
    public class SceneLifetimeScopeTests
    {
        sealed class PlainScope : SceneLifetimeScope
        {
            public IObjectResolver BuildContainerForTest()
            {
                var builder = new ContainerBuilder();
                Configure(builder);
                return builder.Build();
            }
        }

        sealed class OrderRecordingScope : SceneLifetimeScope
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
    }
}
