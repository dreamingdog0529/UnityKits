using System;

namespace UnityKits.PlayerData.Validation;

public sealed class SaveValidationException : Exception
{
    public SaveValidationException(string message)
        : base(message) { }

    public SaveValidationException(string message, Exception innerException)
        : base(message, innerException) { }
}
