# Audio

音源定義による再生とチャンネルの音量を担うパッケージ

## 使い方

チャンネルは入れ子の型で定義する。定義したチャンネルが音量とミュートのグループになり、親の設定が子へ伝播する。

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

再生は音源定義を指定して行う。定義はチャンネルと再生モデルと既定の再生設定を持ち、チャンネルとの紐づけは定義の生成時に1回だけ作られる。入口は Audio クラスで、チャンネルへは Channels を挟んで辿る。クリップの読み込みは Assets パッケージの IAssetLoader に任せる。再生用の AudioSource 群は入口が自分で用意するため、ホストを別に定義する必要はない。

```csharp
using UnityKits.Audio;

var audio = new Audio<AudioChannels>(loader);

var lobbyBgm = audio.Definitions.Define(audio.Channels.General.Bgm.Lobby, "bgm-lobby", AudioPlaybackMode.Stream, loop: true);
await audio.PlayAsync(lobbyBgm);

await audio.PlayAsync(audio.Definitions.Define(audio.Channels.General.Se, "se-tap", AudioPlaybackMode.Pooled));

audio.Channels.General.Bgm.SetVolume(0.8f);
audio.Channels.General.Mute();
audio.Channels.General.Bgm.Lobby.Stop();
```

AudioSource 群を自分で用意する場合は、その置き場の GameObject を渡して AudioService を作り、Audio クラスのコンストラクタへ渡す形でも使える。

## 音源定義

定義が持つのは、チャンネル、アドレス、再生モデル、既定音量、Loop、FadeIn と FadeOut である。再生モデルは Stream と Pooled の2つで、BGM と SE の区別は公開面には無く、この再生モデルの違いとして定義側にだけ残る。

定義は AudioDefinitionRegistry で作る。同じチャンネルと同じアドレスと同じ再生モデルの定義はレジストリの中に1つだけあり、カタログを再読込して同じ定義を作り直しても、既存の定義インスタンスがそのまま返る。同じ音を別チャンネルで鳴らす場合は定義が分かれる。

定義の音量は、チャンネルの実効音量と掛け合わされてソースへ適用される。

## 音量とミュート

各チャンネルは音量とミュートを持つ。実効音量は祖先の音量の積で、実効ミュートは親子の論理和である。ミュート中も保持している音量は変わらず、実効音量だけが 0 になる。実効音量が変わると、そのチャンネルで再生中の AudioSource へ即時に反映される。再生を始めるときも、その時点の実効音量がソースへ適用される。

保存データの音量はホストの担当であり、BGM と SE の2値で持っている場合は、それぞれ対応するチャンネルの SetVolume へ流す形で移行できる。

## 再生モデル

Stream はチャンネルごとに2つの AudioSource のデッキ対を持ち、1つの音源を流す。別の音源へ切り替えると、前の音源とクロスフェードする。フェード時間は定義の FadeIn と FadeOut が優先され、定義に無い場合はチャンネル宣言の DefaultCrossfadeDuration が使われる。どちらも 0 なら即時に切り替わる。現在の音源と再生中かどうかと再生イベントは、サービスではなくチャンネルノードの面で読む。

```csharp
using System;

public sealed class BgmChannel : AudioChannelNode
{
    public override TimeSpan DefaultCrossfadeDuration => TimeSpan.FromSeconds(1);
}
```

```csharp
var playing = audio.Channels.General.Bgm.Lobby.IsPlaying.CurrentValue;
var clip = audio.Channels.General.Bgm.Lobby.CurrentClip.CurrentValue;
using var subscription = audio.Channels.General.Bgm.Lobby.Played.Subscribe(played =>
{
    // 再生されたクリップが届く
});
```

Pooled はプールの AudioSource で短い音を重ねて鳴らす。空きが無いときはプールの先頭を上書きする。アドレスごとにリースを保持し続け、サービスの Dispose でまとめて手放す。再生中かどうかと再生イベントは Stream と同じくチャンネルの面で読める。現在の音源は1つに定まらないため、Pooled のチャンネルでは CurrentClip は流れない。

使い終わったら Dispose で保持しているリースを片付ける。入口が用意した GameObject と AudioSource は入口が片付ける。自分で用意した GameObject はホストの持ち物なので、サービスは破棄しない。DI の単一登録ではコンテナがサービスの寿命を持つ。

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
- AudioService — 唯一の実装。IAssetLoader と、AudioSource 群の置き場の GameObject を受け取る
- AudioDefinition — 音源の定義。チャンネルと再生モデルと既定の再生設定を持つ
- AudioDefinitionRegistry — 音源定義のレジストリ。再読込でも定義インスタンスを再利用する
- AudioPlaybackMode — 再生モデル。Stream と Pooled
- AudioChannelNode — チャンネル定義の入れ子の型が継承する操作対象
- AudioChannelPlayback — チャンネルごとの再生状態。現在の音源と再生中と再生イベントを持つ
- AudioTestTone — テストやプレビュー用の音を手続き的に作る静的クラス

チャンネルの定義表現と木の結び付けと実効値の合成は Audio パッケージが自前で担う。Time パッケージとは形を揃えているが、実装は共有していない。

## 振る舞い

テストで固定している契約。

- Stream はチャンネルごとにデッキ対で再生され、別の音源を再生すると前の音源と置き換わる。チャンネルの Stop でクリップが外れ、現在の音源は null になり、再生中フラグが下りる
- 音量は 0 から 1 に丸められる。有限でない値を渡すと ArgumentOutOfRangeException になる。再生前に設定した実効音量は、再生を始めたソースに適用される
- 親の音量変更とミュートは、そのチャンネルで再生中のソースへ即時に反映される
- 空のアドレスで定義を作ると ArgumentException になる
- アドレス指定の Stream は、切り替えに失敗しても再生中の音源がそのまま残り、何も手放さない
- 切り替え中に古い要求が遅れて完了しても、新しい要求を上書きしない。遅れて取れたリースは破棄される
- 取得待ちの間に Stop を呼ぶと、その要求は再生されず、遅れて取れたリースは破棄される
- 取得待ちの間に Dispose すると、呼び出し側は ObjectDisposedException で終わり、遅れて取れたリースは破棄される
- アドレス指定の Pooled は、同じアドレスへの同時取得が重なってもリースは1つだけ残る
- 同じ定義の再指定では読み込み直さない

## ホスト側の作業

- IAssetLoader の実装を用意する。Assets パッケージのローダをそのまま渡せる
- AudioSource 群は入口が用意する。自分で用意する場合は、置き場の GameObject をサービスの生成時に渡す。シーンをまたいで再生を続けるなら、破棄されない GameObject を渡すか、入口が作る置き場を使う
- 音量の保存と復元はホストの担当
- DI を使わない場合は、生成したサービスの Dispose を呼び出し側で行う
