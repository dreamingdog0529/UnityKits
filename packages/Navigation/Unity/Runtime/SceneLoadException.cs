using System;

namespace UnityKits.Navigation
{
    public sealed class SceneLoadException : Exception
    {
        public SceneLoadException() { }

        public SceneLoadException(string message)
            : base(message) { }

        public SceneLoadException(string message, Exception innerException)
            : base(message, innerException) { }
    }
}
