using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using NUnit.Framework;
using R3;

namespace UnityKits.MasterSerializer.R3.Tests.EditMode
{
    public sealed class MasterSerializerR3EditModeTests
    {
        sealed class FakeDb
        {
            public FakeDb(string text)
            {
                Text = text;
            }

            public string Text { get; }
        }

        static FakeDb Parse(byte[] bytes) => new FakeDb(Encoding.UTF8.GetString(bytes));

        [Test]
        public void ObserveIsLoaded_ReplaysInitialStateAndTracksLoadUnload()
        {
            using var provider = MasterDataProvider.Create(Parse).WithBytes(Encoding.UTF8.GetBytes("r3-data")).Build();

            var states = new List<bool>();
            using var subscription = provider.ObserveIsLoaded().Subscribe(v => states.Add(v));

            _ = provider.LoadAsync().GetAwaiter().GetResult();
            provider.Unload();

            Assert.That(states, Is.EqualTo(new[] { false, true, false }));
        }

        [Test]
        public void ObserveDatabase_ReplaysLoadedValueAndEmitsOnReload()
        {
            var version = 0;
            using var provider = MasterDataProvider
                .Create(Parse)
                .WithLoader(
                    (_, _) =>
                    {
                        version++;
                        return new ValueTask<byte[]>(Encoding.UTF8.GetBytes($"v{version}"));
                    }
                )
                .Build();

            _ = provider.LoadAsync().GetAwaiter().GetResult();

            var values = new List<string>();
            using var subscription = provider.ObserveDatabase().Subscribe(db => values.Add(db.Text));

            _ = provider.ReloadAsync().GetAwaiter().GetResult();

            Assert.That(values, Is.EqualTo(new[] { "v1", "v2" }));
        }

        [Test]
        public void TakeOne_DetachesSynchronouslyOnReplay()
        {
            using var provider = MasterDataProvider
                .Create(Parse)
                .WithBytes(Encoding.UTF8.GetBytes("sync-detach"))
                .Build();

            var isLoadedValues = new List<bool>();
            using var isLoadedSub = provider.ObserveIsLoaded().Take(1).Subscribe(v => isLoadedValues.Add(v));

            _ = provider.LoadAsync().GetAwaiter().GetResult();

            var dbValues = new List<string>();
            using var dbSub = provider.ObserveDatabase().Take(1).Subscribe(db => dbValues.Add(db.Text));

            _ = provider.ReloadAsync().GetAwaiter().GetResult();
            provider.Unload();

            Assert.That(isLoadedValues, Is.EqualTo(new[] { false }));
            Assert.That(dbValues, Is.EqualTo(new[] { "sync-detach" }));
        }

        [Test]
        public void ObserveLoadFailed_EmitsWhenLoaderThrows()
        {
            using var provider = MasterDataProvider
                .Create(Parse)
                .WithKey("BrokenMaster")
                .WithLoader((_, _) => throw new InvalidOperationException("boom"))
                .Build();

            var failures = new List<MasterDataLoadFailedEventArgs>();
            using var subscription = provider.ObserveLoadFailed().Subscribe(args => failures.Add(args));

            Assert.Throws<MasterDataLoadException>(() => _ = provider.LoadAsync().GetAwaiter().GetResult());

            Assert.That(failures.Count, Is.EqualTo(1));
            Assert.That(failures[0].Key, Is.EqualTo("BrokenMaster"));
            Assert.That(failures[0].Exception, Is.InstanceOf<MasterDataLoadException>());
        }

        [Test]
        public void ObserveUnloaded_EmitsOnUnload()
        {
            using var provider = MasterDataProvider
                .Create(Parse)
                .WithBytes(Encoding.UTF8.GetBytes("unload-test"))
                .Build();

            var unloadedCount = 0;
            using var subscription = provider.ObserveUnloaded().Subscribe(_ => unloadedCount++);

            _ = provider.LoadAsync().GetAwaiter().GetResult();
            provider.Unload();
            provider.Unload();

            Assert.That(unloadedCount, Is.EqualTo(1));
        }
    }
}
