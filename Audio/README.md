# Audio

BGM と SE の再生と音量を担う、Unity 向けの小さなパッケージです。

## できること

- BGM は1つの AudioSource で再生し、別の曲へ切り替えると前の曲を手放します
- SE はプールした AudioSource で再生し、同時再生が上限を超えたら古いものから止めます
- 音量、BGM のクリップ、再生中かどうかは R3 の ReadOnlyReactiveProperty で流れます
- SE が再生されるたびに、再生したクリップが Observable で流れます

## 使い方

クリップの読み込みは `IAudioAssetSource` の受け口越しに行います。アドレスで読み込む場合は、その実装を渡してサービスを作ります。

```csharp
using UnityKits.Audio;

var service = new AudioService(assetSource);

service.SetBgmVolume(0.8f);
await service.PlayBgmAsync("bgm-main");
await service.PlaySeAsync("se-tap");
```

クリップを直接渡す形も使えます。

```csharp
service.PlayBgm(clip);
service.PlaySe(clip);
```

Assets パッケージ（com.dreamingdog0529.assets）がある環境では、付属のアダプタで共有ローダをつなげます。Assets パッケージが無い環境ではアダプタのアセンブリは有効になりません。

```csharp
using UnityKits.Audio.Adapters;

var service = new AudioService(new SharedAssetLoaderAudioAssetSource(sharedLoader));
```

使い終わったら `Dispose()` で、保持しているリースと生成した GameObject を片付けます。
