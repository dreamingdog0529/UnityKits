# Audio

BGMとSEの再生と音量を担うパッケージ

## 概要

BGM と SE の再生と音量を1つのサービスで扱う。BGM は1つの AudioSource で再生し、別の曲へ切り替えると前の曲を手放す。SE はプールした AudioSource で再生し、空きが無いときはプールの先頭のソースを上書きして再生する。クリップの読み込みは IAudioAssetSource の受け口越しで、アドレス指定の再生だけがこの受け口を使う。クリップを直接渡す再生は読み込みを介さない。

音量、BGM のクリップ、再生中かどうかは R3 の ReadOnlyReactiveProperty で流れ、SE が再生されるたびに再生したクリップが Observable で流れる。音量の保存と復元はパッケージの担当ではなく、ホストが行う。

## 入れ方

UPM で入れる。

```json
"com.dreamingdog0529.audio": "https://github.com/dreamingdog0529/UnityKits.git?path=/Audio/src/Audio.Unity/Assets/UnityKits.Audio"
```

依存は R3 と UniTask。コアのアセンブリは R3 を precompiled な R3.dll として参照する形なので、導入先では com.cysharp.r3 を入れておく。NuGet の事前導入は要らない。

Assets パッケージとの接続アダプタは、com.dreamingdog0529.assets がプロジェクトにあるときだけ有効になる。無い環境ではアダプタのアセンブリ自体が存在せず、コアだけが動く。

## 主な型

名前空間は UnityKits.Audio。アダプタだけ UnityKits.Audio.Adapters。

- IAudioService — 再生と音量の受け口
- AudioService — 唯一の実装。コンストラクタで IAudioAssetSource を受け取り、再生用の GameObject を自分で作って保持する
- IAudioAssetSource — アドレスからクリップのリースを取る受け口
- IAudioClipLease — クリップのリース。Clip でクリップを取り出し、Dispose で実体を手放す
- AudioTestTone — テストやプレビュー用の音を手続き的に作る静的クラス
- SharedAssetLoaderAudioAssetSource — Assets パッケージの共有ローダを IAudioAssetSource につなぐアダプタ

## 使い方

### アドレスで再生する

```csharp
using UnityKits.Audio;

var service = new AudioService(assetSource);

await service.PlayBgmAsync("bgm-main");
await service.PlaySeAsync("se-tap");
```

同じアドレスの BGM を再度再生しても読み込み直さない。別のアドレスへ切り替えると前のリースを手放す。アドレス指定の SE はアドレスごとにリースを保持し続け、サービスの Dispose でまとめて手放す。

### クリップを直接渡す

```csharp
await service.PlayBgmAsync(clip);
service.PlaySe(clip);
```

直接渡したクリップの寿命は呼び出し側の担当で、サービスは保持しない。

### 音量と状態を読む

```csharp
service.SetBgmVolume(0.8f);
service.SetSeVolume(0.6f);

var playing = service.IsBgmPlaying.CurrentValue;
using var subscription = service.SePlayed.Subscribe(clip =>
{
    // 再生された SE のクリップが届く
});
```

音量は 0 から 1 の範囲に丸められ、プロパティと再生中のソースの両方に反映される。

### Assets パッケージとつなぐ

Assets パッケージがある環境では、付属のアダプタで共有ローダをつなげる。

```csharp
using UnityKits.Audio.Adapters;

var service = new AudioService(new SharedAssetLoaderAudioAssetSource(sharedLoader));
```

M4U では VContainer のファクトリ登録で同じ形を作り、単一のサービスとして登録している。

```csharp
builder.Register<IAudioService>(container => new AudioService(
    new SharedAssetLoaderAudioAssetSource(container.Resolve<ISharedAssetLoader>())), Lifetime.Singleton);
```

共有ローダ経由で BGM のリースを取るため、BGM はシーン遷移をまたいでも再生が続き、読み込み直しも起きない。

### テスト音を作る

```csharp
var clip = AudioTestTone.Create(880f, 0.25f, "SettingsSePreview");
service.PlaySe(clip);
```

M4U では設定画面の SE プレビューにこの形を使っている。

使い終わったら Dispose で、保持しているリースと生成した GameObject を片付ける。DI の単一登録ではコンテナが寿命を持つ。

## 振る舞い

テストで固定している契約。

- BGM は常に1つのソースで再生され、2曲目を再生すると1曲目と置き換わる。StopBgm でクリップが外れ、現在のクリップは null になり、再生中フラグが下りる
- 音量は 0 から 1 に丸められる。再生前に設定した音量は、再生を始めたソースに適用される
- PlaySe に null を渡すと ArgumentNullException になる
- アドレス指定の BGM は、切り替えに失敗しても再生中の曲がそのまま残り、何も手放さない
- 切り替え中に古い要求が遅れて完了しても、新しい要求を上書きしない。遅れて取れたリースは破棄される
- 取得待ちの間に StopBgm を呼ぶと、その要求は再生されず、遅れて取れたリースは破棄される
- 取得待ちの間に Dispose すると、呼び出し側は ObjectDisposedException で終わり、遅れて取れたリースは破棄される
- アドレス指定の SE は、同じアドレスへの同時取得が重なってもリースは1つだけ残る

## ホスト側の作業

- IAudioAssetSource の実装を用意する。Assets パッケージがあるならアダプタで足りる。無いなら、リースの Dispose で実体を手放す形で自前で実装する
- 音量の保存と復元はホストの担当。M4U では AudioVolumeBinder がセーブの読み込みを待って初期値を入れ、設定が変わるたびにサービスへ反映している
- DI を使わない場合は、生成したサービスの Dispose を呼び出し側で行う
