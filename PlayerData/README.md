# PlayerData

プレイヤーのセーブデータを担うパッケージ

## 概要

.NET と Unity 向けの、セッション単位で扱うプレイヤーのセーブデータ。型付きのドキュメントを 1 つのセーブとしてまとめてコミットする。

ドキュメントは単一値の IDoc と、キー付きコレクションの IBag の2形。書き込みはメモリ上で行い、CommitAsync で全ドキュメントをまとめて保存先へ書く。保存先は ISaveBackend の受け口越しで、検証を通らなければ何も書かない。形式の版が上がったときの移行と、保存データの改ざん検出までを同じ枠で扱う。

## 入れ方

.NET では NuGet で入れる。

```bash
dotnet add package PlayerData.Core
```

通知の橋渡しが要る場合は、使う先に合わせて PlayerData.R3、PlayerData.MessagePipe、PlayerData.VitalRouter を足す。どれも任意で、コアだけでも完結する。

Unity では NuGetForUnity などで Core を先に入れてから、UPM パッケージを足す。

```json
"com.dreamingdog0529.playerdata": "https://github.com/dreamingdog0529/UnityKits.git?path=/PlayerData/src/PlayerData.Unity/Assets/PlayerData.Unity"
```

Unity 側のパッケージは Newtonsoft Json の UPM パッケージに依存する。導入実例の M4U と harasu では、Core は 0.1.4 が NuGetForUnity 経由で入っている。VContainer 向けの登録拡張は、VContainer のパッケージがあるプロジェクトでのみ有効になる。

## 主な型

名前空間は PlayerData.Documents、PlayerData.Sessions、PlayerData.Persistence など、関心ごとに分かれている。

- ISaveSession と SaveSession — セッション本体。ドキュメントの追加、読み込み、コミット、検証、移行を担う
- IDoc<T> — 単一値のドキュメント。Value の読み取りと、Update と Replace による書き換えと、Changed イベントを持つ
- IBag<TKey, T> — キー付きコレクションのドキュメント。Upsert や Remove などと Changed イベントを持つ
- DocChange と BagChange — 変更の通知。中身は置き換え前の値と現在の値と、変更の原因
- ISaveBackend — 保存先の受け口。SaveBundle の読み書きだけを持つ
- DirectorySaveBackend — フォルダへ保存する標準の実装。世代管理つき
- SlotSaveBackend — スロットごとに保存先を分ける実装
- CompressedSaveBackend と EncryptedSaveBackend と ObfuscatedSaveBackend — 保存先を包む装飾。圧縮と暗号化と難読化を重ねられる
- ISaveMigration — 形式の版を上げる移行
- ISaveValidator と IValidatable — コミット前の検証

Unity 側の名前空間は PlayerData.Unity。

- UnitySaveBackend — Application.persistentDataPath の下に保存先を作る ISaveBackend
- PlayerDataAutoSave — 一定間隔とポーズ時と終了時にコミットする MonoBehaviour
- RegisterPlayerDataSession — VContainer への登録拡張。保存先とセッションを登録し、起動時に読み込む入口まで用意する

## 使い方

### セッションを手で組み立てる

```csharp
var session = new SaveSession(new DirectorySaveBackend(directory));
IDoc<SamplePlayerData> player = session.AddDocument("player", () => new SamplePlayerData(1, "New"));
IBag<string, SampleItem> items = session.AddCollection<string, SampleItem>("items", i => i.ItemId);

player.Update(_ => new SamplePlayerData(42, "Saved"));
items.Upsert(new SampleItem("sword", 3));
await session.CommitAsync();

var result = await readerSession.LoadAsync();
// result.Found が true で、両ドキュメントの値が復元されている
```

ドキュメントの型は MemoryPack の属性で直列化できる形にする。

```csharp
[MemoryPackable(GenerateType.VersionTolerant)]
public partial record SamplePlayerData(
    [property: MemoryPackOrder(0)] int Level,
    [property: MemoryPackOrder(1)] string Name);
```

### セッションを宣言で生成する

属性で宣言すると、ソース生成でセッションクラスの本体が作られる。

```csharp
[PlayerDataSession]
[PlayerDataSingle(typeof(PlayerProfile), "Profile", Default = nameof(PlayerProfile.NewGame))]
[PlayerDataCollection(typeof(InventoryItem), "Inventory")]
public partial class GameSave { }
```

コレクションの要素型は、キーのメンバーに PlayerDataKey を付ける。生成されたクラスはコンストラクタで保存先を受け取り、OpenAsync で読み込みまで済ませて返せる。

```csharp
var save = await GameSave.OpenAsync(new DirectorySaveBackend(directory));
save.Profile.Update(_ => new PlayerProfile { Level = 42, Name = "Saved" });
save.Inventory.Upsert(new InventoryItem { ItemId = "sword", Count = 1 });
await save.CommitAsync();
```

M4U と harasu のセーブはこの宣言形で、対象は設定データ1つから始めている。

### 通知をまとめる

```csharp
using (session.SuppressNotifications())
{
    items.Upsert(new SampleItem("sword", 2));
    items.Upsert(new SampleItem("sword", 3));
    items.Upsert(new SampleItem("sword", 4));
}
```

抑制の間に行った同じキーへの書き込みは、抜けた時点で1回の変更としてまとめて通知される。

### 保存先を重ねる

```csharp
var backend = new EncryptedSaveBackend(
    new CompressedSaveBackend(new DirectorySaveBackend(directory)), passphrase);
```

装飾は内側から圧縮、外側へ暗号化の順に重ねる。鍵やパスフレーズが違うと読み込みは改ざんとして失敗する。

### Unity での登録

```csharp
builder.RegisterPlayerDataSession<GameSave>(relativeFolder: "PlayerData");
```

これで保存先とセッションが単一で登録され、起動時に LoadAsync が走る。間隔やポーズでの自動コミットが要る場合は、PlayerDataAutoSave を置いて Bind でセッションを渡す。

## 振る舞い

テストで固定している契約。

- コミットは全ドキュメントを1つのセーブとして書く。検証に失敗したら何も書かず、汚れた状態のまま残る
- 汚れていない状態でのコミットは何もしない。ファイルも作られない
- セーブが無い状態で読み込むと NotFound が返り、初期値が保たれ、汚れた状態にはならない
- 読み込みでは Loaded が1回だけ上がり、ドキュメントの Changed は上がらない
- 読み込んだセーブに未知のキーのドキュメントがあっても、次のコミットでそのまま残る
- 取得した値をその場で書き換えても、汚れた状態にはならない。書き込みは Update や Replace や Upsert を通す
- 通常の変更通知では、Previous はその書き込みが置き換えた値そのもの、つまり現在の値の1世代前になる。通知の抑制で合体した変更では、Previous は合体の最初の書き込みより前の値になり、Value は最新の値になる
- 移行は読み込み時に順に適用される。移行が欠けている場合と、未来の形式版の場合は例外になる
- DirectorySaveBackend は、現在の世代が壊れていたら前の世代へフォールバックする。マニフェスト自体が壊れていたら例外になる
- EncryptedSaveBackend は、ペイロードや鍵が改ざんされていると SaveTamperDetectedException で失敗する

## ホスト側の作業

- ドキュメントの型を用意する。MemoryPack の属性を付け、コレクションの要素にはキーの指定が要る
- 保存先を選ぶ。Unity では UnitySaveBackend が標準で、装飾を重ねるかどうかはホストが決める
- セッションの宣言か手組み立てか、どちらで作るかを決める
- 終了時のコミットはホストの担当。M4U では終了を保留してコミットを待ち、制限時間を過ぎたら諦めて終了する入口を自前で実装している。PlayerDataAutoSave の終了時コミットは投げっぱなしで、失敗はログにだけ残る点が違う
- 形式の版を上げるときは ISaveMigration の連なりを用意する
