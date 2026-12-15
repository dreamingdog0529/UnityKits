# UnityKits.Audio

階層オーディオチャネルによる音量・ミュート・ポーズ・ピッチ伝播とスコープ制御、3D 空間再生・再生ハンドル・優先度ベースボイス奪取を備えた Unity 再生層、`AssetLoading` 連携、ソースジェネレータを提供するパッケージ。

- バージョン: `0.3.0`
- Unity 前提: `6000.6`
- 構成と範囲:
  - **純 .NET パッケージ（`netstandard2.1` コア）**: `UnityKits.Audio` にチャネル階層・`AudioDefinition`・`AudioPlayRequest`・`AudioPosition`・`IAudioPositionSource`・`AudioSpatialSettings`・`AudioPlaybackHandle`・`NullAudioBackend`・ソースジェネレータを収録し、`UnityKits.Audio.R3` で R3 購読アダプタを提供する。Unity ランタイム非依存で単体テストやヘッドレス環境でも利用できる。プロジェクトは `packages/Audio/src/UnityKits.Audio/UnityKits.Audio.csproj` と `packages/Audio/src/UnityKits.Audio.R3/UnityKits.Audio.R3.csproj` と `packages/Audio/src/UnityKits.Audio.SourceGenerator/UnityKits.Audio.SourceGenerator.csproj`。
  - **Unity 再生層（UPM アセンブリ `UnityKits.Audio`）**: 純 C# コアに Unity 再生バックエンドとして `UnityAudio`・`UnityAudioBuilder<TChannels>`・`IAudioResourceLoader`・`AudioResourceLease`・`AudioUnityExtensions`・ボイスプールを統合している。**`Microsoft.Extensions.Logging.Abstractions.dll` の導入が前提**。
  - **Godot 4 .NET 再生層（NuGet `UnityKits.Audio.Godot`）**: `packages/Audio/Godot/UnityKits.Audio.Godot.csproj` として提供する。`GodotAudio`・`GodotAudioBuilder<TChannels>`・`GodotAudioBackend`・`IGodotAudioStreamLoader`・`GodotAudioStreamLease`・`GodotResourceAudioStreamLoader`・`Node3DPositionSource`・`AudioGodotExtensions` を収録し、Godot の `AudioStreamPlayer` / `AudioStreamPlayer3D` と `AudioServer` バスへ接続する。`UnityKits.AssetLoading` には依存しない。
  - **任意アダプタ**: R3 / VContainer / AssetLoading / Debug は `versionDefines` により導入済みパッケージに応じて自動有効化される。

## 入れ方

### Unity UPM

UPM で導入する。

```json
"com.dreamingdog0529.audio": "https://github.com/dreamingdog0529/UnityKits.git?path=/packages/Audio/Unity"
```

任意アダプタは導入済みパッケージに応じて `versionDefines` で自動有効化される。

Unity 環境で `UnityKits.Audio` および `UnityKits.Audio.VContainer` を使用する場合は `Microsoft.Extensions.Logging.Abstractions.dll` を導入する。`UnityKits.Audio.Debug` を使用する場合は加えて `System.Text.Json.dll` が必要。

### Godot 4 .NET

Godot プロジェクトの `.csproj` から `UnityKits.Audio.Godot.csproj` を参照するか、NuGet パッケージ `UnityKits.Audio.Godot` を導入する。ビルド時にリポジトリ直下の `.local-feed` へ NuGet パッケージも生成されるため、ローカルフィード経由でも導入できる。

```xml
<ItemGroup>
  <ProjectReference Include="path/to/packages/Audio/Godot/UnityKits.Audio.Godot.csproj" />
</ItemGroup>
```

## 使い方

### 1. チャネル階層の定義（Source Generator）

`[AudioChannels]` を付けた入れ子の `partial` クラスで階層を定義すると、ソースジェネレータが `AudioChannel` 継承・`IAudioChannelSet` 実装・コンストラクタ連鎖・子プロパティを自動生成する。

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

### 2. 構築と基本再生（`AudioResource` / `AudioRandomContainer` 対応）

音声リソースの読み込み・キャッシュ・重複排除は `IAudioResourceLoader` / `AudioResourceLease` を通じて行い、`AudioClip` と `AudioRandomContainer`（`UnityEngine.Audio.AudioResource`）を統一的に再生できる。`UnityKits.AssetLoading` と組み合わせる場合は `CreateAudio<TChannels>()` または `AsAudioResourceLoader()` を使用する。

```csharp
using UnityKits.AssetLoading;
using UnityKits.Audio;
using UnityKits.Audio.AssetLoading;

using var assetLoader = new AssetLoader();
using var audio = assetLoader
    .CreateAudio<AudioChannels>()
    .WithPooledSourceCount(16)
    .WithListenerTransform(mainCamera.transform)
    .WithMixerGroup(c => c.General.Bgm, bgmMixerGroup)
    .Build();

// BGM（排他再生 + クロスフェード）
await audio
    .PlayExclusive(audio.Channels.General.Bgm, "bgm/title")
    .WithVolume(0.8f)
    .WithFade(fadeInSeconds: 1.0f, fadeOutSeconds: 1.0f)
    .Loop()
    .StartAsync(destroyCancellationToken);

// SE（重複再生 + ピッチ指定、AudioClip / AudioRandomContainer のどちらも同一 API で再生可能）
await audio
    .PlayOverlapping(audio.Channels.General.Se, "se/footstep")
    .WithPitch(1.05f)
    .StartAsync(destroyCancellationToken);

// チャネル操作とスコープ制御
audio.Channels.General.Bgm.SetVolume(0.7f);
audio.Channels.General.Bgm.SetPitch(1.0f);
using var duck = audio.Channels.General.Bgm.VolumeScope(0.3f); // ダッキング
using var pause = audio.PauseAllScope();
```

### 3. 3D 空間再生・`Transform` 追従・寿命分離

3D 空間設定・追従・`SetPosition`・ボイス奪取は `Overlapping` チャネル向け。`Exclusive` チャネルは 2D クロスフェード専用のため、これらの 3D 機能・ボイス奪取の対象外となる。

`AtPosition` や `Follow` を指定すると自動的に 3D 空間設定（`AudioSpatialSettings.ThreeDimensional`）が適用される。細かい減衰設定は `WithSpatialSettings` で調整できる。

`Follow(Transform)` で追従再生した場合、再生ボイスと対象 `Transform` の寿命は分離されており、再生中に対象オブジェクトが破棄されても追従を安全に打ち切って動作する。また、`WithListenerTransform` / `WithListenerPositionSource` でリスナー位置の取得元を差し替えられる。

```csharp
using UnityEngine;
using UnityKits.Audio;

var spatial = AudioSpatialSettings.ThreeDimensional
    .WithDistance(minDistance: 2f, maxDistance: 60f)
    .WithRolloffMode(AudioRolloffMode.Logarithmic)
    .WithDopplerLevel(0f)
    .WithSpread(30f);

// 固定ワールド座標での 3D 再生（Vector3 / AudioPosition 両対応）
await audio
    .PlayOverlapping(audio.Channels.General.Se, "se/explosion")
    .AtPosition(explosionWorldPos)
    .WithSpatialSettings(spatial)
    .StartAsync(destroyCancellationToken);

// Transform 追従再生（対象が Destroy されても安全に寿命分離）
await audio
    .PlayOverlapping(audio.Channels.General.Se, "se/engine_loop")
    .Follow(vehicleTransform)
    .WithSpatialSettings(spatial)
    .Loop()
    .StartAsync(destroyCancellationToken);
```

純 C# 層では `AudioPosition` と `IAudioPositionSource` を直接扱え、Unity 層では `AudioUnityExtensions` の `AtPosition(Vector3)`・`Follow(Transform)`・`SetPosition(Vector3)`・`ToAudioPosition()`・`ToUnityVector3()` が変換を補う。

### 4. `AudioPlaybackHandle` による個別再生制御

`StartAsync` / `PlayAsync` は `ValueTask<AudioPlaybackHandle>` を返す。ハンドルは内部ボイス ID と世代番号を保持するため、再生終了やボイス再利用後に古いハンドルへ `Stop()` や `SetPosition(...)` を呼んでも別ボイスを誤操作しない。

```csharp
var handle = await audio
    .PlayOverlapping(audio.Channels.General.Se, "se/charge_loop")
    .AtPosition(emitterPos)
    .Loop()
    .StartAsync(destroyCancellationToken);

if (handle.IsValid && handle.IsAlive)
{
    handle.SetPosition(nextEmitterPos);
    handle.Stop();
}
```

### 5. 優先度と距離によるボイス奪取

`Overlapping` チャネルでプールされた `AudioSource` がすべて使用中の場合、`WithPriority(int)` で指定した優先度等に基づいて奪取対象を決定する（`Exclusive` チャネルは 2D クロスフェード専用）。優先度が低いボイスを優先的に奪取し、同優先度では非ループをループより優先、さらにリスナーから遠いボイス（2D は距離 0 扱い）、最後に古い再生順で奪取する。全既存ボイスが新規再生より高優先度の場合は奪取せず `AudioPlaybackHandle.Invalid` を返却する。

```csharp
// 重要な通知音やボスの咆哮は高優先度で確保
await audio
    .PlayOverlapping(audio.Channels.General.Se, "se/boss_roar")
    .WithPriority(100)
    .AtPosition(bossPos)
    .StartAsync(destroyCancellationToken);

// 環境音などは低優先度にし、プール逼迫時に譲る
await audio
    .PlayOverlapping(audio.Channels.General.Se, "se/ambient_spark")
    .WithPriority(-10)
    .AtPosition(sparkPos)
    .StartAsync(destroyCancellationToken);
```

### 6. `NullAudioBackend`（テスト・ヘッドレス環境向け）

実再生を行わない `NullAudioBackend` を渡すことで、Unity 再生層なしでチャネル階層・スコープ制御・チャネル状態変更イベント（`VolumeChanged` 等）を検証できる。`Played` / `Stopped` 等の再生イベントは発火せず、再生時は常に `AudioPlaybackHandle.Invalid` を返す。

```csharp
using var audio = new Audio<AudioChannels>(new NullAudioBackend());
var handle = await audio.PlayExclusive(audio.Channels.General.Bgm, "bgm/title").StartAsync();
// handle == AudioPlaybackHandle.Invalid
```

### 7. 任意アダプタ

| アダプタ | アセンブリ名 | C# 名前空間 | 前提 / 主な API |
| --- | --- | --- | --- |
| **R3** | `UnityKits.Audio.R3` | `UnityKits.Audio` | `R3.dll` 前提。`ObserveVolume`, `ObserveEffectiveVolume`, `ObserveIsMuted`, `ObserveIsEffectivelyMuted`, `ObserveIsPaused`, `ObserveIsEffectivelyPaused`, `ObservePitch`, `ObserveEffectivePitch`, `ObserveIsPlaying`, `ObserveCurrentAddress`, `ObservePlayed`, `ObserveStopped`（未購読コスト 0） |
| **VContainer** | `UnityKits.Audio.VContainer` | `UnityKits.Audio` | `Microsoft.Extensions.Logging.Abstractions.dll` 前提。`builder.RegisterAudio<TChannels>()` が返す `AudioRegistrationBuilder<TChannels>` の公開メソッド: `WithPooledSourceCount`, `WithDontDestroyOnLoad`, `WithResourceLoader`, `WithListenerPositionSource`, `WithListenerTransform`, `WithMixerGroup`, `WithLogger`, `Configure` |
| **AssetLoading** | `UnityKits.Audio.AssetLoading` | `UnityKits.Audio.AssetLoading` | `AssetLoadingAudioResourceLoader`, `assetLoader.AsAudioResourceLoader()`, `assetLoader.CreateAudio<TChannels>()` |
| **Debug** | `UnityKits.Audio.Debug` | `UnityKits.Audio.Debug` | `System.Text.Json.dll` 前提。`audio.BindDebug(host)`（全チャネルの音量・ピッチ・ミュート・ポーズ・再生状態のライブ観測と制御） |

※ `R3` と `VContainer` の拡張メソッドは `UnityKits.Audio` 直下に配置されるため、`using UnityKits.Audio;` のみで利用できる。`AssetLoading` と `Debug` はそれぞれのサブ名前空間を `using` する。

#### VContainer 登録例

```csharp
using UnityKits.AssetLoading;
using UnityKits.Audio;
using UnityKits.Audio.AssetLoading;
using VContainer;

builder
    .RegisterAudio<AudioChannels>()
    .WithPooledSourceCount(16)
    .WithDontDestroyOnLoad(true)
    .WithResourceLoader(resolver => resolver.Resolve<IAssetLoader>().AsAudioResourceLoader())
    .WithListenerTransform(listenerTransform)
    .WithMixerGroup(c => c.General.Bgm, bgmMixerGroup)
    .WithLogger(logger)
    .Configure(audio => audio.Channels.General.SetVolume(0.8f));
```

### 8. Godot 4 .NET での利用

`GodotAudio.Create<TChannels>(hostNode)` で親 `Node` 配下にホストノードを生成して使用する。音声リソースは既定で `GodotResourceAudioStreamLoader` により `ResourceLoader.Load<AudioStream>` から読み込み、`WithStreamLoader` で差し替えられる。チャネル単位のルーティングには Unity の `AudioMixerGroup` に代わり `WithBus` で Godot オーディオバス名を指定する。

```csharp
using Godot;
using UnityKits.Audio;
using UnityKits.Audio.Godot;

using var audio = GodotAudio
    .Create<AudioChannels>(this)
    .WithPooledSourceCount(16)
    .WithListenerNode(camera3D)
    .WithBus(c => c.General.Bgm, "BGM")
    .WithBus(c => c.General.Se, "SFX")
    .Build();

await audio
    .PlayExclusive(audio.Channels.General.Bgm, "res://audio/title.ogg")
    .WithFade(fadeInSeconds: 0.5f, fadeOutSeconds: 0.5f)
    .Loop()
    .StartAsync();

await audio
    .PlayOverlapping(audio.Channels.General.Se, "res://audio/hit.wav")
    .AtPosition(hitPosition)
    .StartAsync();

await audio
    .PlayOverlapping(audio.Channels.General.Se, "res://audio/engine.wav")
    .Follow(targetNode3D)
    .Loop()
    .StartAsync();
```

Godot 層の仕様差と制約:

- `AudioRolloffMode.Linear` は Godot 4 の `AudioStreamPlayer3D` に完全一致する線形減衰モードが存在しないため、`AttenuationModelEnum.InverseDistance` に近似マッピングする。
- `AudioSpatialSettings.Spread` は `AudioStreamPlayer3D` に対応するプロパティが存在しないため反映せず、0 より大きい値が指定された場合は警告ログを出力する。
- `AudioSpatialSettings.DopplerLevel` は Godot 側が連続倍率ではなく列挙切替のため、0 以下で `Disabled`、0 より大きい値で `IdleStep` に割り当てる。
- `AudioSpatialSettings.SpatialBlend` が 0 より大きい場合は 3D 再生ノードを使用し、`PanningStrength` に反映する。
- `AudioOptions.DontDestroyOnLoad` は Unity 固有機能のため、Godot ではシーン遷移時の生存期間を親 `Node` の配置で管理する。
- ループ再生は共有 `AudioStream` リソースを書き換えないようプレイヤー側の終了検知で再再生する。`AudioStream` リソース自体にネイティブループが有効な場合は `Loop = false` 指定でも Godot 側ループが継続する。
