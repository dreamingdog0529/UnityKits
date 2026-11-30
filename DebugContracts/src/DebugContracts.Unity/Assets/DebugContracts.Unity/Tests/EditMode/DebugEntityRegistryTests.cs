#nullable enable

using System;
using System.Collections.Generic;
using System.Text.Json;
using NUnit.Framework;

namespace DebugContracts.Tests
{
    public sealed class DebugEntityRegistryTests
    {
        [Test]
        public void Capture_ReturnsStandardFormSortedById()
        {
            var registry = new DebugEntityRegistry();
            using var regB = registry.Register(
                new FakeEntity("b", "enemy", life: 30, maxLife: 50, state: "alive")
            );
            using var regA = registry.Register(new FakeEntity("a"));

            var state = DebugEntitiesState.Capture(registry);

            Assert.That(state.Count, Is.EqualTo(2));
            Assert.That(state.Items[0].Id, Is.EqualTo("a"), "一覧は ID の辞書順で決定的に並ぶこと");
            Assert.That(state.Items[1].Id, Is.EqualTo("b"));

            var enemy = state.Items[1];
            Assert.That(enemy.Kind, Is.EqualTo("enemy"));
            Assert.That(enemy.Position!.X, Is.EqualTo(1d));
            Assert.That(enemy.Position.Y, Is.EqualTo(2d));
            Assert.That(enemy.Position.Z, Is.EqualTo(3d));
            Assert.That(enemy.Life, Is.EqualTo(30d), "数値は現在値と上限をセットで持つこと");
            Assert.That(enemy.MaxLife, Is.EqualTo(50d));
            Assert.That(enemy.State, Is.EqualTo("alive"));

            var plain = state.Items[0];
            Assert.That(plain.Life, Is.Null, "概念として持たない項目は null になること");
            Assert.That(plain.MaxLife, Is.Null);
            Assert.That(plain.State, Is.Null);
        }

        [Test]
        public void Position_NonFiniteCoordinate_Throws()
        {
            Assert.Catch<ArgumentException>(() => new DebugEntityPosition(double.NaN, 0, 0));
            Assert.Catch<ArgumentException>(() =>
                new DebugEntityPosition(0, double.PositiveInfinity, 0)
            );
            Assert.Catch<ArgumentException>(() =>
                new DebugEntityPosition(0, 0, double.NegativeInfinity)
            );
        }

        [Test]
        public void EntityState_NonFiniteLifeOrMaxLife_Throws()
        {
            Assert.Catch<ArgumentException>(() =>
                new DebugEntityState("a", "ally", life: double.NaN)
            );
            Assert.Catch<ArgumentException>(() =>
                new DebugEntityState("a", "ally", life: 10, maxLife: double.PositiveInfinity)
            );
        }

        [Test]
        public void EntitiesState_CopiesItemsFromCaller()
        {
            var items = new List<DebugEntityState> { new("a", "ally") };
            var state = new DebugEntitiesState(items);

            items.Add(new DebugEntityState("b", "enemy"));
            items[0] = new DebugEntityState("z", "enemy");

            Assert.That(state.Count, Is.EqualTo(1));
            Assert.That(state.Items.Count, Is.EqualTo(1));
            Assert.That(state.Items[0].Id, Is.EqualTo("a"));
        }

        [Test]
        public void EntitiesState_SerializesToJson()
        {
            var state = new DebugEntitiesState(
                new[]
                {
                    new DebugEntityState(
                        "a",
                        "ally",
                        new DebugEntityPosition(1, 2, 3),
                        life: 30,
                        maxLife: 50,
                        state: "alive"
                    ),
                }
            );

            string json = null!;
            Assert.DoesNotThrow(() => json = JsonSerializer.Serialize(state));
            StringAssert.Contains("\"Count\":1", json);
        }

        [Test]
        public void Register_DuplicateId_Throws()
        {
            var registry = new DebugEntityRegistry();
            using var registration = registry.Register(new FakeEntity("a"));

            Assert.Throws<InvalidOperationException>(() => registry.Register(new FakeEntity("a")));
        }

        [Test]
        public void Registration_Dispose_Unregisters()
        {
            var registry = new DebugEntityRegistry();
            var registration = registry.Register(new FakeEntity("a"));

            Assert.That(registry.TryGet("a", out _), Is.True);

            registration.Dispose();

            Assert.That(registry.TryGet("a", out _), Is.False);
            Assert.That(DebugEntitiesState.Capture(registry).Count, Is.EqualTo(0));
        }

        private sealed class FakeEntity : IDebugEntity
        {
            private readonly DebugEntityState _state;

            public FakeEntity(
                string id,
                string kind = "ally",
                double? life = null,
                double? maxLife = null,
                string? state = null
            )
            {
                Id = id;
                _state = new DebugEntityState(
                    id,
                    kind,
                    new DebugEntityPosition(1, 2, 3),
                    life,
                    maxLife,
                    state
                );
            }

            public string Id { get; }

            public DebugEntityState CaptureState() => _state;
        }
    }
}
