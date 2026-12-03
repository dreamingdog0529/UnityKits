using NUnit.Framework;

namespace UnityKits.Foundation.Time.Tests
{
    public class RequiredMembersTests
    {
        private sealed class Settings
        {
            public required string Name { get; init; }
        }

        [Test]
        public void RequiredMemberCanBeSetThroughObjectInitializer()
        {
            var settings = new Settings { Name = "probe" };

            Assert.That(settings.Name, Is.EqualTo("probe"));
        }
    }
}
