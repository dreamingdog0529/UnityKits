using System;
using System.Collections.Generic;
using VContainer;

namespace UnityKits.AssetLoading.VContainer
{
    public static class AssetLoadingVContainerExtensions
    {
        public static AssetLoaderRegistrationBuilder RegisterAssetLoading(
            this IContainerBuilder builder,
            Lifetime lifetime = Lifetime.Singleton
        )
        {
            if (builder is null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            var options = new AssetLoaderRegistrationOptions(clearAfterCreate: lifetime == Lifetime.Singleton);
            builder.Register(resolver => options.CreateLoader(resolver), lifetime).AsSelf().As<IAssetLoader>();
            return new AssetLoaderRegistrationBuilder(builder, options);
        }
    }

    public sealed class AssetLoaderRegistrationBuilder
    {
        private readonly IContainerBuilder _containerBuilder;
        private readonly AssetLoaderRegistrationOptions _options;

        internal AssetLoaderRegistrationBuilder(
            IContainerBuilder containerBuilder,
            AssetLoaderRegistrationOptions options
        )
        {
            _containerBuilder = containerBuilder;
            _options = options;
        }

        public AssetLoaderRegistrationBuilder WithBackend(IAssetBackend backend)
        {
            if (backend is null)
            {
                throw new ArgumentNullException(nameof(backend));
            }

            _options.BackendFactory = _ => backend;
            return this;
        }

        public AssetLoaderRegistrationBuilder WithBackend(Func<IObjectResolver, IAssetBackend> backendFactory)
        {
            _options.BackendFactory = backendFactory ?? throw new ArgumentNullException(nameof(backendFactory));
            return this;
        }

        public AssetLoaderRegistrationBuilder WithBackend<TBackend>(Lifetime lifetime = Lifetime.Singleton)
            where TBackend : class, IAssetBackend
        {
            _containerBuilder.Register<TBackend>(lifetime).AsSelf().As<IAssetBackend>();
            _options.BackendFactory = static resolver => resolver.Resolve<TBackend>();
            return this;
        }

        public AssetLoaderRegistrationBuilder WithAddressables()
        {
            _options.BackendFactory = static _ => AddressablesAssetBackend.Default;
            return this;
        }

        public AssetLoaderRegistrationBuilder Configure(Action<AssetLoader> configure)
        {
            if (configure is null)
            {
                throw new ArgumentNullException(nameof(configure));
            }

            _options.AddConfigure(configure);
            return this;
        }
    }

    internal sealed class AssetLoaderRegistrationOptions
    {
        private readonly bool _clearAfterCreate;
        private List<Action<AssetLoader>>? _configures;

        public AssetLoaderRegistrationOptions(bool clearAfterCreate)
        {
            _clearAfterCreate = clearAfterCreate;
        }

        public Func<IObjectResolver, IAssetBackend>? BackendFactory { get; set; }

        public void AddConfigure(Action<AssetLoader> configure)
        {
            (_configures ??= new List<Action<AssetLoader>>()).Add(configure);
        }

        public AssetLoader CreateLoader(IObjectResolver resolver)
        {
            AssetLoader? loader = null;
            try
            {
                IAssetBackend backend;
                if (BackendFactory is not null)
                {
                    backend = BackendFactory(resolver)
                        ?? throw new InvalidOperationException("Configured asset backend factory returned null.");
                }
                else if (
                    resolver.TryResolve(typeof(IAssetBackend), out var resolved) && resolved is IAssetBackend typed
                )
                {
                    backend = typed;
                }
                else
                {
                    backend = AddressablesAssetBackend.Default;
                }

                loader = new AssetLoader(backend);

                if (_configures is not null)
                {
                    for (var i = 0; i < _configures.Count; i++)
                    {
                        _configures[i](loader);
                    }
                }

                return loader;
            }
            catch
            {
                loader?.Dispose();
                throw;
            }
            finally
            {
                if (_clearAfterCreate)
                {
                    Clear();
                }
            }
        }

        private void Clear()
        {
            BackendFactory = null;
            _configures?.Clear();
            _configures = null;
        }
    }
}
