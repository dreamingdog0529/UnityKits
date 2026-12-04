using System;

namespace UnityKits.Input
{
    internal sealed class NoOpDisposable : IDisposable
    {
        internal static readonly NoOpDisposable Instance = new();

        private NoOpDisposable() { }

        public void Dispose() { }
    }
}
