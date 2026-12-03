# Audio

BGMとSEの再生と音量を担うパッケージ

## 使い方

再生はアドレス指定だけ。クリップの読み込みは Assets パッケージの IAssetLoader に任せ、再生用の AudioSource はホストが用意する。

```csharp
using UnityKits.Audio;

var service = new AudioService(loader, bgmSource, seSources);

await service.PlayBgmAsync("bgm-main");
await service.PlaySeAsync("se-tap");
service.SetBgmVolume(0.8f);
service.SetSeVolume(0.6f);
service.StopBgm();
```

BGM は1つの AudioSource で再生し、別のアドレスへ切り替えると前の曲のリースを手放す。同じアドレスの再指定では読み込み直さない。SE はホストから渡された AudioSource のプールで再生し、空きが無いときはプールの先頭を上書きする。アドレス指定の SE はアドレスごとにリースを保持し続け、サービスの Dispose でまとめて手放す。

再生モデルの違いから、公開面には次の違いが残る。停止と現在のクリップは BGM だけにある。BGM は単一の流れを差し替えて再生するので止める対象と現在のクリップが1つに定まるが、SE は短い音をプールで重ねて再生するので、止める対象も現在のクリップも1つに定まらない。SE の再生中かどうかは、プールのどれか1つでも再生していれば真になる形で BGM と揃えている。

音量、BGM のクリップ、BGM と SE の再生中かどうかは R3 の ReadOnlyReactiveProperty で流れ、BGM と SE が再生されるたびに再生したクリップが Observable で流れる。

```csharp
var playing = service.IsBgmPlaying.CurrentValue;
var sePlaying = service.IsSePlaying.CurrentValue;
using var subscription = service.BgmPlayed.Subscribe(clip =>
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

依存は R3、UniTask、Assets パッケージ。導入先では com.cysharp.r3 を入れておく。

## 主な型

名前空間は UnityKits.Audio。

- IAudioService — 再生と音量の受け口
- AudioService — 唯一の実装。IAssetLoader と、ホストが用意した BGM 用と SE プール用の AudioSource を受け取る
- AudioTestTone — テストやプレビュー用の音を手続き的に作る静的クラス

## 振る舞い

テストで固定している契約。

- BGM は常に1つのソースで再生され、2曲目を再生すると1曲目と置き換わる。StopBgm でクリップが外れ、現在のクリップは null になり、再生中フラグが下りる
- 音量は 0 から 1 に丸められる。再生前に設定した音量は、再生を始めたソースに適用される
- 空のアドレスを渡すと ArgumentException になる
- アドレス指定の BGM は、切り替えに失敗しても再生中の曲がそのまま残り、何も手放さない
- 切り替え中に古い要求が遅れて完了しても、新しい要求を上書きしない。遅れて取れたリースは破棄される
- 取得待ちの間に StopBgm を呼ぶと、その要求は再生されず、遅れて取れたリースは破棄される
- 取得待ちの間に Dispose すると、呼び出し側は ObjectDisposedException で終わり、遅れて取れたリースは破棄される
- アドレス指定の SE は、同じアドレスへの同時取得が重なってもリースは1つだけ残る

## ホスト側の作業

- IAssetLoader の実装を用意する。Assets パッケージのローダをそのまま渡せる
- BGM 用に1つ、SE プール用に複数の AudioSource を用意し、サービスの生成時に渡す。シーンをまたいで再生を続けるなら、破棄されない GameObject に付けておく
- 音量の保存と復元はホストの担当
- DI を使わない場合は、生成したサービスの Dispose を呼び出し側で行う
