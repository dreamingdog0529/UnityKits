# Movement

キャラクター移動を担うパッケージ

## 概要

カプセル型キャラクターの移動を扱う。地面や坂、段差、動く床との接触を処理し、キネマティックな Rigidbody を FixedUpdate で駆動する。走りやジャンプといった挙動はアビリティとして差し替えられる。

## できること

- 地面・坂・段差・動く床に対応するカプセル移動
- ジャンプ、屈み、外力と打ち上げ、テレポート
- 挙動を差し替えるアビリティの合成
- 追随カメラと、NavMesh 上の移動

## 入れ方

UPM で入れる。

```json
"com.dreamingdog0529.movement": "https://github.com/dreamingdog0529/UnityKits.git?path=/Packages/UnityKits.Movement"
```

依存は R3 1.3.1 のみ。Input System がある環境では入力アダプタが、Box3D のパッケージがある環境では Box3D アダプタが、AI モジュールがある環境では NavMesh ドライバが、それぞれ自動で有効になる。NavMesh ドライバを使う場合はプロジェクトへ AI モジュールを入れる。モジュールが無い環境ではドライバだけが無効になり、本体のコンパイルには影響しない。

## 主な型

名前空間は、移動の本体が UnityKits.Movement、入力が UnityKits.Movement.Input、カメラが UnityKits.Movement.Camera、NavMesh が UnityKits.Movement.NavMesh、Box3D が UnityKits.Movement.Box3D。

- CharacterMotor — 移動の本体。Move、Jump、StopJumping、Crouch、UnCrouch、AddForce、AddImpulse、Launch、SetVelocity、Teleport、SetPosition、ApplyRootMotion、IgnoreCollision、PauseGroundConstraint を持ち、状態は IsGrounded、WasGrounded、Ground、Velocity の読み取り専用プロパティと Landed で公開する
- MotorSettings — モーターの設定。コンポーネント上にインラインで持ち、ScriptableObject ではない。Locomotion、Jump、Crouch の入れ子設定を持つ
- MovementAbility — 挙動の単位。VelocityOwnership で速度の所有を宣言し、ComputeVelocity で速度を返し、ステップ前後のフックを受ける
- LocomotionAbility / JumpAbility / CrouchAbility — 組み込みのアビリティ。Awake で自動登録される
- GroundInfo / LandingInfo — 地面と着地の情報
- SlopeLimitOverride — 坂の制限の上書き
- RootMotionDriver — ルートモーションの駆動
- MotorInput — 入力の受け口。固定の受け口に加えて、名前付きの追加アクションを MotorActionBinding で足せる
- MotorActionBinding — 追加アクション1件の受け口。押下と離反を R3 で公開する
- FollowCamera / FollowCameraInput — 追随カメラと、その入力
- NavMeshDriver — NavMesh 上の移動

## 使い方

### 動かす

ホストは CharacterMotor を持ち、入力を Move へ渡す。ReferenceFrame にカメラを渡すと、入力はカメラ基準になる。

```csharp
public sealed class MovementPlayerMovement
{
    private readonly CharacterMotor _motor;

    public bool IsGrounded => _motor.IsGrounded.CurrentValue;

    public MovementPlayerMovement(CharacterMotor motor, Camera camera)
    {
        _motor = motor;

        if (camera != null)
        {
            _motor.ReferenceFrame = camera.transform;
        }
    }

    public void Move(float horizontal, float vertical) => _motor.Move(new Vector2(horizontal, vertical));

    public void Jump() => _motor.Jump();

    public void StopJumping() => _motor.StopJumping();
}
```

設定はモーターが動き出す前に Settings へ書き込む。

```csharp
motor.Settings.Jump.MaxJumps = 1;
```

### アビリティを足す

速度を所有するアビリティは、VelocityOwnership で所有を宣言して ComputeVelocity で速度を返す。

```csharp
private sealed class ConstantVelocityAbility : MovementAbility
{
    private readonly int _priority;
    private readonly Vector3 _velocity;

    public ConstantVelocityAbility(int priority, Vector3 velocity)
    {
        _priority = priority;
        _velocity = velocity;
    }

    public override VelocityOwnership VelocityOwnership => VelocityOwnership.Claim(_priority);

    public override AbilityVelocity ComputeVelocity(in AbilityStep step)
    {
        return new AbilityVelocity(_velocity, false);
    }
}
```

登録と解除は AddAbility と RemoveAbility で行い、GetAbility<T> で取り出す。

### 追加アクション

MotorInput の固定の受け口は Move と Jump と Crouch で、ゲーム固有のアクションは追加アクションとして足す。Inspector で MotorActionBinding に名前とアクションを入れるか、実行時に AddExtraAction で登録する。押下と離反は Pressed と Released で届く。

```csharp
var dash = motorInput.FindExtraAction("Dash");
dash.Pressed.Subscribe(_ => dashAbility.TryDash());
```

アビリティへ届ける場合は BindAbility を使う。対象のアビリティが登録されていないか無効な間は届かない。

```csharp
motorInput.BindAbility<DashAbility>(dash, ability => ability.TryDash());
```

## バックエンド

物理の判定のバックエンドは MotorSettings の Backend で選ぶ。既定は PhysX。Box3D を選んだモーターは Box3D アダプタが判定を担い、ワールドは必要に応じて自動で用意される。Box3D を選んだのにアダプタのアセンブリが読み込まれていない環境では、例外で失敗する。

## 振る舞い

- 坂の制限を超える斜面は登れない。段差は 0.45 まで乗り越え、それを超えると塞がれる
- ジャンプの回数の既定は MaxJumps の 2。地面を離れた直後の猶予と、着地前の先行入力が効く
- 動く床の上では、床の平行移動とヨー回転と、その地点の速度を引き継ぐ
- Teleport は Landed を出さない。Landed は着地ごとに1回だけ流れる
- 速度の所有は VelocityOwnership で宣言する。None は所有を主張せず、Claim は優先度付きで主張し、Fallback は最も低い優先度で主張する。所有者は、有効で主張しているアビリティの中で優先度が最も高いものに決まり、同点では先に登録された方が取る。Locomotion は Fallback で宣言するため、他に主張するアビリティが無ければ常に Locomotion が取り、Jump と StopJumping は Locomotion が所有している間だけ効く
- 無効なアビリティはフックを呼ばれない
