using System;
using System.Text.Json.Serialization;

namespace UnityKits.Debug
{
    [JsonConverter(typeof(CamelCaseEnumJsonConverter))]
    public enum DebugControlError
    {
        None = 0,
        NotFound,
        NotInteractable,
        OperationNotSupported,
        InvalidValue,
        OperationFailed,
    }

    public readonly struct DebugControlResult
    {
        private DebugControlResult(DebugControlError error, string? errorMessage, Exception? exception)
        {
            Error = error;
            ErrorMessage = errorMessage;
            Exception = exception;
        }

        public DebugControlError Error { get; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? ErrorMessage { get; }

        [JsonIgnore]
        public Exception? Exception { get; }

        public bool IsSuccess => Error == DebugControlError.None;

        public static DebugControlResult Ok => default;

        public static DebugControlResult Fail(
            DebugControlError error,
            string? message = null,
            Exception? exception = null
        )
        {
            if (error == DebugControlError.None || !Enum.IsDefined(typeof(DebugControlError), error))
            {
                throw new ArgumentOutOfRangeException(nameof(error), error, "Error must be a defined failure value.");
            }

            return new DebugControlResult(error, message ?? exception?.Message, exception);
        }
    }
}
