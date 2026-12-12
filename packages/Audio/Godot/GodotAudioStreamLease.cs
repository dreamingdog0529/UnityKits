using System;
using Godot;

namespace UnityKits.Audio.Godot
{
    /// <summary>
    /// 読み込んだ <see cref="AudioStream"/> と解放ハンドルをまとめて保持するリース。
    /// </summary>
    public readonly struct GodotAudioStreamLease : IDisposable
    {
        private readonly IDisposable? _releaseHandle;

        /// <summary>
        /// 指定した音声ストリームと任意の解放ハンドルからリースを生成する。
        /// </summary>
        public GodotAudioStreamLease(AudioStream stream, IDisposable? releaseHandle = null)
        {
            ArgumentNullException.ThrowIfNull(stream);
            Stream = stream;
            _releaseHandle = releaseHandle;
        }

        /// <summary>
        /// 再生対象の <see cref="AudioStream"/>。
        /// </summary>
        public AudioStream Stream { get; }

        /// <summary>
        /// 関連付けられた解放ハンドルを破棄する。
        /// </summary>
        public void Dispose() => _releaseHandle?.Dispose();
    }
}
