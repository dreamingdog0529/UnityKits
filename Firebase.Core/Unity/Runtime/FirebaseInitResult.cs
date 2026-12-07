using System;

namespace UnityKits.Firebase.Core
{
    public readonly struct FirebaseInitResult : IEquatable<FirebaseInitResult>
    {
        public FirebaseInitResult(
            bool isSuccess,
            FirebaseDependencyStatus dependencyStatus,
            FirebaseInitFailureReason failureReason,
            int attempts,
            TimeSpan duration,
            string? errorMessage = null,
            Exception? exception = null
        )
        {
            IsSuccess = isSuccess;
            DependencyStatus = dependencyStatus;
            FailureReason = failureReason;
            Attempts = attempts;
            Duration = duration;
            ErrorMessage = errorMessage;
            Exception = exception;
        }

        public bool IsSuccess { get; }

        public FirebaseDependencyStatus DependencyStatus { get; }

        public FirebaseInitFailureReason FailureReason { get; }

        public int Attempts { get; }

        public TimeSpan Duration { get; }

        public string? ErrorMessage { get; }

        public Exception? Exception { get; }

        public static FirebaseInitResult Succeeded(int attempts, TimeSpan duration) =>
            new(
                isSuccess: true,
                dependencyStatus: FirebaseDependencyStatus.Available,
                failureReason: FirebaseInitFailureReason.None,
                attempts: attempts,
                duration: duration
            );

        public static FirebaseInitResult Failed(
            FirebaseInitFailureReason failureReason,
            FirebaseDependencyStatus dependencyStatus,
            int attempts,
            TimeSpan duration,
            string? errorMessage = null,
            Exception? exception = null
        ) =>
            new(
                isSuccess: false,
                dependencyStatus: dependencyStatus,
                failureReason: failureReason,
                attempts: attempts,
                duration: duration,
                errorMessage: errorMessage,
                exception: exception
            );

        public static FirebaseInitResult Disabled(string? errorMessage = null) =>
            new(
                isSuccess: false,
                dependencyStatus: FirebaseDependencyStatus.Unknown,
                failureReason: FirebaseInitFailureReason.Disabled,
                attempts: 0,
                duration: TimeSpan.Zero,
                errorMessage: errorMessage ?? "Firebase Core is disabled."
            );

        public bool Equals(FirebaseInitResult other) =>
            IsSuccess == other.IsSuccess
            && DependencyStatus == other.DependencyStatus
            && FailureReason == other.FailureReason
            && Attempts == other.Attempts
            && Duration == other.Duration
            && string.Equals(ErrorMessage, other.ErrorMessage, StringComparison.Ordinal)
            && ReferenceEquals(Exception, other.Exception);

        public override bool Equals(object? obj) => obj is FirebaseInitResult other && Equals(other);

        public override int GetHashCode() =>
            HashCode.Combine(IsSuccess, DependencyStatus, FailureReason, Attempts, Duration, ErrorMessage, Exception);

        public static bool operator ==(FirebaseInitResult left, FirebaseInitResult right) => left.Equals(right);

        public static bool operator !=(FirebaseInitResult left, FirebaseInitResult right) => !left.Equals(right);

        public override string ToString() =>
            IsSuccess
                ? $"Succeeded(Attempts={Attempts}, Duration={Duration.TotalMilliseconds:F1}ms)"
                : $"Failed(Reason={FailureReason}, Status={DependencyStatus}, Attempts={Attempts}, Duration={Duration.TotalMilliseconds:F1}ms)";
    }
}
