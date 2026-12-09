using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using UnityEngine;
using UnityKits.MasterSerializer.Addressables;
using UnityKits.MasterSerializer.Unity;
using VContainer;

namespace UnityKits.MasterSerializer
{
    public sealed class MasterDataRegistrationBuilder<TDatabase>
        where TDatabase : class
    {
        private readonly IContainerBuilder _containerBuilder;
        private readonly MasterDataProviderConfig<TDatabase> _config;

        internal MasterDataRegistrationBuilder(
            IContainerBuilder containerBuilder,
            MasterDataProviderConfig<TDatabase> config
        )
        {
            _containerBuilder = containerBuilder;
            _config = config;
        }

        public MasterDataRegistrationBuilder<TDatabase> WithKey(string key)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                throw new ArgumentException("Key must not be empty or whitespace.", nameof(key));
            }

            _config.Key = key;
            return this;
        }

        public MasterDataRegistrationBuilder<TDatabase> WithAddress(string address) => WithKey(address);

        public MasterDataRegistrationBuilder<TDatabase> WithRuntimeSettings(MasterDataRuntimeSettings settings)
        {
            if (settings == null)
            {
                throw new ArgumentNullException(nameof(settings));
            }

            return WithKey(settings.Key);
        }

        public MasterDataRegistrationBuilder<TDatabase> WithLoader(IMasterDataBinaryLoader loader)
        {
            _config.Loader = loader ?? throw new ArgumentNullException(nameof(loader));
            _config.LoaderType = null;
            return this;
        }

        public MasterDataRegistrationBuilder<TDatabase> WithLoader(
            Func<string, CancellationToken, ValueTask<byte[]>> loader
        )
        {
            if (loader == null)
            {
                throw new ArgumentNullException(nameof(loader));
            }

            return WithLoader(new DelegateMasterDataBinaryLoader(loader));
        }

        public MasterDataRegistrationBuilder<TDatabase> WithLoader<TLoader>()
            where TLoader : class, IMasterDataBinaryLoader
        {
            _containerBuilder.Register<TLoader>(Lifetime.Singleton);
            _config.Loader = null;
            _config.LoaderType = typeof(TLoader);
            return this;
        }

        public MasterDataRegistrationBuilder<TDatabase> WithAddressables() =>
            WithLoader<AddressablesMasterDataBinaryLoader>();

        public MasterDataRegistrationBuilder<TDatabase> WithAddressables(string address) =>
            WithAddress(address).WithLoader<AddressablesMasterDataBinaryLoader>();

        public MasterDataRegistrationBuilder<TDatabase> WithAddressables(MasterDataRuntimeSettings settings) =>
            WithRuntimeSettings(settings).WithLoader<AddressablesMasterDataBinaryLoader>();

        public MasterDataRegistrationBuilder<TDatabase> WithBytes(byte[] bytes)
        {
            if (bytes == null)
            {
                throw new ArgumentNullException(nameof(bytes));
            }

            return WithLoader(new InMemoryMasterDataBinaryLoader(bytes));
        }

        public MasterDataRegistrationBuilder<TDatabase> WithFile(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                throw new ArgumentException("File path must not be empty or whitespace.", nameof(filePath));
            }

            _config.Key = filePath;
            return WithLoader(new FileMasterDataBinaryLoader(filePath));
        }

        public MasterDataRegistrationBuilder<TDatabase> WithTextAsset(TextAsset textAsset)
        {
            if (textAsset == null)
            {
                throw new ArgumentNullException(nameof(textAsset));
            }

            if (!string.IsNullOrWhiteSpace(textAsset.name))
            {
                _config.Key = textAsset.name;
            }

            return WithLoader(new TextAssetMasterDataBinaryLoader(textAsset));
        }

        public MasterDataRegistrationBuilder<TDatabase> WithResources(string? resourcePath = null)
        {
            if (!string.IsNullOrWhiteSpace(resourcePath))
            {
                _config.Key = resourcePath!;
            }

            return WithLoader(new ResourcesMasterDataBinaryLoader());
        }

        public MasterDataRegistrationBuilder<TDatabase> Configure(
            Action<MasterDataProviderBuilder<TDatabase>, IObjectResolver> configure
        )
        {
            if (configure == null)
            {
                throw new ArgumentNullException(nameof(configure));
            }

            _config.Configure += configure;
            return this;
        }
    }

    internal sealed class MasterDataProviderConfig<TDatabase>
        where TDatabase : class
    {
        public string? Key;
        public IMasterDataBinaryLoader? Loader;
        public Type? LoaderType;
        public Action<MasterDataProviderBuilder<TDatabase>, IObjectResolver>? Configure;
    }

    public static class MasterDataVContainerExtensions
    {
        public static MasterDataRegistrationBuilder<TDatabase> RegisterMasterData<TDatabase>(
            this IContainerBuilder builder,
            Func<byte[], TDatabase> databaseFactory,
            Lifetime lifetime = Lifetime.Singleton
        )
            where TDatabase : class
        {
            if (builder == null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            if (databaseFactory == null)
            {
                throw new ArgumentNullException(nameof(databaseFactory));
            }

            var config = new MasterDataProviderConfig<TDatabase>();
            builder
                .Register(
                    resolver =>
                    {
                        var providerBuilder = MasterDataProvider.Create(databaseFactory);
                        if (!string.IsNullOrWhiteSpace(config.Key))
                        {
                            providerBuilder.WithKey(config.Key!);
                        }

                        if (config.Loader != null)
                        {
                            providerBuilder.WithLoader(config.Loader);
                        }
                        else if (config.LoaderType != null)
                        {
                            providerBuilder.WithLoader((IMasterDataBinaryLoader)resolver.Resolve(config.LoaderType));
                        }
                        else if (
                            resolver.TryResolve(typeof(IMasterDataBinaryLoader), out var resolvedLoader)
                            && resolvedLoader is IMasterDataBinaryLoader loader
                        )
                        {
                            providerBuilder.WithLoader(loader);
                        }

                        if (
                            resolver.TryResolve(typeof(ILogger<MasterDataProvider<TDatabase>>), out var resolvedLogger)
                            && resolvedLogger is ILogger<MasterDataProvider<TDatabase>> logger
                        )
                        {
                            providerBuilder.WithLogger(logger);
                        }

                        config.Configure?.Invoke(providerBuilder, resolver);
                        return providerBuilder.Build();
                    },
                    lifetime
                )
                .AsSelf()
                .AsImplementedInterfaces();

            return new MasterDataRegistrationBuilder<TDatabase>(builder, config);
        }
    }
}
