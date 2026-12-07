using System;
using UnityKits.MasterSerializer.Unity;

namespace UnityKits.MasterSerializer.Addressables
{
    public static class MasterDataProviderAddressablesExtensions
    {
        public static MasterDataProviderBuilder<TDatabase> WithAddressables<TDatabase>(
            this MasterDataProviderBuilder<TDatabase> builder
        )
            where TDatabase : class
        {
            if (builder == null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            return builder.WithLoader(new AddressablesMasterDataBinaryLoader());
        }

        public static MasterDataProviderBuilder<TDatabase> WithAddressables<TDatabase>(
            this MasterDataProviderBuilder<TDatabase> builder,
            string address
        )
            where TDatabase : class
        {
            if (builder == null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            return builder.WithAddress(address).WithLoader(new AddressablesMasterDataBinaryLoader());
        }

        public static MasterDataProviderBuilder<TDatabase> WithAddressables<TDatabase>(
            this MasterDataProviderBuilder<TDatabase> builder,
            MasterDataRuntimeSettings settings
        )
            where TDatabase : class
        {
            if (builder == null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            return builder.WithRuntimeSettings(settings).WithLoader(new AddressablesMasterDataBinaryLoader());
        }
    }
}
