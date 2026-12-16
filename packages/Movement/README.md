# UnityKits.Movement

`com.unity.charactercontroller` + `com.unity.physics`（DOTS / Burst）で駆動するキネマティック・キャラクターモーターを提供する Unity パッケージ。バージョンは `0.9.0`（Unity 6000.6 以降対応）。

## 概要

Unity 専用パッケージとして、ECS ネイティブコアと MonoBehaviour ファサード（`CharacterMotor` / `MotorInputDriver` / `NavMeshDriver` / `RootMotionDriver` / `SlopeLimitOverride`）を単一の本体アセンブリ `UnityKits.Movement`（名前空間 `UnityKits.Movement`）へ統合している。

- **純 ECS 利用（大量キャラクター・多形状向け）**: `com.unity.charactercontroller` 1.4.5 と Unity Physics 6.6.0 上の Burst 並列ジョブで、カプセル・球・箱の 3 形状を同一パイプラインで処理する。`MotorColliderCache` によるフライウェイト共有 Blob と軽量群衆 Archetype（`MotorEntityFactory.CreateCrowdCharacter`）により、1,000〜10,000 体規模でも GC 0 bytes/step で動作する。
- **MonoBehaviour ファサード（`CharacterMotor`）**: PhysX 依存を持たず、`World.DefaultGameObjectInjectionWorld` の Unity Physics `CollisionWorld` へ直接クエリを行う。キャラクター自身の物理存在（Presence）も DOTS Entity として管理する。
- **標準 `[SerializeField]` + 専用カスタム Inspector**: ランタイムに独自 Inspector 属性を持たず、UI Toolkit（`CreateInspectorGUI`）ベースのコンポーネント専用 Editor でセクション分割・条件付き表示・再生中読み取り専用・操作ボタン・検索可能な `[SerializeReference]` 型選択を提供する。

## 入れ方

UPM で導入する。

```json
"com.dreamingdog0529.movement": "https://github.com/dreamingdog0529/UnityKits.git?path=/packages/Movement/Unity"
```

必須依存として Unity 公式パッケージ `com.unity.entities` (`6.6.0`)、`com.unity.physics` (`6.6.0`)、`com.unity.charactercontroller` (`1.4.5`)、`com.unity.inputsystem` (`1.20.1`)、`com.unity.burst` (`2.0.0`)、`com.unity.collections` (`6.6.0`)、`com.unity.mathematics` (`1.4.0`)、`com.unity.modules.ai` (`1.0.0`) を使用する。また、事前コンパイル済み DLL として本体は `Microsoft.Extensions.Logging.Abstractions.dll`、任意アダプタは `UnityKits.Movement.R3` で `R3.dll`、`UnityKits.Movement.Debug` で `System.Text.Json.dll` がプロジェクト内に配置されている前提となっている。サードパーティ・他パッケージ向け任意アダプタは導入環境でのみ自動的に有効になる。

### アセンブリ構成

- `UnityKits.Movement` — 本体ランタイムアセンブリ（`autoReferenced: true`、名前空間 `UnityKits.Movement`）。ECS ネイティブコア（`MotorInput`, `MotorGameplayState`, `MotorShapeMeta`, `MotorColliderCache`, `MotorSettingsBlob`, `SlopeLimitOverrideData`, `MovementGameObjectRef`, `UnityKitsCharacterProcessor`, `MovementSystemGroup`, `MotorEntityFactory`, `MotorAuthoring`）、`CharacterMotor`、`MotorSettings`、`MovementAbility`、`MotorInputDriver`、`NavMeshDriver`、`RootMotionDriver`、`SlopeLimitOverride` を提供。Unity Physics `CollisionWorld` へ直接クエリし、PhysX に依存しない。
- `UnityKits.Movement.R3` — `com.cysharp.r3` 導入時に有効になる任意アダプタ（`CharacterMotorR3Extensions` / `NavMeshDriverR3Extensions`）。名前空間は `UnityKits.Movement.R3`
- `UnityKits.Movement.VContainer` — `jp.hadashikick.vcontainer` 導入時に有効になる任意アダプタ。名前空間は `UnityKits.Movement.VContainer`
- `UnityKits.Movement.Debug` — `com.dreamingdog0529.debug` 導入時に有効になる任意アダプタ。名前空間は `UnityKits.Movement.Debug`
- `UnityKits.Movement.Editor` — UI Toolkit ベースの専用カスタム Inspector 群（`CharacterMotorEditor`, `MotorAuthoringEditor`, `RootMotionDriverEditor`, `SlopeLimitOverrideEditor`）および検索可能な `[SerializeReference]` 型選択ユーティリティ。`includePlatforms: ["Editor"]`、`autoReferenced: false`

## 純 ECS での利用（大量キャラクター・多形状）

```csharp
var settings = MotorSettingsBlob.CreateDefault();
var settingsBlob = MotorSettingsBlob.CreateBlob(in settings, Allocator.Persistent);
var shape = MotorShapeMeta.CreateCapsule(0.5f, 2.0f, 1.25f); // CreateSphere / CreateBox も同様

// フル機能キャラ（ジャンプ・しゃがみ・Ignore・接触イベント対応）
var player = MotorEntityFactory.CreateCharacter(entityManager, new float3(0f, 1.05f, 0f), 0f, in shape, settingsBlob);

// 軽量群衆キャラ（1,000〜10,000 体規模向け・共有 Blob・GC 0 bytes/step）
var npc = MotorEntityFactory.CreateCrowdCharacter(entityManager, new float3(2f, 1.05f, 0f), 0f, in shape, settingsBlob);

// 経路探索やステアリングからは BeforePhysicsSystemGroup で MotorInput へ書き込む
entityManager.SetComponentData(npc, new MotorInput { DesiredDirection = new float3(1f, 0f, 0f) });
```

### MotorColliderCache の寿命管理

`MotorColliderCache.GetOrCreateSet` と `MotorColliderCache.GetOrCreateCollider` は先頭引数に借用元の `World` を受け取り、正規化済みキーごとの共有 `BlobAssetReference<Collider>` に借用中 `World` を登録する。`MotorEntityFactory` は `entityManager.World` を自動登録するため、複数 `World` 間でも同一形状のコライダーを共有再利用できる。暖機後に同一 `World` が既存キーを再取得する命中経路は、生存変化がない限り全エントリ走査を行わず O(1) で完了する。

- **受付停止と破棄確認後の回収**: 初回借用時に各 `World` へ終了監視システムを接続し、`World.Dispose()` 開始時は該当 `World` からの新規借用を `ObjectDisposedException` で停止する。PlayMode 終了・アプリケーション終了・コードアンロード遷移中も新規借用を `InvalidOperationException` で停止し、生存中 `World` の Blob は強制解放せず安全側を維持したまま、`World` の破棄完了（`!world.IsCreated`）確認後に未参照エントリのみを回収する。Domain Reload 無効での PlayMode 再入時は受付を再開する。
- **生存中の `Clear()` 拒否**: 生存中の `World` が借用を保持している間に `MotorColliderCache.Clear()` を呼ぶと、部分解放を行わず `InvalidOperationException` で拒否される。
- **外部 Job の依存完了と回収責任（利用契約）**: `MotorColliderCache` は借用 `World` の生存状態のみを追跡し、キャッシュから取得した `BlobAssetReference<Collider>` を参照する外部 Job（ECS・物理・カスタム Job）の完了状態は自動検知しない。利用側は `World.Dispose()` や `MotorColliderCache.Clear()` を呼ぶ前に、借用コライダーを参照するすべての外部 Job の依存を必ず完了させる責任を持つ。すべての借用 `World` が破棄され外部 Job も完了した後に、`MotorColliderCache.Clear()` または破棄確認後の自動回収によって共有キャッシュを安全に回収できる。
- **コードアンロード時の契約**: `[OnCodeUnloading]` では新規借用とライフサイクルフック再登録を遮断し、破棄済み `World` 分を回収する。アンロード時点で生存中 `World` が借用を保持している場合、解放後使用を防ぐため Blob は強制解放せず警告ログを出力する。独自に生成した `World` を保持する利用側は、コードアンロード前に該当 `World` を破棄して回収を完了させる必要がある。

### シーン構成（Unity Physics 前提）

`CharacterMotor` および ECS システムはすべて DOTS の Unity Physics（`PhysicsWorldSingleton.CollisionWorld`）へ直接クエリする。PhysX コライダー（`BoxCollider` / `MeshCollider` / `TerrainCollider` / `Rigidbody`）は検知対象外。

1. ステージの床・壁・坂道・移動床は Unity Physics の `PhysicsCollider`（SubScene ベイクまたはランタイム Entity 生成）で構成する。
2. 移動床は `PhysicsVelocity` または `PhysicsMass` を持つ Entity の `LocalTransform` から姿勢を追従する。動的オブジェクトとの押し合いには `PhysicsMass`（`InverseMass > 0`）と `PhysicsVelocity` を持つ Entity を使用する。
3. `SlopeLimitOverride` による坂角度上限の上書きは、Entity へ `SlopeLimitOverrideData` を付与するか、`MovementGameObjectRef`（`UnityObjectRef<GameObject>`）で対応する `GameObject` と紐付ける。`GroundInfo.GameObject` / `MotorContact.GameObject` / `IgnoreCollision(GameObject)` も `MovementGameObjectRef` 経由（または他 `CharacterMotor` の Presence Entity）で解決される。

## コア API

名前空間はすべて `UnityKits.Movement`。

### 主な型

- `CharacterMotor` — キャラクター移動の本体コンポーネント。同期プロパティ（`IsGrounded`, `WasGrounded`, `IsCrouching`, `RemainingJumps`, `Velocity`, `KinematicVelocity`, `DynamicVelocity`, `Position`, `Rotation`, `Ground`）と C# イベント（`GroundedChanged`, `CrouchingChanged`, `RemainingJumpsChanged`, `Landed`, `ContactChanged`）、ロガー注入口 `Construct(ILogger<CharacterMotor>)` を公開する
- `MotorSettings` — 体格・重力・坂制限・質量・衝突レイヤーと、入れ子設定 `LocomotionSettings`、`JumpSettings`、`CrouchSettings`、`GroundingSettings`、`StepSettings`、`PlatformSettings` を保持するシリアライズ設定クラス。全プロパティでクランプ検証を行う
- `MovementAbility` / `AbilityContext` — ダッシュや水泳などのゲーム固有の速度オーバーライドを担う抽象基底と読み取り専用ステップ文脈
- `GroundInfo` / `LandingInfo` / `MotorContact` / `ContactPhase` — 接地・着地・接触イベントの値型とフェーズ列挙
- `MotorInputDriver` — Unity Input System の `MoveAction`、`JumpAction`、`CrouchAction` および `BindAbility<TAbility>` を `CharacterMotor` へ接続するコンポーネント
- `NavMeshDriver` — `SetDestination` と `Stop` で NavMesh 経路に沿って `CharacterMotor.MoveWorld` を駆動するコンポーネント。現在状態プロパティ（`IsNavigating`, `RemainingDistance`）と経路追従状態変化イベント（`NavigatingChanged`）を公開する
- `RootMotionDriver` — `Animator` のルートモーションを `CharacterMotor.ApplyRootMotion` へ橋渡しするコンポーネント
- `SlopeLimitOverride` — GameObject 単位で歩行可能な坂角度の上限を上書きするコンポーネント

### 基本の使い方

```csharp
public sealed class PlayerMovement
{
    private readonly CharacterMotor _motor;

    public bool IsGrounded => _motor.IsGrounded;

    public PlayerMovement(CharacterMotor motor, Camera camera)
    {
        _motor = motor;
        if (camera != null)
        {
            _motor.ReferenceFrame = camera.transform;
        }
    }

    public void Move(Vector2 input) => _motor.Move(input);

    public void Jump() => _motor.Jump();

    public void StopJumping() => _motor.StopJumping();

    public void SetCrouching(bool crouch) => _motor.SetCrouching(crouch);
}
```

## 任意アダプタ

### R3 (`UnityKits.Movement.R3`)

購読中のみコアの C# イベントへ接続するゼロ常駐コストの `Observable<T>` 拡張を提供する。

- `motor.ObserveIsGrounded(replayCurrent: true)`
- `motor.ObserveIsCrouching(replayCurrent: true)`
- `motor.ObserveRemainingJumps(replayCurrent: true)`
- `motor.ObserveLanded()`
- `motor.ObserveContacts()`
- `driver.ObserveIsNavigating(replayCurrent: true)`

### VContainer (`UnityKits.Movement.VContainer`)

`MovementVContainerExtensions` で `CharacterMotor` の登録と `ILogger<CharacterMotor>` 注入を行う。

```csharp
builder.RegisterCharacterMotor(_motor);
resolver.InjectCharacterMotor(spawnedMotor);
```

### Debug (`UnityKits.Movement.Debug`)

`motor.BindDebug(host)` でリアルタイムの状態スナップショットとパラメータ調整スライダを `SignalHost` へ登録する。

## カスタム Inspector (`UnityKits.Movement.Editor`)

ランタイム側は標準の `[SerializeField]` / `[SerializeReference]` のみを使用し、Editor 側の専用カスタム Inspector（UI Toolkit `CreateInspectorGUI`）で以下を提供する。

- `CharacterMotorEditor`: 設定のセクション分類（体格・物理・衝突・サブ設定）、Jump/Crouch の条件付き詳細表示、検索可能ドロップダウン付きアビリティリスト（型切替時の互換フィールド値保持）、「設定を検証」「設定を既定値に戻す」ボタン
- `MotorAuthoringEditor`: 形状種別・`CrouchEnabled`・`LightweightCrowdMode` に応じた条件付き表示、再生中読み取り専用、「既定値に戻す」ボタン
- `RootMotionDriverEditor`: 参照セクション、「同一オブジェクトから自動取得」ボタン
- `SlopeLimitOverrideEditor`: 坂制限セクション、「既定値に戻す」ボタン
