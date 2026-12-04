using System;
using NUnit.Framework;
using UnityEngine.AddressableAssets;

namespace UnityKits.SceneScope.Addressables.Tests.EditMode
{
    public class AddressableSceneReferenceTests
    {
        [Test]
        public void AddressConstructor_SetsNameAndEquality()
        {
            var first = new AddressableSceneReference("Scenes/Title");
            var same = new AddressableSceneReference("Scenes/Title");
            var different = new AddressableSceneReference("Scenes/Game");

            Assert.AreEqual("Scenes/Title", first.Name);
            Assert.AreEqual("Addressable(Scenes/Title)", first.ToString());
            Assert.IsTrue(first.Equals(same));
            Assert.IsTrue(first.Equals((object)same));
            Assert.AreEqual(first.GetHashCode(), same.GetHashCode());
            Assert.IsFalse(first.Equals(different));
            Assert.IsFalse(first.Equals(null));
        }

        [Test]
        public void AssetReferenceConstructor_SetsNameAndEquality()
        {
            var first = new AddressableSceneReference(new AssetReference("guid-a"));
            var same = new AddressableSceneReference(new AssetReference("guid-a"));
            var different = new AddressableSceneReference(new AssetReference("guid-b"));

            Assert.AreEqual("guid-a", first.Name);
            Assert.IsTrue(first.Equals(same));
            Assert.AreEqual(first.GetHashCode(), same.GetHashCode());
            Assert.IsFalse(first.Equals(different));
        }

        [Test]
        public void InvalidArguments_Throw()
        {
            Assert.Throws<ArgumentNullException>(() => new AddressableSceneReference((AssetReference)null!));
            Assert.Throws<ArgumentNullException>(() => new AddressableSceneReference((string)null!));
            Assert.Throws<ArgumentException>(() => new AddressableSceneReference(""));
            Assert.Throws<ArgumentException>(() => new AddressableSceneReference("   "));
        }
    }
}
