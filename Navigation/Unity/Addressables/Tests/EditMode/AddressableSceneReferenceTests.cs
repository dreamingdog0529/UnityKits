using System;
using NUnit.Framework;
using UnityEngine.AddressableAssets;

namespace UnityKits.Navigation.Addressables.Tests.EditMode
{
    public class AddressableSceneSourceTests
    {
        [Test]
        public void AddressConstructor_SetsNameAndEquality()
        {
            var first = new AddressableSceneSource("Scenes/Title");
            var same = new AddressableSceneSource("Scenes/Title");
            var different = new AddressableSceneSource("Scenes/Game");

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
            var first = new AddressableSceneSource(new AssetReference("guid-a"));
            var same = new AddressableSceneSource(new AssetReference("guid-a"));
            var different = new AddressableSceneSource(new AssetReference("guid-b"));

            Assert.AreEqual("guid-a", first.Name);
            Assert.IsTrue(first.Equals(same));
            Assert.AreEqual(first.GetHashCode(), same.GetHashCode());
            Assert.IsFalse(first.Equals(different));
        }

        [Test]
        public void InvalidArguments_Throw()
        {
            Assert.Throws<ArgumentNullException>(() => new AddressableSceneSource((AssetReference)null!));
            Assert.Throws<ArgumentNullException>(() => new AddressableSceneSource((string)null!));
            Assert.Throws<ArgumentException>(() => new AddressableSceneSource(""));
            Assert.Throws<ArgumentException>(() => new AddressableSceneSource("   "));
        }
    }
}
