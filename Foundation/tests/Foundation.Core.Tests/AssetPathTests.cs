using System;
using Foundation.Assets;
using NUnit.Framework;

namespace Foundation.Tests
{
    [TestFixture]
    public class AssetPathTests
    {
        [Test]
        public void ValidPathIsKeptAsIs()
        {
            var path = new AssetPath("Assets/Art/Icon.png");

            Assert.That(path.Value, Is.EqualTo("Assets/Art/Icon.png"));
            Assert.That(path.ToString(), Is.EqualTo("Assets/Art/Icon.png"));
            Assert.That(path.IsEmpty, Is.False);
        }

        [Test]
        public void BackslashesAreNormalizedToSlashes()
        {
            var path = new AssetPath(@"Assets\Art\Icon.png");

            Assert.That(path.Value, Is.EqualTo("Assets/Art/Icon.png"));
        }

        [Test]
        public void PackagesRootIsAccepted()
        {
            var path = new AssetPath("Packages/com.example.pack/Runtime/Foo.cs");

            Assert.That(path.Value, Is.EqualTo("Packages/com.example.pack/Runtime/Foo.cs"));
        }

        [Test]
        public void NullAndEmptyThrow()
        {
            Assert.Throws<ArgumentNullException>(() => new AssetPath(null!));
            Assert.Throws<ArgumentException>(() => new AssetPath(string.Empty));
        }

        [TestCase("Assets")]
        [TestCase("Assets/")]
        [TestCase("/Assets/Art/Icon.png")]
        [TestCase("Assets//Art/Icon.png")]
        [TestCase("Assets/./Art/Icon.png")]
        [TestCase("Assets/../Art/Icon.png")]
        [TestCase("ProjectSettings/Icon.png")]
        [TestCase("Library/Icon.png")]
        public void InvalidPathsThrow(string value)
        {
            Assert.Throws<ArgumentException>(() => new AssetPath(value));
        }

        [Test]
        public void DirectoryFileNameAndExtension()
        {
            var path = new AssetPath("Assets/Art/Icons/Icon.png");

            Assert.That(path.Directory, Is.EqualTo("Assets/Art/Icons"));
            Assert.That(path.FileName, Is.EqualTo("Icon.png"));
            Assert.That(path.Extension, Is.EqualTo(".png"));
            Assert.That(path.FileNameWithoutExtension, Is.EqualTo("Icon"));
        }

        [Test]
        public void FileDirectlyUnderRoot()
        {
            var path = new AssetPath("Assets/Readme.txt");

            Assert.That(path.Directory, Is.EqualTo("Assets"));
            Assert.That(path.FileName, Is.EqualTo("Readme.txt"));
        }

        [Test]
        public void FileWithoutExtension()
        {
            var path = new AssetPath("Assets/Art/Makefile");

            Assert.That(path.Extension, Is.EqualTo(string.Empty));
            Assert.That(path.FileNameWithoutExtension, Is.EqualTo("Makefile"));
        }

        [Test]
        public void CombineAppendsAndValidates()
        {
            var root = new AssetPath("Assets/Art");

            AssetPath combined = root.Combine("Icons/Icon.png");

            Assert.That(combined.Value, Is.EqualTo("Assets/Art/Icons/Icon.png"));
            Assert.Throws<ArgumentException>(() => root.Combine("../Secret.txt"));
            Assert.Throws<ArgumentNullException>(() => root.Combine(null!));
        }

        [Test]
        public void EqualityIsByNormalizedValue()
        {
            var a = new AssetPath(@"Assets\Art\Icon.png");
            var b = new AssetPath("Assets/Art/Icon.png");
            var c = new AssetPath("Assets/Art/Other.png");

            Assert.That(a, Is.EqualTo(b));
            Assert.That(a == b, Is.True);
            Assert.That(a != c, Is.True);
            Assert.That(a.GetHashCode(), Is.EqualTo(b.GetHashCode()));
        }

        [Test]
        public void DefaultIsEmpty()
        {
            AssetPath path = default;

            Assert.That(path.IsEmpty, Is.True);
            Assert.That(path.Value, Is.EqualTo(string.Empty));
            Assert.That(path, Is.EqualTo(default(AssetPath)));
        }

        [Test]
        public void ImplicitConversionToString()
        {
            var path = new AssetPath("Assets/Art/Icon.png");

            string value = path;

            Assert.That(value, Is.EqualTo("Assets/Art/Icon.png"));
        }
    }

    [TestFixture]
    public class AddressableAssetIdTests
    {
        private const string SampleGuid = "0123456789abcdef0123456789abcdef";

        [Test]
        public void FromAddressKeepsTheAddress()
        {
            AddressableAssetId id = AddressableAssetId.FromAddress("Enemies/Slime");

            Assert.That(id.Kind, Is.EqualTo(AddressableAssetIdKind.Address));
            Assert.That(id.IsGuid, Is.False);
            Assert.That(id.Value, Is.EqualTo("Enemies/Slime"));
            Assert.That(id.ToString(), Is.EqualTo("Enemies/Slime"));
        }

        [Test]
        public void FromAddressRejectsGuidShapedStrings()
        {
            Assert.Throws<ArgumentException>(() => AddressableAssetId.FromAddress(SampleGuid));
            Assert.Throws<ArgumentException>(() =>
                AddressableAssetId.FromAddress("01234567-89ab-cdef-0123-456789abcdef")
            );
        }

        [Test]
        public void FromAddressRejectsNullAndEmpty()
        {
            Assert.Throws<ArgumentNullException>(() => AddressableAssetId.FromAddress(null!));
            Assert.Throws<ArgumentException>(() => AddressableAssetId.FromAddress(string.Empty));
        }

        [Test]
        public void FromGuidNormalizesCaseAndHyphens()
        {
            AddressableAssetId id = AddressableAssetId.FromGuid(
                "01234567-89AB-CDEF-0123-456789ABCDEF"
            );

            Assert.That(id.Kind, Is.EqualTo(AddressableAssetIdKind.Guid));
            Assert.That(id.IsGuid, Is.True);
            Assert.That(id.Value, Is.EqualTo(SampleGuid));
        }

        [TestCase("xyz")]
        [TestCase("0123456789abcdef0123456789abcde")] // 31桁
        [TestCase("0123456789abcdef0123456789abcdef00")] // 34桁
        [TestCase("0123456789abcdefg123456789abcdef")] // 16進数でない文字
        public void FromGuidRejectsInvalidValues(string value)
        {
            Assert.Throws<ArgumentException>(() => AddressableAssetId.FromGuid(value));
        }

        [Test]
        public void EqualityIncludesTheKind()
        {
            AddressableAssetId address = AddressableAssetId.FromAddress("stage1");
            AddressableAssetId sameAddress = AddressableAssetId.FromAddress("stage1");
            AddressableAssetId guid = AddressableAssetId.FromGuid(SampleGuid);
            AddressableAssetId sameGuid = AddressableAssetId.FromGuid(
                SampleGuid.ToUpperInvariant()
            );

            Assert.That(address, Is.EqualTo(sameAddress));
            Assert.That(guid, Is.EqualTo(sameGuid));
            Assert.That(guid.GetHashCode(), Is.EqualTo(sameGuid.GetHashCode()));
            Assert.That(address != guid, Is.True);
        }

        [Test]
        public void DefaultHasEmptyValue()
        {
            AddressableAssetId id = default;

            Assert.That(id.Value, Is.EqualTo(string.Empty));
            Assert.That(id, Is.EqualTo(default(AddressableAssetId)));
        }
    }
}
