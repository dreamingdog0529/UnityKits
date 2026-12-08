using System;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityKits.MasterSerializer.Unity;
using VContainer;

namespace UnityKits.MasterSerializer.VContainer.Tests.EditMode
{
    public sealed class MasterSerializerVContainerEditModeTests
    {
        sealed class FakeDb
        {
            public FakeDb(string text)
            {
                Text = text;
            }

            public string Text { get; }
        }

        sealed class CustomLoader : IMasterDataBinaryLoader
        {
            public ValueTask<byte[]> LoadAsync(string key, CancellationToken cancellationToken = default) =>
                new ValueTask<byte[]>(Encoding.UTF8.GetBytes($"di:{key}"));
        }

        sealed class ContainerRegisteredLoader : IMasterDataBinaryLoader
        {
            public ValueTask<byte[]> LoadAsync(string key, CancellationToken cancellationToken = default) =>
                new ValueTask<byte[]>(Encoding.UTF8.GetBytes($"container:{key}"));
        }

        static FakeDb Parse(byte[] bytes) => new FakeDb(Encoding.UTF8.GetString(bytes));

        [Test]
        public void RegisterMasterData_WithLoaderType_RegistersProviderAndInterfaces()
        {
            var builder = new ContainerBuilder();
            builder.RegisterMasterData(Parse).WithAddress("DiMaster").WithLoader<CustomLoader>();

            using var resolver = builder.Build();
            var concrete = resolver.Resolve<MasterDataProvider<FakeDb>>();
            var generic = resolver.Resolve<IMasterDataProvider<FakeDb>>();
            var untyped = resolver.Resolve<IMasterDataProvider>();

            Assert.That(generic, Is.SameAs(concrete));
            Assert.That(untyped, Is.SameAs(concrete));

            var db = concrete.LoadAsync().GetAwaiter().GetResult();
            Assert.That(db.Text, Is.EqualTo("di:DiMaster"));
        }

        [Test]
        public void RegisterMasterData_WithAddressables_ConfiguresKeyAndLoader()
        {
            var builder = new ContainerBuilder();
            builder.RegisterMasterData(Parse).WithAddressables("AddrMaster");

            using var resolver = builder.Build();
            var provider = resolver.Resolve<IMasterDataProvider<FakeDb>>();

            Assert.That(provider.Key, Is.EqualTo("AddrMaster"));
            Assert.That(provider.IsLoaded, Is.False);
        }

        [Test]
        public void RegisterMasterData_WithDelegateLoader_LoadsFromDelegate()
        {
            var builder = new ContainerBuilder();
            builder
                .RegisterMasterData(Parse)
                .WithKey("DelegateMaster")
                .WithLoader((key, _) => new ValueTask<byte[]>(Encoding.UTF8.GetBytes($"fn:{key}")));

            using var resolver = builder.Build();
            var provider = resolver.Resolve<IMasterDataProvider<FakeDb>>();
            var db = provider.LoadAsync().GetAwaiter().GetResult();

            Assert.That(db.Text, Is.EqualTo("fn:DelegateMaster"));
        }

        [Test]
        public void RegisterMasterData_WithRuntimeSettings_EmptyKey_ThrowsArgumentException()
        {
            var settings = ScriptableObject.CreateInstance<MasterDataRuntimeSettings>();
            try
            {
                var serialized = new SerializedObject(settings);
                serialized.FindProperty("_address")!.stringValue = "   ";
                serialized.ApplyModifiedPropertiesWithoutUndo();

                var builder = new ContainerBuilder();
                var registration = builder.RegisterMasterData(Parse);

                Assert.Throws<ArgumentException>(() => registration.WithRuntimeSettings(settings));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(settings);
            }
        }

        [Test]
        public void RegisterMasterData_ConfigureCallback_OverridesProviderBuilder()
        {
            var fixedUtc = new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);
            var builder = new ContainerBuilder();
            builder
                .RegisterMasterData(Parse)
                .WithBytes(Encoding.UTF8.GetBytes("configured"))
                .Configure(
                    (providerBuilder, _) => providerBuilder.WithKey("ConfiguredKey").WithTimeProvider(() => fixedUtc)
                );

            using var resolver = builder.Build();
            var provider = resolver.Resolve<IMasterDataProvider<FakeDb>>();
            var db = provider.LoadAsync().GetAwaiter().GetResult();

            Assert.That(provider.Key, Is.EqualTo("ConfiguredKey"));
            Assert.That(provider.LastLoadedAtUtc, Is.EqualTo(fixedUtc));
            Assert.That(db.Text, Is.EqualTo("configured"));
        }

        [Test]
        public void RegisterMasterData_WithoutExplicitLoader_ResolvesLoaderFromContainer()
        {
            var builder = new ContainerBuilder();
            builder.Register<IMasterDataBinaryLoader, ContainerRegisteredLoader>(Lifetime.Singleton);
            builder.RegisterMasterData(Parse).WithKey("AutoResolved");

            using var resolver = builder.Build();
            var provider = resolver.Resolve<IMasterDataProvider<FakeDb>>();
            var db = provider.LoadAsync().GetAwaiter().GetResult();

            Assert.That(db.Text, Is.EqualTo("container:AutoResolved"));
        }
    }
}
