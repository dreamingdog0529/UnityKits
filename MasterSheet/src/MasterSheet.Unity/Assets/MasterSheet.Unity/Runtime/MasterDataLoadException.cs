using System;

namespace MasterSheet.Unity
{
    public sealed class MasterDataLoadException : Exception
    {
        public MasterDataLoadException(string message, Exception innerException)
            : base(message, innerException)
        {
        }
    }
}
