# UnityKits.Movement

バックエンド非依存のキネマティック・キャラクターモーターを提供する Unity パッケージ。バージョンは `0.5.0`。

## 概要

カプセル型キャラクターの物理移動を `FixedUpdate` で駆動する。歩行・ジャンプ・しゃがみ・坂制限・段差昇降・動く床への追従・外力と押し出しをコアモーターへ統合し、ダッシュや水泳などのゲーム固有の速度オーバーライドを `MovementAbility` で拡張する。物理バックエンド契約は `UnityKits.Movement.Physics` として公開しており、既定の PhysX に加えて Box3D や独自バックエンドへ差し替えられる。

## 入れ方

UPM で導入する。

```json
"com.dreamingdog0529.movement": "https://github.com/dreamingdog0529/UnityKits.git?path=/Movement/Unity"
```

必須依存は R3 `1.3.1` のみ。任意アダプタは対応パッケージが導入された環境で自動的に有効になる。

### アセンブリ構成

- `UnityKits.Movement` — コアモーターと物理バックエンド契約を提供するランタイムアセンブリ。名前空間は `UnityKits.Movement` と `UnityKits.Movement.Physics`
- `UnityKits.Movement.Box3D` — `com.suvitruf.box3d` 導入時に有効になる任意アダプタ。名前空間は `UnityKits.Movement.Box3D`
- `UnityKits.Movement.Input` — `com.unity.inputsystem` 導入時に有効になる任意アダプタ。R3 依存なし。名前空間は `UnityKits.Movement.Input`
- `UnityKits.Movement.NavMesh` — `com.unity.modules.ai` 有効時に有効になる任意アダプタ。名前空間は `UnityKits.Movement.NavMesh`

## コア API

名前空間は `UnityKits.Movement`。

### 主な型

- `CharacterMotor` — キャラクター移動の本体コンポーネント。状態参照は `IsGrounded`、`IsCrouching`、`RemainingJumps`、`Velocity`、`Position`、`Rotation`、`Ground` の同期プロパティで公開し、離散イベントは R3 の `GroundedChanged`、`CrouchingChanged`、`RemainingJumpsChanged`、`Landed` で公開する
- `MotorSettings` — キャラクターの体格・重力・坂制限・段差・質量・衝突レイヤーと、入れ子設定 `LocomotionSettings`、`JumpSettings`、`CrouchSettings` を保持するシリアライズ設定クラス。全プロパティでクランプ検証を行う
- `MovementAbility` — ダッシュや水泳などのゲーム固有の速度オーバーライドを担う抽象基底。`VelocityPriority` で優先度を宣言し、`ComputeVelocity` で速度を返す
- `AbilityContext` — アビリティの各フックへ渡される読み取り専用ステップ文脈
- `GroundInfo` — 接地判定の結果を保持する値型。接触対象はバックエンド非依存の `GameObject` として公開する
- `LandingInfo` — 着地時の落下速度と接地情報を保持する値型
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

        // カメラを渡すと入力の向きがカメラ基準になり、省略時はワールド基準のままになる
        if (camera != null)
        {
            _motor.ReferenceFrame = camera.transform;
        }
    }

    // 操作の受け口はこのクラスへ集め、実際の移動処理はモーター側へ委譲する
    public void Move(Vector2 input) => _motor.Move(input);

    public void Jump() => _motor.Jump();

    public void StopJumping() => _motor.StopJumping();

    public void SetCrouching(bool crouch) => _motor.SetCrouching(crouch);
}
```

設定はインスペクタまたは起動前に `Settings` から調整する。ジャンプの無効化は `Settings.Jump.MaxJumps = 0`、しゃがみの無効化は `Settings.Crouch.Enabled = false` で行える。

### アビリティによる拡張

`MovementAbility` を継承し、`VelocityPriority` から非 `null` の整数を返すと速度所有権を主張できる。最も大きい優先度を持つ有効なアビリティが速度を決定し、同値の場合は先に登録されたアビリティが優先される。全アビリティが `null` を返す間はコア移動が実行される。

```csharp
public sealed class DashAbility : MovementAbility
{
    public float Speed = 14f;
    public float Duration = 0.2f;

    private bool _isDashing;
    private float _remainingTime;
    private Vector3 _direction;

    // ダッシュ中だけ値を返して速度の決定権を取り、通常時はコア移動へ譲る
    public override int? VelocityPriority => _isDashing ? 10 : null;

    public void Trigger(Vector3 direction)
    {
        _direction = direction.normalized;
        _remainingTime = Duration;
        _isDashing = true;
    }

    public override Vector3 ComputeVelocity(in AbilityContext context) => _direction * Speed;

    // テレポートで位置が飛ぶため、進行中のダッシュはここで取り消す
    public override void OnTeleported() => _isDashing = false;

    // ダッシュの寿命はステップ後のフックで残り時間を減らして管理する
    public override void OnAfterStep(in AbilityContext context)
    {
        if (!_isDashing)
        {
            return;
        }

        _remainingTime -= context.DeltaTime;
        if (_remainingTime <= 0f)
        {
            _isDashing = false;
        }
    }
}
```

登録・解除・取得は `AddAbility`、`RemoveAbility`、`GetAbility<T>`、`TryGetAbility<T>` を使う。

## 型の関係

```mermaid
classDiagram
    class CharacterMotor {
        +Settings MotorSettings
        +Velocity Vector3
        +Move(input)
        +Jump()
        +AddAbility(ability)
    }
    class MotorSettings
    class LocomotionSettings
    class JumpSettings
    class CrouchSettings
    class MovementAbility {
        +VelocityPriority int?
        +ComputeVelocity(context) Vector3
    }
    class AbilityContext
    class IMovementBackend
    class IMovementSurface
    class MovementHit
    class MovementBackends {
        +Register(id, factory)$
        +Create(id, context)$ IMovementBackend
    }
    class Box3DBackend {
        +UseAsDefault()$
    }
    class RootMotionDriver
    class MotorInput
    class NavMeshDriver
    CharacterMotor *-- MotorSettings
    MotorSettings *-- LocomotionSettings
    MotorSettings *-- JumpSettings
    MotorSettings *-- CrouchSettings
    CharacterMotor o-- MovementAbility
    MovementAbility ..> AbilityContext
    CharacterMotor --> IMovementBackend
    MovementBackends ..> IMovementBackend : 生成
    Box3DBackend ..> MovementBackends : 既定登録
    IMovementBackend ..> MovementHit : クエリ結果
    IMovementBackend ..> IMovementSurface : 接触面
    RootMotionDriver --> CharacterMotor
    MotorInput --> CharacterMotor
    NavMeshDriver --> CharacterMotor
```

`CharacterMotor` が移動の本体で、設定は `MotorSettings`、速度の上書きは `MovementAbility`、物理クエリは `IMovementBackend` へ分ける。

## 物理バックエンド

バックエンド契約は `UnityKits.Movement.Physics` 名前空間で公開している。

### 主な型

- `MovementBackends` — 文字列 ID ベースのバックエンドファクトリレジストリ。`PhysX` が標準登録され、`DefaultId` の初期値になる
- `IMovementBackend` — キャスト・オーバーラップ・プレゼンス同期を担う物理バックエンド契約
- `IMovementSurface` — 接触面の GameObject・他モーター・坂制限上書き・プラットフォーム姿勢・動的剛体操作を表す契約
- `MovementBackendContext` — バックエンド生成時に渡されるモーター情報と衝突無視判定の文脈
- `MovementQueryFilter` — 物理クエリのレイヤーフィルタ
- `MovementHit` — キャストヒット 1 件の位置・法線・距離・サーフェス

### バックエンドの切り替え

- PhysX を使う場合は追加設定不要
- Box3D を使う場合は `com.suvitruf.box3d` を導入し、起動時に `Box3DBackend.UseAsDefault()` を呼ぶか、個別の `CharacterMotor.BackendId` へ `Box3DBackend.Id` を指定する。ファクトリ登録は起動時に自動で行われる
- 独自バックエンドを使う場合は `MovementBackends.Register` で登録するか、`CharacterMotor.SetBackend` で直接注入する
- 要求された `BackendId` が未登録の場合、`Awake` で `InvalidOperationException` を送出する

## 任意アダプタ

### MotorInput

名前空間は `UnityKits.Movement.Input`。`MoveAction`、`JumpAction`、`CrouchAction` を `CharacterMotor` へ接続する。カスタムアビリティの入力は `BindAbility<TAbility>` で `InputActionReference` を直接バインドする。

```csharp
// 結線の戻り値は解除に使うため、フィールドへ保持する
_dashBinding = _motorInput.BindAbility<DashAbility>(_dashAction, dash => dash.Trigger(transform.forward));
```

### NavMeshDriver

名前空間は `UnityKits.Movement.NavMesh`。`SetDestination` と `Stop` で NavMesh 経路に沿って `CharacterMotor.MoveWorld` を駆動する。ナビゲーション状態は `IsNavigating` と R3 の `NavigatingChanged` で参照できる。

## 振る舞い

- 段差は `StepOffset` の既定値 0.45 まで乗り越える
- ジャンプ回数の既定は `MaxJumps` の 2 で、コヨーテタイムと着地前の先行入力バッファを設定できる
- 定常の `FixedUpdate` ではヒープアロケーションを行わない。R3 のイベント用 `Subject` は初回アクセス時に遅延生成される
- `SetCrouching(false)` を天井の下で呼んだ場合、頭上の空間が空いた瞬間に自動で立ち姿勢へ戻る
- `AddForce` は `ForceMode` の全 4 モードに対応する
- `SetVelocity` で上向き速度を与えると上昇離地として扱われ、水平方向の強制離地が必要な場合は `ForceUnground` を併用する
- `Teleport` は速度・外力・ジャンプ予約・プラットフォーム追跡をクリアし、全アビリティへ `OnTeleported` を通知し、`Landed` を発火せずに地面を再プローブする
- Box3D バックエンドを使用する場合、モーターの GameObject へ PhysX の `Rigidbody` や `CapsuleCollider` は付与されない
