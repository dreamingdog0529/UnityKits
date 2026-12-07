# UnityKits.Movement

`com.unity.charactercontroller` + `com.unity.physics`（DOTS / Burst）で駆動するキネマティック・キャラクターモーターを提供する Unity パッケージ。バージョンは `0.8.0`。

## 概要

ECS ネイティブコア（`UnityKits.Movement.Core`）と既存の MonoBehaviour ファサード（`UnityKits.Movement`）の 2 層構成を提供する。

- **純 ECS 利用（大量キャラクター・多形状向け）**: `com.unity.charactercontroller` 1.4.5 と Unity Physics 6.6.0 上の Burst 並列ジョブで、カプセル・球・箱の 3 形状を同一パイプラインで処理する。`MotorColliderCache` によるフライウェイト共有 Blob と軽量群衆 Archetype（`MotorEntityFactory.CreateCrowdCharacter`）により、1,000〜10,000 体規模でも GC 0 bytes/step で動作する。
- **MonoBehaviour ファサード（`CharacterMotor`）**: 公開 API 16 型と任意アダプタ（R3 / Input / NavMesh / VContainer / Debug）を提供しつつ、PhysX 依存を持たず `World.DefaultGameObjectInjectionWorld` の Unity Physics `CollisionWorld` へ直接クエリを行う。キャラクター自身の物理存在（Presence）も DOTS Entity として管理する。

## 入れ方

UPM で導入する。

```json
"com.dreamingdog0529.movement": "https://github.com/dreamingdog0529/UnityKits.git?path=/Movement/Unity"
```

必須依存として `com.unity.entities` (`6.6.0`)、`com.unity.physics` (`6.6.0`)、`com.unity.charactercontroller` (`1.4.5`)、`com.unity.burst` (`2.0.0`)、`com.unity.collections` (`6.6.0`)、`com.unity.mathematics` (`1.4.0`) を使用する（Unity 6000.6 以降対応）。任意アダプタは対応パッケージが導入された環境で自動的に有効になる。

### アセンブリ構成

- `UnityKits.Movement.Core` — ECS ネイティブコア（`MotorInput`, `MotorGameplayState`, `MotorShapeMeta`, `MotorColliderCache`, `MotorSettingsBlob`, `SlopeLimitOverrideData`, `MovementGameObjectRef`, `UnityKitsCharacterProcessor`, `MovementSystemGroup`, `MotorEntityFactory`, `MotorAuthoring`）。`autoReferenced: false`
- `UnityKits.Movement` — `CharacterMotor` ファサードを提供するランタイムアセンブリ（`autoReferenced: false`、公開 16 型）。Unity Physics `CollisionWorld` へ直接クエリし、PhysX に依存しない。名前空間は `UnityKits.Movement`
- `UnityKits.Movement.R3` — `com.cysharp.r3` 導入時に有効になる任意アダプタ。名前空間は `UnityKits.Movement.R3`
- `UnityKits.Movement.Input` — `com.unity.inputsystem` 導入時に有効になる任意アダプタ。名前空間は `UnityKits.Movement.Input`
- `UnityKits.Movement.NavMesh` — `com.unity.modules.ai` 有効時に有効になる任意アダプタ。名前空間は `UnityKits.Movement.NavMesh`
- `UnityKits.Movement.NavMesh.R3` — `com.unity.modules.ai` と `com.cysharp.r3` の両方が有効な場合に有効になる任意アダプタ。名前空間は `UnityKits.Movement.NavMesh.R3`
- `UnityKits.Movement.VContainer` — `jp.hadashikick.vcontainer` 導入時に有効になる任意アダプタ。名前空間は `UnityKits.Movement.VContainer`
- `UnityKits.Movement.Inspector` — Inspector 拡張用の軽量ランタイム属性（`SubclassSelector`, `InspectorGroup`, `InspectorButton`, `InspectorReadOnly`, `ShowIf`, `HideIf`）。`autoReferenced: false`
- `UnityKits.Movement.Editor` — UI Toolkit ベースのエディタ拡張（検索可能な `SerializeReference` 型選択ドロップダウン、属性ベースカスタム Inspector）。`includePlatforms: ["Editor"]`、`autoReferenced: false`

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

### シーン構成（Unity Physics 前提）

`CharacterMotor` および `UnityKits.Movement.Core` はすべて DOTS の Unity Physics（`PhysicsWorldSingleton.CollisionWorld`）へ直接クエリする。PhysX コライダー（`BoxCollider` / `MeshCollider` / `TerrainCollider` / `Rigidbody`）は検知対象外。

1. ステージの床・壁・坂道・移動床は Unity Physics の `PhysicsCollider`（SubScene ベイクまたはランタイム Entity 生成）で構成する。
2. 移動床は `PhysicsVelocity` または `PhysicsMass` を持つ Entity の `LocalTransform` から姿勢を追従する。動的オブジェクトとの押し合いには `PhysicsMass`（`InverseMass > 0`）と `PhysicsVelocity` を持つ Entity を使用する。
3. `SlopeLimitOverride` による坂角度上限の上書きは、Entity へ `SlopeLimitOverrideData` を付与するか、`MovementGameObjectRef`（`UnityObjectRef<GameObject>`）で対応する `GameObject` と紐付ける。`GroundInfo.GameObject` / `MotorContact.GameObject` / `IgnoreCollision(GameObject)` も `MovementGameObjectRef` 経由（または他 `CharacterMotor` の Presence Entity）で解決される。

## コア API

名前空間は `UnityKits.Movement`。公開型は 16 型。

### 主な型

- `CharacterMotor` — キャラクター移動の本体コンポーネント。同期プロパティ（`IsGrounded`, `WasGrounded`, `IsCrouching`, `RemainingJumps`, `Velocity`, `KinematicVelocity`, `DynamicVelocity`, `Position`, `Rotation`, `Ground`）と C# イベント（`GroundedChanged`, `CrouchingChanged`, `RemainingJumpsChanged`, `Landed`, `ContactChanged`）、ロガー注入口 `Construct(ILogger<CharacterMotor>)` を公開する
- `MotorSettings` — 体格・重力・坂制限・質量・衝突レイヤーと、入れ子設定 `LocomotionSettings`、`JumpSettings`、`CrouchSettings`、`GroundingSettings`、`StepSettings`、`PlatformSettings` を保持するシリアライズ設定クラス。全プロパティでクランプ検証を行う
- `MovementAbility` — ダッシュや水泳などのゲーム固有の速度オーバーライドを担う抽象基底。`VelocityPriority` で優先度を宣言し、`ComputeVelocity` で速度を返す
- `AbilityContext` — アビリティの各フックへ渡される読み取り専用ステップ文脈（`Velocity`, `KinematicVelocity`, `DynamicVelocity` を含む）
- `GroundInfo` — 接地判定の結果を保持する値型。接触対象は `GameObject` として公開する
- `LandingInfo` — 着地時の落下速度と接地情報を保持する値型
- `MotorContact` / `ContactPhase` — 状態付き接触イベント（`Enter` / `Stay` / `Exit`）の値型とフェーズ列挙
- `SlopeLimitOverride` — GameObject 単位で歩行可能な坂角度の上限を上書きするコンポーネント
- `RootMotionDriver` — `Animator` のルートモーションを `CharacterMotor.ApplyRootMotion` へ橋渡しするコンポーネント

### 基本の使い方

`CharacterMotor` へ移動入力や操作を渡す。`ReferenceFrame` を設定すると `Move` はその基準フレームに沿った平面入力になり、`MoveWorld` は `ReferenceFrame` を無視してワールド空間の方向へ動く。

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

設定はインスペクタまたは起動前に `Settings` から調整する。ジャンプの無効化は `Settings.Jump.MaxJumps = 0`、しゃがみの無効化は `Settings.Crouch.Enabled = false` で行える。

### アビリティによる拡張

`MovementAbility` を継承し、`VelocityPriority` から非 `null` の整数を返すと速度所有権を主張できる。最も大きい優先度を持つ有効なアビリティが速度を決定し、同値の場合は先に登録されたアビリティが優先される。全アビリティが `null` を返す間はコア移動が実行される。登録・解除・取得は `AddAbility`、`RemoveAbility`、`GetAbility<T>`、`TryGetAbility<T>` を使う。

## 任意アダプタ

### R3 (`UnityKits.Movement.R3` / `UnityKits.Movement.NavMesh.R3`)

購読中のみコアの C# イベントへ接続するゼロ常駐コストの `Observable<T>` 拡張を提供する。

- `motor.ObserveIsGrounded(replayCurrent: true)`
- `motor.ObserveIsCrouching(replayCurrent: true)`
- `motor.ObserveRemainingJumps(replayCurrent: true)`
- `motor.ObserveLanded()`
- `motor.ObserveContacts()`
- `driver.ObserveIsNavigating(replayCurrent: true)`（`UnityKits.Movement.NavMesh.R3`）

### VContainer (`UnityKits.Movement.VContainer`)

`MovementVContainerExtensions` で `CharacterMotor` の登録と `ILogger<CharacterMotor>` 注入を行う。

```csharp
// LifetimeScope.Configure 内
builder.RegisterCharacterMotor(_motor);

// 動的生成したインスタンスへの注入
resolver.InjectCharacterMotor(spawnedMotor);
```

### MotorInput (`UnityKits.Movement.Input`)

`MoveAction`、`JumpAction`、`CrouchAction` を `CharacterMotor` へ接続する。カスタムアビリティの入力は `BindAbility<TAbility>` で `InputActionReference` を直接バインドする。

### NavMeshDriver (`UnityKits.Movement.NavMesh`)

`SetDestination` と `Stop` で NavMesh 経路に沿って `CharacterMotor.MoveWorld` を駆動する。ナビゲーション状態は `IsNavigating` と C# イベント `NavigatingChanged` で参照できる。

## エディタ拡張 (`UnityKits.Movement.Inspector` / `UnityKits.Movement.Editor`)

Unity 6000.3 以降の UI Toolkit（`CreateInspectorGUI` / `CreatePropertyGUI`）をベースとした Inspector 拡張を提供する。

- **`[SubclassSelector]`**: `[SerializeReference]` フィールドに対して検索可能な型選択ドロップダウン（`AdvancedDropdown`）を表示する。同名の型が複数ある場合は名前空間・宣言型で区別表示し、型切替時には互換シリアライズフィールドの元の値を保持する（`CharacterMotor._initialAbilities` へ適用済み）。
- **`[InspectorGroup("グループ名")]`**: フィールドやボタンを折りたたみ可能（`Foldable = true`）または固定枠（`Foldable = false`）のセクションへまとめる。入れ子のシリアライズクラス（`MotorSettings` 等）にも対応する。
- **`[InspectorButton("ラベル")]`**: 引数なしメソッドを Inspector から実行するボタンを追加する。`Mode` で `Always` / `EditModeOnly` / `PlayModeOnly` を制御でき、実行前に `Undo.RecordObjects` を記録する。
- **`[InspectorReadOnly]`**: フィールドを読み取り専用表示にする。`PlayModeOnly = true` で再生中のみ編集不可にできる（`MotorAuthoring.ShapeType` / `LightweightCrowdMode` へ適用済み）。
- **`[ShowIf]` / `[HideIf]`**: 同一オブジェクトまたは入れ子親オブジェクトの bool / enum フィールド・プロパティ・引数なしメソッドを評価して表示を切り替える（`MotorAuthoring`、`CrouchSettings`、`JumpSettings` へ適用済み）。

## 振る舞い

- 段差は `Settings.Step.MaxStepHeight`（既定 `0.45`）まで乗り越え、直後の接地を `ExtraStepCheckDistance` / `StepGroundingRadiusScale` で安定化する
- 崖端では `Settings.Grounding.SnapDistance`・`MaxDownwardSlopeChangeDegrees`・`CancelGroundingWhenMovingOffLedge`・`PerchOffset` で吸着と離地を制御し、`UseFlatBaseForGroundCheck = true` で平底相当の接地判定をオプトインできる
- 速度は `KinematicVelocity`（入力・アビリティ）と `DynamicVelocity`（重力・ジャンプ・外力・床離脱勢い）へ分離され、接地時の下向き張り付き速度は混入しない
- 移動床は床ローカル空間のアンカー点差分で追従し、`Settings.Platform` の `FollowMovement` / `FollowRotation` / `InheritVelocityOnLeave` で個別に制御できる
- `Teleport` および `SetPosition` を消費した物理ステップは `Transform` と DOTS Presence Entity の `LocalTransform` / `LocalToWorld` を即時更新し、経路近傍の動的ボディへ不要な運動量を与えない
- 動的 DOTS ボディから押された際は `AfterPhysicsSystemGroup` 上の `ICollisionEventsJob` により 2 体衝突相当の速度伝達を行い、めり込みや意図しない離地を防ぐ
- 定常の `FixedUpdate` ではヒープアロケーションを行わない（1 ステップあたり確保量 < 1 byte、実測 0 bytes）

## 0.6.0 から 0.7.0 への移行ノート

1. 利用側 `.asmdef` に `UnityKits.Movement` への明示参照を追加する（`autoReferenced: false` 化）。
2. 設定参照を更新する:
   - `settings.StepOffset` → `settings.Step.MaxStepHeight`
   - `settings.PerchOffset` → `settings.Grounding.PerchOffset`
   - `settings.PerchAdditionalHeight` → `settings.Grounding.PerchAdditionalHeight`
3. イベント購読を更新する:
   - C# イベント直接購読: `motor.Landed += OnLanded;`
   - R3 継続利用: `using UnityKits.Movement.R3;` を追加し、`motor.ObserveIsGrounded(...)` / `motor.ObserveLanded()` 等へ置換する（`NavMeshDriver` は `using UnityKits.Movement.NavMesh.R3;` の `driver.ObserveIsNavigating(...)`）。
4. VContainer 利用時は `builder.RegisterInstance(_motor)` を `builder.RegisterCharacterMotor(_motor)` へ置換すると `ILogger<CharacterMotor>` が自動注入される。
5. `AbilityContext` を直接生成しているテストがあれば、新コンストラクタの `kinematicVelocity`, `dynamicVelocity` 引数へ追従する。
