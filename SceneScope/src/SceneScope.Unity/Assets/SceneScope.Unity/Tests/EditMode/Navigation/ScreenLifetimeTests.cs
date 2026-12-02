using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace SceneScope.Navigation.Tests.EditMode
{
    public class ScreenLifetimeTests
    {
        [Test]
        public void Dispose_RunsInReverseRegistrationOrder()
        {
            var disposed = new List<string>();
            var lifetime = new ScreenLifetime();
            lifetime.Register(new RecordingDisposable("first", disposed));
            lifetime.Register(new RecordingDisposable("second", disposed));
            lifetime.Register(new RecordingDisposable("third", disposed));

            lifetime.Dispose();

            Assert.AreEqual(new[] { "third", "second", "first" }, disposed.ToArray());
        }

        private sealed class RecordingDisposable : IDisposable
        {
            private readonly string _name;
            private readonly List<string> _disposed;

            public RecordingDisposable(string name, List<string> disposed)
            {
                _name = name;
                _disposed = disposed;
            }

            public void Dispose() => _disposed.Add(_name);
        }
    }
}
