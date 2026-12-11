using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Godot;

namespace UnityKits.Audio.Godot
{
    /// <summary>
    /// <see cref="ResourceLoader"/> を用いて Godot のリソースパスから <see cref="AudioStream"/> を読み込む既定ローダ。
    /// </summary>
    public sealed class GodotResourceAudioStreamLoader : IGodotAudioStreamLoader
    {
        /// <summary>
        /// ステートレスな共有インスタンス。
        /// </summary>
        public static GodotResourceAudioStreamLoader Shared { get; } = new();

        /// <inheritdoc />
        public ValueTask<GodotAudioStreamLease> LoadAsync(string address, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(address))
            {
                throw new ArgumentException("Audio address cannot be null or whitespace.", nameof(address));
            }

            cancellationToken.ThrowIfCancellationRequested();

            if (!ResourceLoader.Exists(address))
            {
                throw new FileNotFoundException($"Audio stream resource not found at '{address}'.", address);
            }

            var stream = ResourceLoader.Load<AudioStream>(address);
            if (stream is null)
            {
                throw new InvalidOperationException($"Resource at '{address}' could not be loaded as an AudioStream.");
            }

            return new ValueTask<GodotAudioStreamLease>(new GodotAudioStreamLease(stream));
        }
    }
}
