using System;
using NUnit.Framework;
using SceneScope.TestFixtures;

namespace SceneScope.Tests
{
    public class SceneKeyTests
    {
        const string UnregisteredBuiltinScenePath =
            "Assets/Tests/Scenes/SceneScopeTests_NonExistentScene.unity";

        [Test]
        public void ToSceneReference_Builtin_ReturnsBuiltinSceneReference()
        {
            var key = SceneKey.FromBuiltin(TestSceneNames.SceneAPath);

            var reference = key.ToSceneReference();

            Assert.IsInstanceOf<BuiltinSceneReference>(reference);
            Assert.AreEqual($"Builtin({TestSceneNames.SceneAPath})", reference.ToString());
        }

        [Test]
        public void GetState_BuiltinNameOnly_ReturnsUnsafeWithNotInBuildReason()
        {
            // ビルトインはパスで識別します。名前だけでは Build Settings の登録と照合できません。
            var key = SceneKey.FromBuiltin(TestSceneNames.SceneA);

            Assert.AreEqual(SceneKey.State.Unsafe, key.GetState());
            Assert.AreEqual(SceneKey.UnsafeReason.NotInBuild, key.GetUnsafeReason());
        }

        [Test]
        public void GetState_SameNameSceneInAnotherFolder_ReturnsRegular()
        {
            var key = SceneKey.FromBuiltin(TestSceneNames.DuplicateSceneAPath);

            Assert.AreEqual(SceneKey.State.Regular, key.GetState());
            Assert.AreEqual(SceneKey.UnsafeReason.None, key.GetUnsafeReason());
        }

        [Test]
        public void ToSceneReference_Addressable_ReturnsAddressableSceneReference()
        {
            var key = SceneKey.FromAddressable("TestSceneAddressable");

            var reference = key.ToSceneReference();

            Assert.IsInstanceOf<AddressableSceneReference>(reference);
            Assert.AreEqual("Addressable(TestSceneAddressable)", reference.ToString());
        }

        [Test]
        public void ToSceneReference_AddressableWithoutAddress_Throws()
        {
            var key = SceneKey.FromAddressable(null);

            // AddressableSceneReference 自身のコンストラクタが null や空のアドレスを確認するので、
            // ビルトインの場合（ToSceneReference_DefaultValue_Throws）と同じく ArgumentException になります。
            Assert.Throws<ArgumentException>(() => key.ToSceneReference());
        }

        [Test]
        public void ToSceneReference_DefaultValue_Throws()
        {
            var key = default(SceneKey);

            Assert.Throws<ArgumentException>(() => key.ToSceneReference());
        }

        [Test]
        public void GetState_RegisteredBuiltin_ReturnsRegularWithNoneReason()
        {
            var key = SceneKey.FromBuiltin(TestSceneNames.SceneAPath);

            Assert.AreEqual(SceneKey.State.Regular, key.GetState());
            Assert.AreEqual(SceneKey.UnsafeReason.None, key.GetUnsafeReason());
        }

        [Test]
        public void GetState_RegisteredAddressable_ReturnsAddressableWithNoneReason()
        {
            var key = SceneKey.FromAddressable(TestSceneNames.AddressableSceneAddress);

            Assert.AreEqual(SceneKey.State.Addressable, key.GetState());
            Assert.AreEqual(SceneKey.UnsafeReason.None, key.GetUnsafeReason());
        }

        [Test]
        public void GetState_EmptyBuiltin_ReturnsUnsafeWithEmptyReason()
        {
            var key = SceneKey.FromBuiltin(null);

            Assert.AreEqual(SceneKey.State.Unsafe, key.GetState());
            Assert.AreEqual(SceneKey.UnsafeReason.Empty, key.GetUnsafeReason());
        }

        [Test]
        public void GetState_UnregisteredBuiltin_ReturnsUnsafeWithNotInBuildReason()
        {
            var key = SceneKey.FromBuiltin(UnregisteredBuiltinScenePath);

            Assert.AreEqual(SceneKey.State.Unsafe, key.GetState());
            Assert.AreEqual(SceneKey.UnsafeReason.NotInBuild, key.GetUnsafeReason());
        }

        [Test]
        public void UnsafeReason_NotInMaps_IsReservedAndNeverProducedByRuntimeApi()
        {
            Assert.IsTrue(
                Enum.IsDefined(typeof(SceneKey.UnsafeReason), SceneKey.UnsafeReason.NotInMaps)
            );

            var observedReasons = new[]
            {
                SceneKey.FromBuiltin(TestSceneNames.SceneAPath).GetUnsafeReason(),
                SceneKey.FromBuiltin(UnregisteredBuiltinScenePath).GetUnsafeReason(),
                SceneKey.FromBuiltin(null).GetUnsafeReason(),
                SceneKey.FromAddressable(TestSceneNames.AddressableSceneAddress).GetUnsafeReason(),
                SceneKey.FromAddressable(null).GetUnsafeReason(),
                default(SceneKey).GetUnsafeReason(),
            };
            Assert.IsFalse(
                Array.Exists(observedReasons, reason => reason == SceneKey.UnsafeReason.NotInMaps)
            );
        }

        [Test]
        public void TryGetBuiltinScenePath_Builtin_ReturnsTrueAndPath()
        {
            var key = SceneKey.FromBuiltin(TestSceneNames.SceneAPath);

            Assert.IsTrue(key.TryGetBuiltinScenePath(out var scenePath));
            Assert.AreEqual(TestSceneNames.SceneAPath, scenePath);
        }

        [Test]
        public void TryGetBuiltinScenePath_Addressable_ReturnsFalse()
        {
            var key = SceneKey.FromAddressable(TestSceneNames.AddressableSceneAddress);

            Assert.IsFalse(key.TryGetBuiltinScenePath(out var scenePath));
            Assert.IsNull(scenePath);
        }

        [Test]
        public void TryGetAddress_Addressable_ReturnsTrueAndAddress()
        {
            var key = SceneKey.FromAddressable(TestSceneNames.AddressableSceneAddress);

            Assert.IsTrue(key.TryGetAddress(out var address));
            Assert.AreEqual(TestSceneNames.AddressableSceneAddress, address);
        }

        [Test]
        public void TryGetAddress_Builtin_ReturnsFalse()
        {
            var key = SceneKey.FromBuiltin(TestSceneNames.SceneAPath);

            Assert.IsFalse(key.TryGetAddress(out var address));
            Assert.IsNull(address);
        }

        [Test]
        public void TryGetSceneReference_Safe_ReturnsTrueAndReference()
        {
            var key = SceneKey.FromBuiltin(TestSceneNames.SceneAPath);

            Assert.IsTrue(key.TryGetSceneReference(out var reference));
            Assert.IsInstanceOf<BuiltinSceneReference>(reference);
        }

        [Test]
        public void TryGetSceneReference_Unsafe_ReturnsFalseWithoutThrowing()
        {
            var key = default(SceneKey);

            Assert.IsFalse(key.TryGetSceneReference(out var reference));
            Assert.IsNull(reference);
        }
    }
}
