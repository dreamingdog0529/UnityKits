# Audio

BGMとSEの再生とチャンネルの音量を担うパッケージ

## 使い方

チャンネルは入れ子の型で定義する。定義したチャンネルが音量とミュートのグループになり、親の設定が子へ伝播する。チャンネルは再生資源を持たず、再生は BGM の単一ストリームと SE のプールという再生モデルの側で担う。

```csharp
using UnityKits.Audio;

[AudioChannels]
public partial class AudioChannels
{
    public partial class GeneralChannel
    {
        public partial class BgmChannel
        {
            public partial class LobbyChannel { }
        }

        public partial class SeChannel { }
    }
}
```

属性を付けた partial クラスの骨組みを書くと、ソースジェネレータが継承と入口のプロパティを補い、手書きで全部書いた場合と同じ形になる。型名は Channel 接尾辞とし、入口の名前は接尾辞を落とした形になる。

入口は Audio クラスで、チャンネルへは Channels を挟んで辿る。再生はアドレス指定で、クリップの読み込みは Assets パッケージの IAssetLoader に任せる。再生用の AudioSource はパッケージ同梱の AudioHost が用意する。

```csharp
using UnityKits.Audio;

var audio = host.CreateAudio<AudioChannels>(loader);

await audio.PlayBgmAsync(audio.Channels.General.Bgm.Lobby, "bgm-lobby");
await audio.PlaySeAsync(audio.Channels.General.Se, "se-tap");
audio.Channels.General.Bgm.SetVolume(0.8f);
audio.Channels.General.Mute();
audio.StopBgm();
```

AudioHost を使わない場合は、ホストが用意した BGM 用1つと SE プール用の AudioSource 群で AudioService を作り、Audio クラスのコンストラクタへ渡す形でも使える。

## 音量とミュート

各チャンネルは音量とミュートを持つ。実効音量は祖先の音量の積で、実効ミュートは親子の論理和である。ミュート中も保持している音量は変わらず、実効音量だけが 0 になる。実効音量が変わると、そのチャンネルで再生中の AudioSource へ即時に反映される。再生を始めるときも、その時点の実効音量がソースへ適用される。

保存データの音量はホストの担当であり、BGM と SE の2値で持っている場合は、それぞれ対応するチャンネルの SetVolume へ流す形で移行できる。

## 再生モデル

BGM は1つの AudioSource で再生し、別のアドレスへ切り替えると前の曲のリースを手放す。同じアドレスの再指定では読み込み直さない。SE はプールの AudioSource で再生し、空きが無いときはプールの先頭を上書きする。アドレス指定の SE はアドレスごとにリースを保持し続け、サービスの Dispose でまとめて手放す。

再生モデルの違いから、公開面には次の違いが残る。停止と現在のクリップは BGM だけにある。BGM は単一の流れを差し替えて再生するので止める対象と現在のクリップが1つに定まるが、SE は短い音をプールで重ねて再生するので、止める対象も現在のクリップも1つに定まらない。SE の再生中かどうかは、プールのどれか1つでも再生していれば真になる形で BGM と揃えている。

BGM のクリップ、BGM と SE の再生中かどうかは R3 の ReadOnlyReactiveProperty で流れ、BGM と SE が再生されるたびに再生したクリップが Observable で流れる。

```csharp
var playing = audio.IsBgmPlaying.CurrentValue;
var sePlaying = audio.IsSePlaying.CurrentValue;
using var subscription = audio.BgmPlayed.Subscribe(clip =>
{
    // 再生された BGM のクリップが届く
});
```

使い終わったら Dispose で保持しているリースを片付ける。AudioSource とその GameObject はホストの持ち物なので、サービスは破棄しない。DI の単一登録ではコンテナがサービスの寿命を持つ。

## 入れ方

UPM で入れる。

```json
"com.dreamingdog0529.audio": "https://github.com/dreamingdog0529/UnityKits.git?path=/Packages/UnityKits.Audio"
```

依存は R3、UniTask、Assets パッケージ、Foundation パッケージ。導入先では com.cysharp.r3 を入れておく。

## 主な型

名前空間は UnityKits.Audio。

- Audio — チャンネル定義を結び付けた音の入口
- IAudioService — 再生の受け口
- AudioService — 唯一の実装。IAssetLoader と、ホストが用意した BGM 用と SE プール用の AudioSource を受け取る
- AudioHost — AudioSource 群を用意する MonoBehaviour。置くだけで BGM 用1つと SE プールが揃う
- AudioChannelNode — チャンネル定義の入れ子の型が継承する操作対象
- AudioTestTone — テストやプレビュー用の音を手続き的に作る静的クラス

チャンネルの定義表現と木の結び付けと実効値の合成の骨格は、Foundation パッケージの Channels 共通部が担い、Time パッケージと共有している。

## 振る舞い

テストで固定している契約。

- BGM は常に1つのソースで再生され、2曲目を再生すると1曲目と置き換わる。StopBgm でクリップが外れ、現在のクリップは null になり、再生中フラグが下りる
- 音量は 0 から 1 に丸められる。有限でない値を渡すと ArgumentOutOfRangeException になる。再生前に設定した実効音量は、再生を始めたソースに適用される
- 親の音量変更とミュートは、そのチャンネルで再生中のソースへ即時に反映される
- 空のアドレスを渡すと ArgumentException になる
- アドレス指定の BGM は、切り替えに失敗しても再生中の曲がそのまま残り、何も手放さない
- 切り替え中に古い要求が遅れて完了しても、新しい要求を上書きしない。遅れて取れたリースは破棄される
- 取得待ちの間に StopBgm を呼ぶと、その要求は再生されず、遅れて取れたリースは破棄される
- 取得待ちの間に Dispose すると、呼び出し側は ObjectDisposedException で終わり、遅れて取れたリースは破棄される
- アドレス指定の SE は、同じアドレスへの同時取得が重なってもリースは1つだけ残る

## ホスト側の作業

- IAssetLoader の実装を用意する。Assets パッケージのローダをそのまま渡せる
- AudioHost をシーンへ置く。AudioSource を自分で用意する場合は、BGM 用に1つ、SE プール用に複数をサービスの生成時に渡す。シーンをまたいで再生を続けるなら、破棄されない GameObject に付けておく
- 音量の保存と復元はホストの担当
- DI を使わない場合は、生成したサービスの Dispose を呼び出し側で行う
