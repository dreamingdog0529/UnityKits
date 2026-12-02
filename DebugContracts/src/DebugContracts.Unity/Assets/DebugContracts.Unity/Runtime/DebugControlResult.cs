using System;

namespace UnityKits.DebugContracts
{
    public readonly struct DebugControlResult
    {
        public const string InvalidValue = "invalid_control_value";

        public const string OperationNotSupported = "operation_not_supported";

        public const string NotInteractable = "control_not_interactable";

        public const string OperationFailed = "operation_failed";

        private DebugControlResult(string? errorCode, string? errorMessage)
        {
            ErrorCode = errorCode;
            ErrorMessage = errorMessage;
        }

        public bool Success => ErrorCode is null;

        public string? ErrorCode { get; }

        public string? ErrorMessage { get; }

        public static DebugControlResult Ok => new(null, null);

        public static DebugControlResult Fail(string code, string message)
        {
            if (code is null)
                throw new ArgumentNullException(nameof(code));
            if (message is null)
                throw new ArgumentNullException(nameof(message));

            return new DebugControlResult(code, message);
        }
    }
}
