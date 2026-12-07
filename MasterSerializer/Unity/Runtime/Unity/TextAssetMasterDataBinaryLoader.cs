using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace UnityKits.MasterSerializer.Unity
{
    /// <summary>
    /// 直接参照した <see cref="TextAsset"/> からバイナリを読み込むローダ。
    /// </summary>
    public sealed class TextAssetMasterDataBinaryLoader : IMasterDataBinaryLoader
    {
        private readonly TextAsset _textAsset;

        public TextAssetMasterDataBinaryLoader(TextAsset textAsset)
        {
            _textAsset = textAsset != null ? textAsset : throw new ArgumentNullException(nameof(textAsset));
        }

        public ValueTask<byte[]> LoadAsync(string key, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_textAsset == null)
            {
                throw new MasterDataLoadException($"Referenced TextAsset for '{key}' has been destroyed.");
            }

            return new ValueTask<byte[]>(_textAsset.bytes);
        }
    }
}
