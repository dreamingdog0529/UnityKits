using NUnit.Framework;

namespace UnityKits.Input.Core.Tests
{
    public sealed class InputBindingPathRulesTests
    {
        [TestCase("/Keyboard/space", "<Keyboard>/space")]
        [TestCase("/Gamepad/buttonSouth", "<Gamepad>/buttonSouth")]
        [TestCase("/Keyboard", "<Keyboard>")]
        [TestCase("<Keyboard>/space", "<Keyboard>/space")]
        [TestCase("Keyboard/space", "<Keyboard>/space")]
        [TestCase("Keyboard", "<Keyboard>")]
        [TestCase("/", "")]
        [TestCase("", "")]
        [TestCase(null, "")]
        public void FormatControlPathAsBindingPath_FormatsExpected(string? input, string expected)
        {
            Assert.That(InputBindingPathRules.FormatControlPathAsBindingPath(input), Is.EqualTo(expected));
        }

        [Test]
        public void FormatControlPathAsBindingPath_LongPathExceedingStackAllocThreshold_FormatsExpected()
        {
            var controlName = new string('a', 300);
            var input = "/Keyboard/" + controlName;
            var expected = "<Keyboard>/" + controlName;

            Assert.That(InputBindingPathRules.FormatControlPathAsBindingPath(input), Is.EqualTo(expected));
        }

        [Test]
        public void TryGetDeviceName_ValidPath_ExtractsDeviceName()
        {
            var ok = InputBindingPathRules.TryGetDeviceName("<Keyboard>/space", out var device);
            Assert.That(ok, Is.True);
            Assert.That(device.ToString(), Is.EqualTo("Keyboard"));
        }

        [TestCase("")]
        [TestCase("Keyboard/space")]
        [TestCase("<>/space")]
        [TestCase("<Keyboard")]
        public void TryGetDeviceName_InvalidPath_ReturnsFalse(string path)
        {
            var ok = InputBindingPathRules.TryGetDeviceName(path, out _);
            Assert.That(ok, Is.False);
        }

        [TestCase("", false)]
        [TestCase("   ", false)]
        [TestCase(";", false)]
        [TestCase(" ; ; ", false)]
        [TestCase("Keyboard", true)]
        [TestCase(" ; Keyboard ; ", true)]
        public void HasAnyGroup_ReturnsExpected(string groups, bool expected)
        {
            Assert.That(InputBindingPathRules.HasAnyGroup(groups), Is.EqualTo(expected));
        }

        [TestCase("", "Keyboard", false)]
        [TestCase("Keyboard", "", false)]
        [TestCase("Keyboard", "   ", false)]
        [TestCase(";", "Keyboard", false)]
        [TestCase(" ; ; ", "Keyboard", false)]
        [TestCase(" Keyboard ; Mouse ", " keyboard ", true)]
        [TestCase("Keyboard;Mouse", "MOUSE", true)]
        [TestCase("Keyboard;Mouse", "Gamepad", false)]
        public void ContainsGroup_ReturnsExpected(string groups, string target, bool expected)
        {
            Assert.That(InputBindingPathRules.ContainsGroup(groups, target), Is.EqualTo(expected));
        }

        [Test]
        public void GroupsOverlap_HandlesEmptyAndMultipleGroups()
        {
            Assert.That(InputBindingPathRules.GroupsOverlap("", "Keyboard"), Is.True);
            Assert.That(InputBindingPathRules.GroupsOverlap("Keyboard;Mouse", "gamepad;keyboard"), Is.True);
            Assert.That(InputBindingPathRules.GroupsOverlap("Keyboard", "Gamepad"), Is.False);
        }
    }
}
