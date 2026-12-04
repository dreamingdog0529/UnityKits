using System;

namespace UnityKits.MasterSerializer.Unity
{
    public sealed class MasterDataLoadException : Exception
    {
        public MasterDataLoadException(string message)
            : base(message) { }

        public MasterDataLoadException(string message, Exception innerException)
            : base(message, innerException) { }
    }
}
