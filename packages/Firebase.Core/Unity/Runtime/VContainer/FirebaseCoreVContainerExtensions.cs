using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using VContainer;
using VContainer.Unity;

namespace UnityKits.Firebase.Core.VContainer
{
    public static class FirebaseCoreVContainerExtensions
    {
        public static FirebaseCoreRegistrationBuilder RegisterFirebaseCore(
            this IContainerBuilder builder,
            Lifetime lifetime = Lifetime.Singleton
        )
        {
            if (builder is null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            var options = new FirebaseCoreRegistrationOptions();
            builder.Register(resolver => options.CreateCore(resolver), lifetime).As<IFirebaseCore>();
            builder.RegisterEntryPoint<FirebaseCoreAutoStarter>().WithParameter(options);
            return new FirebaseCoreRegistrationBuilder(builder, options);
        }

        public static void RegisterDisabledFirebaseCore(this IContainerBuilder builder)
        {
            if (builder is null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            builder.RegisterInstance<IFirebaseCore>(FirebaseCore.Disabled);
        }
    }

    public sealed class FirebaseCoreRegistrationBuilder
    {
        private readonly IContainerBuilder _containerBuilder;
        private readonly FirebaseCoreRegistrationOptions _options;

        internal FirebaseCoreRegistrationBuilder(
            IContainerBuilder containerBuilder,
            FirebaseCoreRegistrationOptions options
        )
        {
            _containerBuilder = containerBuilder;
            _options = options;
        }

        public FirebaseCoreRegistrationBuilder WithBackend(IFirebaseBackend backend)
        {
            if (backend is null)
            {
                throw new ArgumentNullException(nameof(backend));
            }

            _options.Disabled = false;
            _options.BackendFactory = _ => backend;
            return this;
        }

        public FirebaseCoreRegistrationBuilder WithBackend(Func<IObjectResolver, IFirebaseBackend> backendFactory)
        {
            _options.Disabled = false;
            _options.BackendFactory = backendFactory ?? throw new ArgumentNullException(nameof(backendFactory));
            return this;
        }

        public FirebaseCoreRegistrationBuilder WithBackend<TBackend>(Lifetime lifetime = Lifetime.Singleton)
            where TBackend : class, IFirebaseBackend
        {
            _options.Disabled = false;
            _containerBuilder.Register<TBackend>(lifetime).AsSelf().As<IFirebaseBackend>();
            _options.BackendFactory = static resolver => resolver.Resolve<TBackend>();
            return this;
        }

        public FirebaseCoreRegistrationBuilder WithDisabled()
        {
            _options.Disabled = true;
            _options.BackendFactory = null;
            return this;
        }

#if UNITYKITS_FIREBASECORE_APP
        public FirebaseCoreRegistrationBuilder WithFirebaseApp(
            global::Firebase.AppOptions? options = null,
            string? appName = null,
            global::Firebase.LogLevel? logLevel = null
        )
        {
            if (appName is not null && string.IsNullOrWhiteSpace(appName))
            {
                throw new ArgumentException("App name must not be empty or whitespace.", nameof(appName));
            }

            if (appName is not null && options is null)
            {
                throw new ArgumentNullException(
                    nameof(options),
                    "AppOptions must be provided when specifying an app name."
                );
            }

            _options.Disabled = false;
            _options.BackendFactory = _ =>
                options is null && appName is null && !logLevel.HasValue
                    ? App.FirebaseAppBackend.Default
                    : new App.FirebaseAppBackend(options, appName, logLevel);
            return this;
        }
#endif

        public FirebaseCoreRegistrationBuilder WithMaxRetryAttempts(int maxRetryAttempts)
        {
            if (maxRetryAttempts < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxRetryAttempts),
                    maxRetryAttempts,
                    "Max retry attempts must be at least 1."
                );
            }

            _options.AddConfigure(builder => builder.WithMaxRetryAttempts(maxRetryAttempts));
            return this;
        }

        public FirebaseCoreRegistrationBuilder WithRetryDelay(TimeSpan retryDelay)
        {
            if (retryDelay < TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(retryDelay),
                    retryDelay,
                    "Retry delay must not be negative."
                );
            }

            _options.AddConfigure(builder => builder.WithRetryDelay(retryDelay));
            return this;
        }

        public FirebaseCoreRegistrationBuilder WithTimeout(TimeSpan? timeout)
        {
            if (timeout.HasValue && timeout.Value <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(timeout), timeout, "Timeout must be greater than zero.");
            }

            _options.AddConfigure(builder => builder.WithTimeout(timeout));
            return this;
        }

        public FirebaseCoreRegistrationBuilder AutoStart(bool enabled = true)
        {
            _options.AutoStart = enabled;
            return this;
        }

        public FirebaseCoreRegistrationBuilder Configure(Action<FirebaseCoreBuilder> configure)
        {
            if (configure is null)
            {
                throw new ArgumentNullException(nameof(configure));
            }

            _options.AddConfigure(configure);
            return this;
        }
    }

    internal sealed class FirebaseCoreRegistrationOptions
    {
        private List<Action<FirebaseCoreBuilder>>? _configures;

        public bool Disabled { get; set; }

        public bool AutoStart { get; set; } = true;

        public Func<IObjectResolver, IFirebaseBackend>? BackendFactory { get; set; }

        public void AddConfigure(Action<FirebaseCoreBuilder> configure)
        {
            (_configures ??= new List<Action<FirebaseCoreBuilder>>()).Add(configure);
        }

        public IFirebaseCore CreateCore(IObjectResolver resolver)
        {
            if (Disabled)
            {
                return FirebaseCore.Disabled;
            }

            IFirebaseBackend? backend = null;
            if (BackendFactory is not null)
            {
                backend = BackendFactory(resolver);
            }
#if UNITYKITS_FIREBASECORE_APP
            else
            {
                backend = App.FirebaseAppBackend.Default;
            }
#endif

            if (backend is null)
            {
                return FirebaseCore.Disabled;
            }

            var builder = FirebaseCore.Create(backend).AutoStart(false);
            var logger = resolver.ResolveOrDefault<ILogger<FirebaseCoreService>>();
            if (logger is not null)
            {
                builder.OnInitializationFailed(result =>
                {
                    if (result.Exception is not null)
                    {
                        logger.LogError(
                            result.Exception,
                            "Firebase initialization failed ({FailureReason}, {DependencyStatus}): {ErrorMessage}",
                            result.FailureReason,
                            result.DependencyStatus,
                            result.ErrorMessage
                        );
                    }
                    else
                    {
                        logger.LogError(
                            "Firebase initialization failed ({FailureReason}, {DependencyStatus}): {ErrorMessage}",
                            result.FailureReason,
                            result.DependencyStatus,
                            result.ErrorMessage
                        );
                    }
                });
            }

            if (_configures is not null)
            {
                for (var i = 0; i < _configures.Count; i++)
                {
                    _configures[i](builder);
                }
            }

            return builder.Build();
        }
    }

    internal sealed class FirebaseCoreAutoStarter : IStartable
    {
        private readonly IObjectResolver _resolver;
        private readonly FirebaseCoreRegistrationOptions _options;

        public FirebaseCoreAutoStarter(IObjectResolver resolver, FirebaseCoreRegistrationOptions options)
        {
            _resolver = resolver;
            _options = options;
        }

        public void Start()
        {
            if (_options.AutoStart && !_options.Disabled)
            {
                _resolver.Resolve<IFirebaseCore>().StartBackgroundInitialization();
            }
        }
    }
}
