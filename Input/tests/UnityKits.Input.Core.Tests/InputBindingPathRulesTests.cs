using NUnit.Framework;

namespace UnityKits.Input.Core.Tests
{
    public sealed class InputBindingPathRulesTests
    {
        [TestCase("/Keyboard/space", "<Keyboard>/space")]
        [TestCase("/Gamepad/buttonSouth", "<Gamepad>/buttonSouth")]
        [TestCase("/Keyboard", "<Keyboard>")]
        [TestCase("", "")]
        [TestCase(null, "")]
        public void FormatControlPathAsBindingPath_FormatsExpected(string? input, string expected)
        {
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

        [Test]
        public void GroupsOverlap_HandlesEmptyAndMultipleGroups()
        {
            Assert.That(InputBindingPathRules.GroupsOverlap("", "Keyboard"), Is.True);
            Assert.That(InputBindingPathRules.GroupsOverlap("Keyboard;Mouse", "gamepad;keyboard"), Is.True);
            Assert.That(InputBindingPathRules.GroupsOverlap("Keyboard", "Gamepad"), Is.False);
        }
    }
}
