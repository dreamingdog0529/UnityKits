using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using UnityEngine;
using VContainer;

namespace UnityKits.Audio.Tests.EditMode.VContainer
{
    [AudioChannels]
    public sealed partial class VContainerEditModeAudioChannels
    {
        public sealed partial class GeneralChannel
        {
            public sealed partial class BgmChannel { }
        }
    }

    public sealed class AudioVContainerEditModeTests
    {
        private const float Delta = 0.0001f;
        private static readonly string[] _expectedOrder = { "first", "second" };

        private sealed class StubResourceLoader : IAudioResourceLoader
        {
            public ValueTask<AudioResourceLease> LoadAsync(
                string address,
                CancellationToken cancellationToken = default
            ) => throw new NotSupportedException();
        }

        [Test]
        public void RegisterAudio_ResolvesSingletonAsSelfInterfaceAndChannels_WithConfigOrdering()
        {
            var loader = new StubResourceLoader();
            var order = new List<string>();
            var builder = new ContainerBuilder();
            builder
                .RegisterAudio<VContainerEditModeAudioChannels>()
                .WithPooledSourceCount(4)
                .WithDontDestroyOnLoad(false)
                .WithResourceLoader(loader)
                .WithMixerGroup(c => c.General.Bgm, null)
                .WithLogger(NullLogger.Instance)
                .Configure(a =>
                {
                    order.Add("first");
                    a.Channels.General.Bgm.SetVolume(0.5f);
                })
                .Configure(a =>
                {
                    order.Add("second");
                    a.Channels.General.Bgm.SetPitch(1.25f);
                });

            using var container = builder.Build();
            var concrete = container.Resolve<Audio<VContainerEditModeAudioChannels>>();
            var iface = container.Resolve<IAudio<VContainerEditModeAudioChannels>>();
            var channels = container.Resolve<VContainerEditModeAudioChannels>();

            Assert.That(iface, Is.SameAs(concrete));
            Assert.That(channels, Is.SameAs(concrete.Channels));
            Assert.That(order, Is.EqualTo(_expectedOrder));
            Assert.That(channels.General.Bgm.Volume, Is.EqualTo(0.5f).Within(Delta));
            Assert.That(channels.General.Bgm.Pitch, Is.EqualTo(1.25f).Within(Delta));
            Assert.That(((UnityAudioBackend)concrete.Backend).PooledSources.Count, Is.EqualTo(4));
        }

        [Test]
        public void RegisterAudio_ResolvesResourceLoaderFromContainerAndFactory()
        {
            var loader = new StubResourceLoader();
            var builder = new ContainerBuilder();
            builder.RegisterInstance<IAudioResourceLoader>(loader);
            builder
                .RegisterAudio<VContainerEditModeAudioChannels>()
                .WithDontDestroyOnLoad(false)
                .WithResourceLoader(r => r.Resolve<IAudioResourceLoader>());

            using var container = builder.Build();
            var audio = container.Resolve<IAudio<VContainerEditModeAudioChannels>>();
            Assert.That(audio, Is.Not.Null);
        }

        private sealed class StubPositionSource : IAudioPositionSource
        {
            public bool TryGetPosition(out AudioPosition position)
            {
                position = AudioPosition.Zero;
                return true;
            }
        }

        [Test]
        public void RegisterAudio_ConfiguresListenerPositionSourceAndTransform()
        {
            var loader = new StubResourceLoader();
            var builderWithSource = new ContainerBuilder();
            builderWithSource
                .RegisterAudio<VContainerEditModeAudioChannels>()
                .WithDontDestroyOnLoad(false)
                .WithResourceLoader(loader)
                .WithListenerPositionSource(new StubPositionSource());

            using (var container = builderWithSource.Build())
            {
                Assert.That(container.Resolve<IAudio<VContainerEditModeAudioChannels>>(), Is.Not.Null);
            }

            var listenerObject = new GameObject("VContainerTestListener");
            try
            {
                var builderWithTransform = new ContainerBuilder();
                builderWithTransform
                    .RegisterAudio<VContainerEditModeAudioChannels>()
                    .WithDontDestroyOnLoad(false)
                    .WithResourceLoader(loader)
                    .WithListenerTransform(listenerObject.transform);

                using var container = builderWithTransform.Build();
                Assert.That(container.Resolve<IAudio<VContainerEditModeAudioChannels>>(), Is.Not.Null);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(listenerObject);
            }
        }

        [Test]
        public void RegisterAudio_ValidatesArguments()
        {
            IContainerBuilder? nullBuilder = null;
            Assert.That(
                () => nullBuilder!.RegisterAudio<VContainerEditModeAudioChannels>(),
                Throws.TypeOf<ArgumentNullException>()
            );

            var builder = new ContainerBuilder();
            var reg = builder.RegisterAudio<VContainerEditModeAudioChannels>();

            Assert.That(() => reg.WithPooledSourceCount(0), Throws.TypeOf<ArgumentOutOfRangeException>());
            Assert.That(
                () => reg.WithResourceLoader((IAudioResourceLoader)null!),
                Throws.TypeOf<ArgumentNullException>()
            );
            Assert.That(
                () => reg.WithResourceLoader((Func<IObjectResolver, IAudioResourceLoader>)null!),
                Throws.TypeOf<ArgumentNullException>()
            );
            Assert.That(() => reg.WithMixerGroup(null!, null), Throws.TypeOf<ArgumentNullException>());
            Assert.That(reg.WithListenerPositionSource(null), Is.SameAs(reg));
            Assert.That(reg.WithListenerTransform(null), Is.SameAs(reg));
            Assert.That(() => reg.Configure(null!), Throws.TypeOf<ArgumentNullException>());
        }
    }
}
