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

            var options = new AssetLoaderRegistrationOptions();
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

#if UNITYKITS_ASSETLOADING_ADDRESSABLES
        public AssetLoaderRegistrationBuilder WithAddressables()
        {
            _options.BackendFactory = static _ => Addressables.AddressablesAssetBackend.Default;
            _options.NullAssetPredicate ??= static asset =>
                asset is UnityEngine.Object unityObject && unityObject == null;
            return this;
        }
#endif

        public AssetLoaderRegistrationBuilder WithNullAssetPredicate(Func<object, bool>? predicate)
        {
            _options.NullAssetPredicate = predicate;
            return this;
        }

        public AssetLoaderRegistrationBuilder Configure(Action<AssetLoaderBuilder> configure)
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
        private List<Action<AssetLoaderBuilder>>? _configures;

        public Func<IObjectResolver, IAssetBackend>? BackendFactory { get; set; }

        public Func<object, bool>? NullAssetPredicate { get; set; }

        public void AddConfigure(Action<AssetLoaderBuilder> configure)
        {
            (_configures ??= new List<Action<AssetLoaderBuilder>>()).Add(configure);
        }

        public AssetLoader CreateLoader(IObjectResolver resolver)
        {
            var backend = BackendFactory is not null ? BackendFactory(resolver) : resolver.Resolve<IAssetBackend>();
            var builder = AssetLoader.Create(backend).WithNullAssetPredicate(NullAssetPredicate);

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
}
