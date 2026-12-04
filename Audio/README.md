# Audio

音源定義による再生とチャンネルの音量を担うパッケージ

## 使い方

チャンネルは `[AudioChannels]` を付けた入れ子の `partial` 型で定義する。ソースジェネレータがルートと入れ子の型に `AudioChannel` 継承、コンストラクタ連鎖、子プロパティを補う。型名は `Channel` 接尾辞とし、プロパティ名は接尾辞を除いた名前になる。

```csharp
using UnityKits.Audio;

// 階層の形はこの定義だけに書き、継承や子プロパティの生成はソースジェネレータへ任せる
[AudioChannels]
public sealed partial class AudioChannels
{
    // 入れ子にしたクラスが、そのまま子チャネルになる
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

入口は `IAudio<out TChannels>` と実装クラスの `Audio<TChannels>` である。クリップの読み込みは `IAudioClipLoader` へ委譲し、再生用ホスト `GameObject` は `Audio<TChannels>` が生成して所有する。PlayMode では既定で `DontDestroyOnLoad` を適用する。

```csharp
using System;
using UnityKits.Audio;

// 入口の実体は1つ作り、再生用ホストの生成と所有もここへ集約される
using var audio = new Audio<AudioChannels>(clipLoader);

// BGM は排他再生とし、切り替え時のクロスフェードは定義側のフェード時間で決める
var lobbyBgm = new AudioDefinition(
    audio.Channels.General.Bgm.Lobby,
    "bgm-lobby",
    AudioPlaybackMode.Exclusive,
    loop: true,
    fadeIn: TimeSpan.FromSeconds(1),
    fadeOut: TimeSpan.FromSeconds(1));
await audio.PlayAsync(lobbyBgm);

// 効果音は重ねて鳴らすため多重再生にし、定義はその場で作って渡す
await audio.PlayAsync(new AudioDefinition(
    audio.Channels.General.Se,
    "se-tap",
    AudioPlaybackMode.Overlapping));

// 音量とミュートは子孫へ伝播するため、設定は途中の階層へ行うだけで配下へ効く
audio.Channels.General.Bgm.SetVolume(0.8f);
audio.Channels.General.SetMuted(true);
audio.Channels.General.Bgm.Lobby.Stop();
```

## 音源定義

`AudioDefinition` は公開コンストラクタと値等価性を持つ不変型である。チャンネル、アドレス、再生モード、音量、ループ設定、フェードイン時間、フェードアウト時間を保持する。音量は `[0, 1]` の範囲外や `NaN` を拒否し、フェード時間の負値および空のアドレスも生成時に例外とする。

定義の音量は、チャンネルの実効音量と掛け合わされて `AudioSource` へ適用される。

## 音量とミュート

各 `AudioChannel` はコンストラクタ時点で階層とパスが確定し、音量とミュートの伝播が即座に有効になる。実効音量は祖先の音量の積で、実効ミュートは祖先の論理和である。ミュート中も自身の保持音量は維持され、実効音量のみ 0 になる。

`SetVolume` と `SetMuted` は子孫へトップダウンの同期走査で実効値を更新し、再生中の `AudioSource` へ即時反映する。ルートクラス自体も `AudioChannel` を継承しているため、ルートに対する音量設定とミュートで全体のマスター制御ができる。

## 再生モード

再生モードは `AudioPlaybackMode` の2種類である。

- `Exclusive`: チャネルごとに遅延生成される2基の `AudioSource` デッキで排他的に1音を再生する。別音源への切り替え時は定義の `FadeIn` と `FadeOut` に従ってクロスフェードする。同一アドレスの再再生では再読み込みを行わない。
- `Overlapping`: `AudioOptions.PooledSourceCount` の固定プールで複数音を重ねて再生する。アドレス単位でクリップをキャッシュし、同一アドレスへの同時読み込みは合流させる。プール枯渇時は非ループ再生中で最も古いボイスを優先奪取し、全ボイスがループ中の場合のみ全体で最も古いボイスを奪取して警告ログを記録する。`Loop = true` も許容し、`Stop` でそのチャネル上の全オーバーラップ再生を停止できる。

再生状態の参照と停止操作は `AudioChannel` 上に集約されている。

```csharp
// 再生状態はチャネル側が保持し、現在値はその場で読み取れる
var playing = audio.Channels.General.Bgm.Lobby.IsPlaying.CurrentValue;
var clip = audio.Channels.General.Bgm.Lobby.CurrentClip.CurrentValue;

// 購読の破棄がそのまま解除になるため、購読ハンドルを保持する
using var subscription = audio.Channels.General.Bgm.Lobby.Played.Subscribe(played =>
{
    // 再生されたクリップが届く
});
```

再生状態の監視はイベント駆動であり、フェード進行中または非ループ再生が存在する間だけ内部ドライバを有効化する。無音時およびフェード完了後の定常ループ再生中は毎フレームの更新処理を行わない。

使い終わったら `Audio<TChannels>.Dispose` を呼ぶ。破棄は冪等で例外を送出せず、進行中ロードのキャンセル、全再生の停止、全リースの解放、所有ホストの破棄、各チャンネルの R3 ストリーム破棄を順に行う。破棄後の `PlayAsync` は `ObjectDisposedException` を送出する。

## 入れ方

UPM で導入する。バージョンは `0.2.0`。

```json
"com.dreamingdog0529.audio": "https://github.com/dreamingdog0529/UnityKits.git?path=/Audio/Unity"
```

外部依存は R3、UniTask、`Microsoft.Extensions.Logging.Abstractions` のみ。チャネル生成用のソースジェネレータ DLL はパッケージ内に同梱されている。

## 公開型

名前空間は `UnityKits.Audio` の単一名前空間であり、公開型は以下の9型のみ。

- `IAudio<out TChannels>` — 再生操作とチャンネル参照のファサード契約
- `Audio<TChannels>` — ファサード実装およびホスト `GameObject` と寿命の所有者
- `AudioChannel` — 階層、音量、ミュート、再生状態、停止操作を担うチャンネル基底型
- `AudioChannelsAttribute` — ソースジェネレータへチャンネル定義生成を指示するマーカー属性
- `AudioDefinition` — 値等価な不変の音源定義
- `AudioPlaybackMode` — 排他再生と多重再生を表す列挙型
- `IAudioClipLoader` — アドレスからクリップのリースを非同期読み込みする契約
- `AudioClipLease` — 読み込んだ `AudioClip` と解放ハンドルを束ねる構造体
- `AudioOptions` — プールサイズと `DontDestroyOnLoad` を構成するオプション型

## 型の関係

```mermaid
classDiagram
    class IAudio~TChannels~ {
        +Channels TChannels
        +PlayAsync(definition)
    }
    class Audio~TChannels~
    class AudioChannel {
        +SetVolume(value)
        +SetMuted(muted)
        +Stop()
        +IsPlaying
        +CurrentClip
    }
    class GeneratedChannels["生成されたチャネル階層"]
    class AudioChannelsAttribute
    class AudioDefinition
    class AudioPlaybackMode {
        <<enumeration>>
        Exclusive
        Overlapping
    }
    class IAudioClipLoader {
        +LoadAsync(address) AudioClipLease
    }
    class AudioClipLease
    class AudioOptions
    IAudio~TChannels~ <|.. Audio~TChannels~
    Audio~TChannels~ --> IAudioClipLoader
    Audio~TChannels~ --> AudioOptions
    Audio~TChannels~ --> AudioChannel : チャネル階層の所有
    GeneratedChannels --|> AudioChannel : 各チャネルが継承
    AudioChannelsAttribute ..> GeneratedChannels : ソースジェネレータが生成
    AudioChannel --> AudioChannel : 親子
    AudioDefinition --> AudioChannel : 再生先
    AudioDefinition --> AudioPlaybackMode
    IAudioClipLoader ..> AudioClipLease : 読み込み結果
```

入口の `Audio<TChannels>` がチャネル階層と再生用ホストを所有し、クリップの読み込みは `IAudioClipLoader` へ委譲する。

## 振る舞い

テストで固定している契約。

- `Exclusive` はチャネルごとの2基デッキで排他再生し、定義のフェード時間に応じてクロスフェードする。`Stop` でクリップが外れ、`CurrentClip` は null、`IsPlaying` は false になる
- チャネル音量は `[0, 1]` にクランプされ、有限でない値は `ArgumentOutOfRangeException` になる。親の音量変更とミュートは子孫と再生中の全ソースへ即時反映される
- `AudioDefinition` は null チャンネル、空または空白アドレス、範囲外音量、負のフェード時間を拒否し、全フィールドによる値等価性を持つ
- `Exclusive` の切り替え読み込みに失敗しても再生中の音源は維持され、エラーログが記録される
- 切り替え中に古い読み込み要求が遅れて完了しても新しい再生を上書きせず、遅れて取得したリースを解放する
- 読み込み待ちの間に `Stop` を呼ぶと再生を開始せず、遅れて取得したリースを解放する
- 読み込み待ちの間に `Dispose` すると `ObjectDisposedException` で終わり、遅れて取得したリースを解放する
- `Overlapping` の同一アドレス同時読み込みは合流され、キャッシュされた単一リースを `Dispose` まで共有する
- プール枯渇時は非ループ最古ボイスを優先奪取し、全ボイスがループ中の場合のみ全体最古ボイスを奪取して警告ログを記録する
- 無音時および定常ループ再生中は内部ドライバが無効化される
- `Audio<TChannels>` 未接続のチャンネルでも再生状態プロパティと `Stop` は安全な無操作として振る舞う

## ホスト側の作業

- `IAudioClipLoader` の実装を用意して `Audio<TChannels>` へ渡す
- 必要であれば `AudioOptions` と `ILogger<Audio<TChannels>>` をコンストラクタへ渡す
- 音量の保存と復元はホスト側で管理する
- DI コンテナを使わない場合は呼び出し側で `Audio<TChannels>.Dispose` を呼ぶ
