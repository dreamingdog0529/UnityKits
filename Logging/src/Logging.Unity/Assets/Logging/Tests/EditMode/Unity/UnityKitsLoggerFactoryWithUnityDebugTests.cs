#nullable enable
using Microsoft.Extensions.Logging;
using NUnit.Framework;

namespace UnityKits.Logging.Tests
{
    public sealed class UnityKitsLoggerFactoryWithUnityDebugTests
    {
        [Test]
        public void CreateDefault_WritesToTheProvidedBuffer()
        {
            var controller = new LogLevelController();
            var buffer = new LogBuffer();
            using var factory = UnityKitsLoggerFactoryWithUnityDebug.CreateDefault(controller, buffer);
            var logger = factory.CreateLogger("Example.Category");

            logger.LogInformation("hello unity debug");

            Assert.That(buffer.Snapshot(), Has.Some.Property("Message").EqualTo("hello unity debug"));
        }
    }
}
