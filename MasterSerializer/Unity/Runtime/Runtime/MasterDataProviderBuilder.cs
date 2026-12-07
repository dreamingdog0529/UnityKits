using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace UnityKits.MasterSerializer
{
    /// <summary>
    /// <see cref="MasterDataProvider{TDatabase}"/> を構築するための Fluent Builder。
    /// </summary>
    public sealed class MasterDataProviderBuilder<TDatabase>
        where TDatabase : class
    {
        public const string DefaultKey = "MasterData";

        private readonly Func<byte[], TDatabase> _databaseFactory;
        private string _key = DefaultKey;
        private IMasterDataBinaryLoader? _loader;
        private ILogger<MasterDataProvider<TDatabase>>? _logger;
        private Func<DateTimeOffset>? _utcNowProvider;

        internal MasterDataProviderBuilder(Func<byte[], TDatabase> databaseFactory)
        {
            _databaseFactory = databaseFactory ?? throw new ArgumentNullException(nameof(databaseFactory));
        }

        public MasterDataProviderBuilder<TDatabase> WithKey(string key)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                throw new ArgumentException("Key must not be empty or whitespace.", nameof(key));
            }

            _key = key;
            return this;
        }

        public MasterDataProviderBuilder<TDatabase> WithAddress(string address) => WithKey(address);

        public MasterDataProviderBuilder<TDatabase> WithLoader(IMasterDataBinaryLoader loader)
        {
            _loader = loader ?? throw new ArgumentNullException(nameof(loader));
            return this;
        }

        public MasterDataProviderBuilder<TDatabase> WithLoader(
            Func<string, CancellationToken, ValueTask<byte[]>> loader
        )
        {
            if (loader == null)
            {
                throw new ArgumentNullException(nameof(loader));
            }

            _loader = new DelegateMasterDataBinaryLoader(loader);
            return this;
        }

        public MasterDataProviderBuilder<TDatabase> WithBytes(byte[] bytes)
        {
            if (bytes == null)
            {
                throw new ArgumentNullException(nameof(bytes));
            }

            _loader = new InMemoryMasterDataBinaryLoader(bytes);
            return this;
        }

        public MasterDataProviderBuilder<TDatabase> WithFile(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                throw new ArgumentException("File path must not be empty or whitespace.", nameof(filePath));
            }

            _key = filePath;
            _loader = new FileMasterDataBinaryLoader(filePath);
            return this;
        }

        public MasterDataProviderBuilder<TDatabase> WithLogger(ILogger<MasterDataProvider<TDatabase>>? logger)
        {
            _logger = logger;
            return this;
        }

        public MasterDataProviderBuilder<TDatabase> WithTimeProvider(Func<DateTimeOffset> utcNowProvider)
        {
            _utcNowProvider = utcNowProvider ?? throw new ArgumentNullException(nameof(utcNowProvider));
            return this;
        }

        public MasterDataProvider<TDatabase> Build()
        {
            if (_loader == null)
            {
                throw new InvalidOperationException(
                    "A binary loader must be configured before calling Build(). Call WithLoader, WithBytes, WithFile, or an adapter extension such as WithAddressables."
                );
            }

            return new MasterDataProvider<TDatabase>(_key, _loader, _databaseFactory, _logger, _utcNowProvider);
        }
    }
}
