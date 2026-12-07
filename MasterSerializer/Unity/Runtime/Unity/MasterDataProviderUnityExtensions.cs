using System;
using UnityEngine;

namespace UnityKits.MasterSerializer.Unity
{
    public static class MasterDataProviderUnityExtensions
    {
        public static MasterDataProviderBuilder<TDatabase> WithRuntimeSettings<TDatabase>(
            this MasterDataProviderBuilder<TDatabase> builder,
            MasterDataRuntimeSettings settings
        )
            where TDatabase : class
        {
            if (builder == null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            if (settings == null)
            {
                throw new ArgumentNullException(nameof(settings));
            }

            return builder.WithKey(settings.Key);
        }

        public static MasterDataProviderBuilder<TDatabase> WithTextAsset<TDatabase>(
            this MasterDataProviderBuilder<TDatabase> builder,
            TextAsset textAsset
        )
            where TDatabase : class
        {
            if (builder == null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            if (textAsset == null)
            {
                throw new ArgumentNullException(nameof(textAsset));
            }

            if (!string.IsNullOrWhiteSpace(textAsset.name))
            {
                builder.WithKey(textAsset.name);
            }

            return builder.WithLoader(new TextAssetMasterDataBinaryLoader(textAsset));
        }

        public static MasterDataProviderBuilder<TDatabase> WithResources<TDatabase>(
            this MasterDataProviderBuilder<TDatabase> builder,
            string? resourcePath = null
        )
            where TDatabase : class
        {
            if (builder == null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            if (!string.IsNullOrWhiteSpace(resourcePath))
            {
                builder.WithKey(resourcePath!);
            }

            return builder.WithLoader(new ResourcesMasterDataBinaryLoader());
        }
    }
}
