# UnityKits.Audio

外部依存ゼロの Pure C# コアによる階層オーディオチャネル（音量・ミュート・ポーズ・ピッチ伝播とスコープ制御）と、Unity 再生層・`AssetLoading` 連携・ソースジェネレータを提供するパッケージです。

- バージョン: `0.3.0`
- Unity 前提: `6000.6`
- 構成: v2 + Fluent 標準形（コアは C# イベント + `ValueTask`、R3 / VContainer / AssetLoading / Debug は `versionDefines` 任意アダプタ）

## 使い方

### 1. チャネル階層の定義（Source Generator）

`[AudioChannels]` を付けた入れ子の `partial` クラスで階層を定義すると、ソースジェネレータが `AudioChannel` 継承・`IAudioChannelSet` 実装・コンストラクタ連鎖・子プロパティを自動生成します。

```csharp
using UnityKits.Audio;

[AudioChannels]
public sealed partial class AudioChannels
{
    public sealed partial class GeneralChannel
    {
        public sealed partial class BgmChannel
        {
            public sealed partial class LobbyChannel { }
        }

        public sealed partial class SeChannel { }
    }
}
```

### 2. 構築と再生（`AssetLoading` 連携 + Fluent API）

音声クリップの読み込み・キャッシュ・重複排除は `UnityKits.AssetLoading` へ委譲します。

```csharp
using UnityKits.AssetLoading;
using UnityKits.AssetLoading.Addressables;
using UnityKits.Audio;
using UnityKits.Audio.AssetLoading;
using UnityKits.Audio.Unity;

using var assetLoader = AddressablesAssetBackend.CreateLoader().Build();
using var audio = assetLoader
    .CreateAudio<AudioChannels>()
    .WithPooledSourceCount(16)
    .WithMixerGroup(c => c.General.Bgm, bgmMixerGroup)
    .Build();

// BGM（排他再生 + クロスフェード）
await audio
    .PlayExclusive(audio.Channels.General.Bgm, "bgm/title")
    .WithVolume(0.8f)
    .WithFade(fadeInSeconds: 1.0f, fadeOutSeconds: 1.0f)
    .Loop()
    .StartAsync(destroyCancellationToken);

// SE（重複再生 + ピッチ指定）
await audio
    .PlayOverlapping(audio.Channels.General.Se, "se/click")
    .WithPitch(1.1f)
    .StartAsync(destroyCancellationToken);

// チャネル操作（Fluent + スコープ制御）
audio.Channels.General.Bgm.SetVolume(0.7f).SetPitch(1.0f);
using var duck = audio.Channels.General.Bgm.VolumeScope(0.3f); // ダッキング
using var pause = audio.PauseAllScope();
```

### 3. 任意アダプタ

- **R3 (`UnityKits.Audio.R3`)**: `ObserveVolume`, `ObserveEffectiveVolume`, `ObserveIsMuted`, `ObserveIsEffectivelyMuted`, `ObserveIsPaused`, `ObserveIsEffectivelyPaused`, `ObservePitch`, `ObserveEffectivePitch`, `ObserveIsPlaying`, `ObserveCurrentAddress`, `ObservePlayed`, `ObserveStopped`（未購読コスト 0）
- **AssetLoading (`UnityKits.Audio.AssetLoading`)**: `AssetLoadingAudioClipLoader`, `assetLoader.CreateAudio<TChannels>()`
- **VContainer (`UnityKits.Audio.VContainer`)**: `builder.RegisterAudio<TChannels>()`（`.WithPooledSourceCount(...)`, `.WithClipLoader(...)`, `.WithMixerGroup(...)`, `.Configure(...)`）
- **Debug (`UnityKits.Audio.Debug`)**: `audio.BindDebug(hub)`（全チャネルの音量・ピッチ・ミュート・ポーズ・再生状態のライブ観測と制御）

## 導入

UPM パッケージ名: `com.dreamingdog0529.audio`（`dependencies: {}`、任意アダプタは導入済みパッケージに応じて `versionDefines` で自動有効化されます）。
