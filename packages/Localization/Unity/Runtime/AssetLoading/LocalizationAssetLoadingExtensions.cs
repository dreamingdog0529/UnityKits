using System;
using UnityKits.AssetLoading;

namespace UnityKits.Localization.AssetLoading
{
    public static class LocalizationAssetLoadingExtensions
    {
        public static LocalizationBuilder WithAssetLoading(
            this LocalizationBuilder builder,
            IAssetLoader assetLoader,
            string sourceAddressTemplate = AssetLoadingTextTableLoader.DefaultSourceAddressTemplate,
            string translationAddressTemplate = AssetLoadingTextTableLoader.DefaultTranslationAddressTemplate
        )
        {
            if (builder is null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            var loader = new AssetLoadingTextTableLoader(
                assetLoader,
                sourceAddressTemplate,
                translationAddressTemplate
            );
            return builder.WithLoader(loader, ownsLoader: true);
        }
    }
}
