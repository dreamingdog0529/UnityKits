using System;

namespace UnityKits.MasterSerializer
{
    public sealed class MasterDataLoadException : Exception
    {
        public MasterDataLoadException() { }

        public MasterDataLoadException(string message)
            : base(message) { }

        public MasterDataLoadException(string message, Exception innerException)
            : base(message, innerException) { }
    }
}
