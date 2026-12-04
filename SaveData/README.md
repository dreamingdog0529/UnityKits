# UnityKits.SaveData

プレイヤーのセーブデータを担うパッケージ

## 概要

.NET と Unity 向けの、セッション単位で扱うプレイヤーのセーブデータ。型付きのドキュメントを 1 つのセーブとしてまとめてコミットする。

ドキュメントは単一値の IDoc と、キー付きコレクションの IBag の2形。書き込みはメモリ上で行い、CommitAsync で全ドキュメントをまとめて保存先へ書く。保存先は ISaveBackend の受け口越しで、検証を通らなければ何も書かない。形式の版が上がったときの移行と、保存データの改ざん検出までを同じ枠で扱う。

## 入れ方

.NET では NuGet で入れる。

```bash
dotnet add package UnityKits.SaveData
```

R3 の Observable として購読する場合は、追加で R3 アダプタパッケージを入れる。

```bash
dotnet add package UnityKits.SaveData.R3
```

コアの変更通知は標準の C# イベントで提供され、R3 への依存を持たない。

Unity では NuGetForUnity などで `UnityKits.SaveData` を先に入れてから、UPM パッケージを足す。

```json
"com.dreamingdog0529.savedata": "https://github.com/dreamingdog0529/UnityKits.git?path=/SaveData/Unity"
```

Unity 側のパッケージは Newtonsoft Json の UPM パッケージに依存する。R3 向け拡張と VContainer 向け登録拡張はそれぞれ存在検知で有効化されるアダプタアセンブリとして同梱されており、対象パッケージを導入したプロジェクトでのみ有効になる。

コアは NuGet から参照する。バージョンは 0.9.0 で、ローカルのフィードから配布している。

DLL の再発行は、.NET 側の語彙や公開 API を変える変更と常に対にする。同じ変更の中でバージョンを上げ、task publish-unity で `UnityKits.SaveData` と `UnityKits.SaveData.R3` をローカルフィードへ再発行し、新規の消費プロジェクトでコンパイルできることを確認する。語彙を変えた場合は、この文書の移行ノートへ旧名と新名の対応を同じ変更で追記する。

## 移行ノート

### 0.9.0

パッケージ名の統一に伴い、PlayerData から SaveData へ改名した。

- NuGet パッケージ ID を `UnityKits.PlayerData` から `UnityKits.SaveData` へ、`UnityKits.PlayerData.R3` から `UnityKits.SaveData.R3` へ変更した
- 名前空間とアセンブリを `UnityKits.SaveData` 体系へ変更し、UPM パッケージ名を `com.dreamingdog0529.savedata` と `com.dreamingdog0529.savedata.editor` へ、Define を `UNITYKITS_SAVEDATA_R3` と `UNITYKITS_SAVEDATA_VCONTAINER` へ変更した
- 公開型の名前は変更していない。暗号化のドメイン分離文字列と、保存先フォルダの既定値 `PlayerData` は、既存のセーブデータを読めるようにするため変更していない

### 0.8.0

命名規則統一と依存ポリシー整理に伴う破壊的変更を行った。移行期間中は旧 `UnityKits.PlayerData.Core` パッケージをローカルフィードに残置している。

- NuGet パッケージ ID を `UnityKits.PlayerData.Core` から `UnityKits.PlayerData` へ変更し、R3 購読拡張を独立パッケージ `UnityKits.PlayerData.R3` および Unity 側アダプタアセンブリ `UnityKits.PlayerData.R3` へ分離した
- コアから R3 依存を外し、`IDoc<T>.Changed`、`IBag<TKey, T>.Changed`、`ISaveSession.DirtyChanged`、`ISaveSession.Loaded`、`ISaveSession.Committed` を標準 C# イベントへ変更した。R3 で購読する場合は `AsObservable`、`AsChangeObservable`、`DirtyChangedAsObservable`、`LoadedAsObservable`、`CommittedAsObservable` を使用する
- Unity 側アセンブリと名前空間を `UnityKits.PlayerData.Unity.Editor` から `UnityKits.PlayerData.Editor` へ、`UnityKits.PlayerData.Unity.VContainer` から `UnityKits.PlayerData.VContainer` へ改名した

### 0.7.0

0.6.1 では IBag へ列挙の継承を足したのにバージョンを上げなかったため、中身の違う 0.6.1 の DLL が複数流通した。0.7.0 でその列挙を含む形を正式な版として再発行し、あわせてキー操作の名前と形を .NET 標準ライブラリの辞書の形へ揃えた。旧名は残さない。

| 旧名 | 新名 |
|---|---|
| IBag.TryGet | IBag.TryGetValue |
| IBag.Contains | IBag.ContainsKey |
| IBag.Get | IBag のインデクサ |

## 主な型

名前空間は UnityKits.SaveData.Documents、UnityKits.SaveData.Sessions、UnityKits.SaveData.Persistence など、関心ごとに分かれている。

- ISaveSession — セッションの公開表面。読み込み、コミット、検証、移行を担う。実装は宣言から生成されるセッションクラスで、基底の SaveSession は直接は作れない
- IDoc<T> — 単一値のドキュメント。Value の読み取りと、Update と Replace による書き換えを行い、変更は Changed イベントで通知する
- IBag<TKey, T> — キー付きコレクションのドキュメント。Upsert や Remove などを行い、変更は Changed イベントで通知する。一覧は IBag 自体の foreach で列挙でき、列挙は開始時点の値の写しを回すため列挙中の書き込みで壊れない
- DocChange と BagChange — 変更の通知。置き換え前の値と現在の値を持ち、BagChange はキーと変更の種別も持つ
- ISaveBackend — 保存先の受け口。SaveBundle の読み書きだけを持つ
- DirectorySaveBackend — フォルダへ保存する標準の実装。世代管理つき
- SlotSaveBackend — スロットごとに保存先を分ける実装
- CompressedSaveBackend と EncryptedSaveBackend — 保存先を包む装飾。圧縮と暗号化を重ねられる
- ISaveMigration — 形式の版を上げる移行
- ISaveValidator と IValidatable — コミット前の検証

Unity 側の名前空間は UnityKits.SaveData.Unity と UnityKits.SaveData.VContainer。

- UnitySaveBackend — Application.persistentDataPath の下に保存先を作る ISaveBackend
- PlayerDataAutoSave — 一定間隔とポーズ時と終了時にコミットする MonoBehaviour
- RegisterPlayerDataSession — UnityKits.SaveData.VContainer の VContainer 登録拡張。保存先とセッションを登録し、起動時に読み込む入口まで用意する

## 型の関係

```mermaid
classDiagram
    class ISaveSession {
        +LoadAsync()
        +CommitAsync()
        +AddValidator(validator)
    }
    class SaveSession {
        <<abstract>>
    }
    class GeneratedSession["生成されたセッションクラス"]
    class IDoc~T~ {
        +Value T
        +Update(transform)
        +Replace(value)
    }
    class IBag~TKey, T~ {
        +Upsert(item)
        +Remove(key)
    }
    class DocChange~T~
    class BagChange~TKey, T~
    class ISaveBackend {
        +ReadAsync() SaveBundle
        +WriteAsync(bundle)
    }
    class SaveBundle
    class DirectorySaveBackend
    class SlotSaveBackend
    class CompressedSaveBackend
    class EncryptedSaveBackend
    class UnitySaveBackend
    class ISaveMigration
    class ISaveValidator
    class PlayerDataAutoSave
    ISaveSession <|.. SaveSession
    SaveSession <|-- GeneratedSession
    SaveSession --> ISaveBackend
    SaveSession o-- IDoc~T~
    SaveSession o-- IBag~TKey, T~
    IDoc~T~ ..> DocChange~T~ : Changed
    IBag~TKey, T~ ..> BagChange~TKey, T~ : Changed
    ISaveBackend <|.. DirectorySaveBackend
    ISaveBackend <|.. SlotSaveBackend
    ISaveBackend <|.. CompressedSaveBackend
    ISaveBackend <|.. EncryptedSaveBackend
    ISaveBackend <|.. UnitySaveBackend
    CompressedSaveBackend --> ISaveBackend : 内側
    EncryptedSaveBackend --> ISaveBackend : 内側
    ISaveBackend ..> SaveBundle : 読み書きの単位
    SaveSession ..> ISaveMigration : 読み込み時に適用
    SaveSession ..> ISaveValidator : コミット前に実行
    PlayerDataAutoSave --> ISaveSession : Bind
```

セッションは `SaveSession` を基底として宣言から生成され、保存先は `ISaveBackend` の受け口越しに差し替える。装飾のバックエンドは内側のバックエンドを包む。

## 使い方

### セッションを宣言で生成する

セッションは属性での宣言から作る。ソース生成でセッションクラスの本体が作られ、ドキュメントの追加は生成コードの中だけで行われる。文字列キーでドキュメントを足す API は公開されていない。

ドキュメントの型は MemoryPack の属性で直列化できる形にする。

```csharp
// 版に耐える形にしておくと、項目を足しても旧いセーブを読み続けられる
[MemoryPackable(GenerateType.VersionTolerant)]
public partial record SamplePlayerData(
    [property: MemoryPackOrder(0)] int Level,
    [property: MemoryPackOrder(1)] string Name);
```

```csharp
// 本体はソース生成が作るため、ここではドキュメントの構成だけを宣言する
[PlayerDataSession]
[PlayerDataSingle(typeof(PlayerProfile), "Profile", Default = nameof(PlayerProfile.NewGame))]
[PlayerDataCollection(typeof(InventoryItem), "Inventory")]
public partial class GameSave { }
```

コレクションの要素型は、キーのメンバーに PlayerDataKey を付ける。生成されたクラスはコンストラクタで保存先を受け取り、OpenAsync で読み込みまで済ませて返せる。

PlayerDataSession の AutoCommitOnDispose を true にすると、破棄時に未保存の変更があれば自動でコミットされる。宣言したセッションが自動コミット付きかどうかは属性で決まり、生成される DisposeAsync の説明にも同じ動作が書かれる。

```csharp
// 生成と読み込みをまとめて行い、使える状態のセッションを返す
var save = await GameSave.OpenAsync(new DirectorySaveBackend(directory, NullLogger<DirectorySaveBackend>.Instance));

// 書き込みはメモリ上だけで、この時点では保存先へ何も書かれていない
save.Profile.Update(_ => new PlayerProfile { Level = 42, Name = "Saved" });
save.Inventory.Upsert(new InventoryItem { ItemId = "sword", Count = 1 });

// コミットで初めて、全ドキュメントがまとめて保存先へ書かれる
await save.CommitAsync();
```

M4U と harasu のセーブはこの宣言形で、対象は設定データ1つから始めている。

### セッションのライフサイクル

セッションは次の段階で進む。段階の名前は API の名前と一致する。

1. 生成と読み込み — OpenAsync が生成と LoadAsync までを行い、Loaded に1回流れる。コンストラクタで作って LoadAsync を自分で呼ぶ形でもよい
2. 書き込み — ドキュメントの Update や Replace や Upsert でメモリ上の値が変わり、汚れた状態になると DirtyChanged に true が流れる。この段階では保存先へはまだ何も書かれていない
3. 通知抑制 — SuppressNotifications の範囲では変更通知がまとまり、抜けた時点でまとめて流れる
4. 検証 — AddValidator で登録した検証は、次のコミットの前に実行される
5. コミット — CommitAsync が永続化の境界で、全ドキュメントをまとめて保存先へ書き、Committed に流れる。検証に失敗した場合は何も書かれない
6. 破棄 — DisposeAsync で終える。AutoCommitOnDispose が宣言されている場合は、未保存の変更がここでコミットされる

```csharp
var save = await GameSave.OpenAsync(backend);

// 検証は次のコミットの直前に走り、失敗した場合は何も書かれない
save.AddValidator(session =>
{
    if (save.Profile.Value.Level < 0)
        throw new SaveValidationException("Level must be non-negative.");
});
save.Profile.Update(profile => profile with { Level = 42 });
await save.CommitAsync();
await save.DisposeAsync();
```

### 通知をまとめる

```csharp
// 抑制中の変更は通知されず、範囲を抜けた時点でキーごとに1回へまとまる
using (save.SuppressNotifications())
{
    save.Inventory.Upsert(new InventoryItem { ItemId = "sword", Count = 2 });
    save.Inventory.Upsert(new InventoryItem { ItemId = "sword", Count = 3 });
    save.Inventory.Upsert(new InventoryItem { ItemId = "sword", Count = 4 });
}
```

抑制の間に行った同じキーへの書き込みは、抜けた時点で1回の変更としてまとめて通知される。

### 保存先を重ねる

```csharp
// 装飾は内側ほど先に効き、読み込み時は逆順にほどかれる
var backend = new EncryptedSaveBackend(
    new CompressedSaveBackend(new DirectorySaveBackend(directory, NullLogger<DirectorySaveBackend>.Instance)), passphrase);
```

装飾は内側から圧縮、外側へ暗号化の順に重ねる。鍵やパスフレーズが違うと読み込みは改ざんとして失敗する。

### Unity での登録

```csharp
// 登録で起動時の読み込みまで用意されるため、読み込みの呼び出しはホスト側に要らない
builder.RegisterPlayerDataSession<GameSave>(relativeFolder: "UnityKits.SaveData");
```

これで保存先とセッションが単一で登録され、起動時に LoadAsync が走る。間隔やポーズでの自動コミットが要る場合は、PlayerDataAutoSave を置いて Bind でセッションを渡す。

## 振る舞い

テストで固定している契約。

- コミットは全ドキュメントを1つのセーブとして書く。検証に失敗したら何も書かず、汚れた状態のまま残る
- 汚れていない状態でのコミットは何もしない。ファイルも作られない
- セーブが無い状態で読み込むと NotFound が返り、初期値が保たれ、汚れた状態にはならない
- 読み込みでは Loaded に1回だけ流れ、ドキュメントの Changed は流れない
- 読み込みはメモリ上のドキュメントを保存済みの内容で置き換えるため、コミットしていない変更は読み込みで失われる
- 読み込んだセーブに未知のキーのドキュメントがあっても、次のコミットでそのまま残る
- 取得した値をその場で書き換えても、汚れた状態にはならない。書き込みは Update や Replace や Upsert を通す
- 通常の変更通知では、Previous はその書き込みが置き換えた値そのもの、つまり現在の値の1世代前になる。通知の抑制で合体した変更では、Previous は合体の最初の書き込みより前の値になり、Value は最新の値になる
- 移行は読み込み時に順に適用される。移行が欠けている場合と、未来の形式版の場合は例外になる
- DirectorySaveBackend は、現在の世代が壊れていたら前の世代へフォールバックする。マニフェスト自体が壊れていたら例外になる
- DirectorySaveBackend が残す世代は現在の世代と1つ前の世代だけで、コミットのたびにそれより古い世代が消える。残る1つ前の世代は、現在の世代が壊れたときのフォールバック先である。世代の削除に失敗した場合は次回のコミットで再び試みられる
- EncryptedSaveBackend は、ペイロードや鍵が改ざんされていると SaveTamperDetectedException で失敗する

## ホスト側の作業

- ドキュメントの型を用意する。MemoryPack の属性を付け、コレクションの要素にはキーの指定が要る
- 保存先を選ぶ。Unity では UnitySaveBackend が標準で、装飾を重ねるかどうかはホストが決める
- セッションを属性で宣言する
- 終了時のコミットはホストの担当。M4U では終了を保留してコミットを待ち、制限時間を過ぎたら諦めて終了する入口を自前で実装している。PlayerDataAutoSave の終了時コミットは投げっぱなしで、失敗はログにだけ残る点が違う
- 形式の版を上げるときは ISaveMigration の連なりを用意する
