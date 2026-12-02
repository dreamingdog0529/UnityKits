using System;

namespace UnityKits.SceneScope
{
    public sealed class SceneLoadException : Exception
    {
        public SceneLoadException(string message)
            : base(message) { }

        public SceneLoadException(string message, Exception innerException)
            : base(message, innerException) { }
    }
}
