using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Firebase.Core
{
    public sealed class FirebaseCoreBuilder
    {
        public const int DefaultMaxRetryAttempts = 10;
        public static readonly TimeSpan DefaultRetryDelay = TimeSpan.FromMilliseconds(500);

        private readonly IFirebaseBackend _backend;
        private int _maxRetryAttempts = DefaultMaxRetryAttempts;
        private TimeSpan _retryDelay = DefaultRetryDelay;
        private TimeSpan? _timeout;
        private Func<Exception, bool> _retryPredicate = DefaultRetryPredicate;
        private Func<TimeSpan, CancellationToken, Task>? _delayProvider;
        private Action<FirebaseInitResult>? _failureHandler;
        private bool _autoStart;
        private List<Action<FirebaseInitState>>? _stateChangedHandlers;
        private List<Action<FirebaseInitResult>>? _initializedHandlers;
        private List<Action<FirebaseInitResult>>? _initializationFailedHandlers;
        private List<Action<FirebaseCoreStats>>? _statsChangedHandlers;

        internal FirebaseCoreBuilder(IFirebaseBackend backend)
        {
            _backend = backend;
        }

        public FirebaseCoreBuilder WithMaxRetryAttempts(int maxRetryAttempts)
        {
            if (maxRetryAttempts < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxRetryAttempts),
                    maxRetryAttempts,
                    "Max retry attempts must be at least 1."
                );
            }

            _maxRetryAttempts = maxRetryAttempts;
            return this;
        }

        public FirebaseCoreBuilder WithRetryDelay(TimeSpan retryDelay)
        {
            if (retryDelay < TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(retryDelay),
                    retryDelay,
                    "Retry delay must not be negative."
                );
            }

            _retryDelay = retryDelay;
            return this;
        }

        public FirebaseCoreBuilder WithTimeout(TimeSpan? timeout)
        {
            if (timeout.HasValue && timeout.Value <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(timeout), timeout, "Timeout must be greater than zero.");
            }

            _timeout = timeout;
            return this;
        }

        public FirebaseCoreBuilder WithRetryPredicate(Func<Exception, bool> predicate)
        {
            _retryPredicate = predicate ?? throw new ArgumentNullException(nameof(predicate));
            return this;
        }

        public FirebaseCoreBuilder WithDelayProvider(Func<TimeSpan, CancellationToken, Task> delayProvider)
        {
            _delayProvider = delayProvider ?? throw new ArgumentNullException(nameof(delayProvider));
            return this;
        }

        public FirebaseCoreBuilder WithFailureHandler(Action<FirebaseInitResult>? handler)
        {
            _failureHandler = handler;
            return this;
        }

        public FirebaseCoreBuilder AutoStart(bool enabled = true)
        {
            _autoStart = enabled;
            return this;
        }

        public FirebaseCoreBuilder OnStateChanged(Action<FirebaseInitState> handler)
        {
            if (handler is null)
            {
                throw new ArgumentNullException(nameof(handler));
            }

            (_stateChangedHandlers ??= new List<Action<FirebaseInitState>>()).Add(handler);
            return this;
        }

        public FirebaseCoreBuilder OnInitialized(Action<FirebaseInitResult> handler)
        {
            if (handler is null)
            {
                throw new ArgumentNullException(nameof(handler));
            }

            (_initializedHandlers ??= new List<Action<FirebaseInitResult>>()).Add(handler);
            return this;
        }

        public FirebaseCoreBuilder OnInitializationFailed(Action<FirebaseInitResult> handler)
        {
            if (handler is null)
            {
                throw new ArgumentNullException(nameof(handler));
            }

            (_initializationFailedHandlers ??= new List<Action<FirebaseInitResult>>()).Add(handler);
            return this;
        }

        public FirebaseCoreBuilder OnStatsChanged(Action<FirebaseCoreStats> handler)
        {
            if (handler is null)
            {
                throw new ArgumentNullException(nameof(handler));
            }

            (_statsChangedHandlers ??= new List<Action<FirebaseCoreStats>>()).Add(handler);
            return this;
        }

        public FirebaseCoreService Build()
        {
            var service = new FirebaseCoreService(
                _backend,
                _maxRetryAttempts,
                _retryDelay,
                _timeout,
                _retryPredicate,
                _delayProvider ?? DefaultDelayAsync,
                _failureHandler
            );

            if (_stateChangedHandlers is not null)
            {
                for (var i = 0; i < _stateChangedHandlers.Count; i++)
                {
                    service.StateChanged += _stateChangedHandlers[i];
                }
            }

            if (_initializedHandlers is not null)
            {
                for (var i = 0; i < _initializedHandlers.Count; i++)
                {
                    service.Initialized += _initializedHandlers[i];
                }
            }

            if (_initializationFailedHandlers is not null)
            {
                for (var i = 0; i < _initializationFailedHandlers.Count; i++)
                {
                    service.InitializationFailed += _initializationFailedHandlers[i];
                }
            }

            if (_statsChangedHandlers is not null)
            {
                for (var i = 0; i < _statsChangedHandlers.Count; i++)
                {
                    service.StatsChanged += _statsChangedHandlers[i];
                }
            }

            if (_autoStart)
            {
                service.StartBackgroundInitialization();
            }

            return service;
        }

        private static bool DefaultRetryPredicate(Exception exception) => exception is InvalidOperationException;

        // Unity プレイヤーループが止まっても背面起動で進行できるよう Task.Delay を使用する
        private static Task DefaultDelayAsync(TimeSpan delay, CancellationToken cancellationToken) =>
            delay == TimeSpan.Zero ? Task.CompletedTask : Task.Delay(delay, cancellationToken);
    }
}
