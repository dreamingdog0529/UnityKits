using System;
using NUnit.Framework;

namespace SceneScope.Tests.EditMode
{
    /// <summary>
    /// <see cref="SceneConstantsCodeBuilder"/> の EditMode テストです。生成器本体は
    /// UnityEditor に触るため、ここでは触らない部分だけを検証します。
    /// </summary>
    public class SceneConstantsCodeBuilderTests
    {
        static string Build(string[] builtin, string[] addressable, string namespaceName = "")
        {
            return SceneConstantsCodeBuilder.BuildSource(
                builtin,
                addressable,
                namespaceName,
                "Scenes"
            );
        }

        [Test]
        public void GeneratesBuiltinAndAddressableMembers()
        {
            var source = Build(new[] { "Title" }, new[] { "ui/hud" });

            StringAssert.Contains("public static class Scenes", source);
            StringAssert.Contains("public static class Builtin", source);
            StringAssert.Contains(
                "public static SceneKey Title => SceneKey.FromBuiltin(\"Title\");",
                source
            );
            StringAssert.Contains("public static class Addressable", source);
            StringAssert.Contains(
                "public static SceneKey Hud => SceneKey.FromAddressable(\"ui/hud\");",
                source
            );
        }

        [Test]
        public void ConvertsNamesToPascalCase()
        {
            var source = Build(new[] { "test_scene-a" }, Array.Empty<string>());

            StringAssert.Contains(
                "public static SceneKey TestSceneA => SceneKey.FromBuiltin(\"test_scene-a\");",
                source
            );
        }

        [Test]
        public void OmitsEmptyGroups()
        {
            var source = Build(new[] { "Title" }, Array.Empty<string>());

            StringAssert.Contains("public static class Builtin", source);
            StringAssert.DoesNotContain("Addressable", source);
        }

        [Test]
        public void WrapsInNamespaceWhenGiven()
        {
            var source = Build(new[] { "Title" }, Array.Empty<string>(), "MyGame.Generated");

            StringAssert.Contains("namespace MyGame.Generated", source);
        }

        [Test]
        public void NoNamespaceWrapperWhenEmpty()
        {
            var source = Build(new[] { "Title" }, Array.Empty<string>());

            StringAssert.DoesNotContain("namespace", source);
        }

        [Test]
        public void ResolvesAddressCollisionsWithFolderPrefix()
        {
            var source = Build(Array.Empty<string>(), new[] { "ui/hud", "menu/hud" });

            StringAssert.Contains(
                "public static SceneKey UiHud => SceneKey.FromAddressable(\"ui/hud\");",
                source
            );
            StringAssert.Contains(
                "public static SceneKey MenuHud => SceneKey.FromAddressable(\"menu/hud\");",
                source
            );
        }

        [Test]
        public void ResolvesDeeperCollisionsWithMoreFolderSegments()
        {
            var source = Build(Array.Empty<string>(), new[] { "a/x/hud", "b/x/hud" });

            StringAssert.Contains(
                "public static SceneKey AXHud => SceneKey.FromAddressable(\"a/x/hud\");",
                source
            );
            StringAssert.Contains(
                "public static SceneKey BXHud => SceneKey.FromAddressable(\"b/x/hud\");",
                source
            );
        }

        [Test]
        public void FallsBackToNumericSuffixWhenFoldersCannotSeparate()
        {
            var source = Build(new[] { "Test Scene", "Test-Scene" }, Array.Empty<string>());

            StringAssert.Contains(
                "public static SceneKey TestScene => SceneKey.FromBuiltin(\"Test Scene\");",
                source
            );
            StringAssert.Contains(
                "public static SceneKey TestScene2 => SceneKey.FromBuiltin(\"Test-Scene\");",
                source
            );
        }

        [Test]
        public void DoesNotNameMemberAfterItsEnclosingClass()
        {
            var source = Build(new[] { "Builtin" }, Array.Empty<string>());

            StringAssert.DoesNotContain("public static SceneKey Builtin =>", source);
            StringAssert.Contains(
                "public static SceneKey Builtin2 => SceneKey.FromBuiltin(\"Builtin\");",
                source
            );
        }

        [Test]
        public void PrefixesNamesThatStartWithDigit()
        {
            var source = Build(new[] { "3DStage" }, Array.Empty<string>());

            StringAssert.Contains(
                "public static SceneKey Scene3DStage => SceneKey.FromBuiltin(\"3DStage\");",
                source
            );
        }

        [Test]
        public void RejectsInvalidNamespace()
        {
            Assert.Throws<ArgumentException>(() =>
                Build(new[] { "Title" }, Array.Empty<string>(), "My Game")
            );
            Assert.Throws<ArgumentException>(() =>
                Build(new[] { "Title" }, Array.Empty<string>(), "MyGame.class")
            );
            Assert.Throws<ArgumentException>(() =>
                Build(new[] { "Title" }, Array.Empty<string>(), "1abc")
            );
            Assert.Throws<ArgumentException>(() =>
                Build(new[] { "Title" }, Array.Empty<string>(), "a..b")
            );
        }

        [Test]
        public void IsValidNamespaceCases()
        {
            Assert.IsTrue(SceneConstantsCodeBuilder.IsValidNamespace(""));
            Assert.IsTrue(SceneConstantsCodeBuilder.IsValidNamespace("Game"));
            Assert.IsTrue(SceneConstantsCodeBuilder.IsValidNamespace("Studio.Game"));
            Assert.IsTrue(SceneConstantsCodeBuilder.IsValidNamespace("_x.Y2"));
            Assert.IsFalse(SceneConstantsCodeBuilder.IsValidNamespace("My Game"));
            Assert.IsFalse(SceneConstantsCodeBuilder.IsValidNamespace("a-b"));
            Assert.IsFalse(SceneConstantsCodeBuilder.IsValidNamespace("using"));
        }

        [Test]
        public void EscapesControlCharactersInValues()
        {
            var source = Build(Array.Empty<string>(), new[] { "ui/\u0001hud", "a\u2028b" });

            StringAssert.Contains("ui/\\u0001hud", source);
            StringAssert.Contains("a\\u2028b", source);
        }

        [Test]
        public void EscapesStringLiterals()
        {
            var source = Build(Array.Empty<string>(), new[] { "we\"ird\\path" });

            StringAssert.Contains("SceneKey.FromAddressable(\"we\\\"ird\\\\path\");", source);
        }

        [Test]
        public void ResolvesBuiltinPathCollisionsWithFolderPrefix()
        {
            var source = Build(
                new[] { "Assets/Stages/Foo.unity", "Assets/Ui/Foo.unity" },
                Array.Empty<string>()
            );

            StringAssert.Contains(
                "public static SceneKey StagesFoo => SceneKey.FromBuiltin(\"Assets/Stages/Foo.unity\");",
                source
            );
            StringAssert.Contains(
                "public static SceneKey UiFoo => SceneKey.FromBuiltin(\"Assets/Ui/Foo.unity\");",
                source
            );
        }

        [Test]
        public void BuiltinPathWithoutCollision_UsesSceneFileNameOnly()
        {
            var source = Build(new[] { "Assets/Scenes/Title.unity" }, Array.Empty<string>());

            StringAssert.Contains(
                "public static SceneKey Title => SceneKey.FromBuiltin(\"Assets/Scenes/Title.unity\");",
                source
            );
        }

        [Test]
        public void DeduplicatesSameValue()
        {
            var source = Build(new[] { "Title", "Title" }, Array.Empty<string>());

            var occurrences =
                source.Split(new[] { "FromBuiltin(\"Title\")" }, StringSplitOptions.None).Length
                - 1;
            Assert.AreEqual(1, occurrences);
        }

        [Test]
        public void OutputIsDeterministicRegardlessOfInputOrder()
        {
            var first = Build(new[] { "B", "A" }, new[] { "z/one", "a/two" });
            var second = Build(new[] { "A", "B" }, new[] { "a/two", "z/one" });

            Assert.AreEqual(first, second);
        }

        [Test]
        public void MembersAreSortedByIdentifier()
        {
            var source = Build(new[] { "Zebra", "Apple" }, Array.Empty<string>());

            var apple = source.IndexOf("SceneKey Apple", StringComparison.Ordinal);
            var zebra = source.IndexOf("SceneKey Zebra", StringComparison.Ordinal);
            Assert.IsTrue(apple >= 0 && zebra > apple);
        }

        [Test]
        public void EmptyCatalogGeneratesEmptyClass()
        {
            var source = Build(Array.Empty<string>(), Array.Empty<string>());

            StringAssert.Contains("public static class Scenes", source);
            StringAssert.DoesNotContain("FromBuiltin", source);
            StringAssert.DoesNotContain("FromAddressable", source);
        }
    }
}
