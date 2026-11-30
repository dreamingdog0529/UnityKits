# Changelog

## [0.4.0] - 2026-11-30

### Added

- 物理バックエンドに Box3D（`com.suvitruf.box3d`）が加わりました。
  別アセンブリ `UnityKits.Movement.Box3D` として入り、box3d パッケージが
  あるプロジェクトではモーターが自動で Box3D を使うようになります
  （モーターごとに付ける部品はありません）。box3d が無い環境では
  アセンブリ自体がコンパイルされず、従来どおり Unity の物理（PhysX）で
  動きます。公開 API は変わりません。
- Box3D で動かすときは、Unity コライダーと同じ GameObject に Box3D の
  鏡（`Box3DBody` と形の部品）を置きます。役割の対応は Unity 側と
  同じで、静的な地形は Static、スクリプトで動かす台は Kinematic、
  押せる小道具は Dynamic です。シーンに `Box3DWorld` が無ければ
  自動で作られます。
- Box3D を使うときの PhysX との違い：
  - `GroundInfo.Collider` は、鏡のある面では対の Unity コライダーに
    なり、Box3D だけで作られた面では null になります。
  - 静止時の接触距離が数ミリずれることがあります。
  - Box3D のワールドはモーターの `FixedUpdate` より前に進むため、
    モーターがかけ続ける力（接地荷重など）は次のステップに効きます。
    インパルスはどちらのバックエンドでも即時に効きます。台の姿勢は、
    ステップ開始時に `Box3DWorld` が Transform から写した姿勢で読まれます。
  - `FollowCamera` の衝突は Unity のコライダーを見ます。Box3D だけの
    シーンでは、カメラ用の Unity コライダーが無いと衝突しません。
  - トリガーは鏡にしません。Box3D の形状はすべて固体として扱います。
  - バックエンドの違うモーター同士は、互いに見えません。
  - 動的剛体どうしの細かな挙動（積み重なりや摩擦）は Box3D の
    ソルバ次第で、PhysX とは一致しません。
  - 鏡の形状は GameObject の Unity レイヤーで分類され、モーターの
    存在（プレゼンス）もモーターのレイヤーで登録されます。レイヤー
    衝突行列を実行中に変えた場合にも追随させたいときは、
    `Box3DWorld.SyncCollisionLayers` を有効にしてください。
  - モーター自身のカプセルは鏡にしないでください。存在は自動で
    登録されるため、鏡を置いても自分の形状としては無視されます。

## [0.3.0] - 2026-11-30

### Added

- アビリティの仕組み（`MovementAbility`）：移動の振る舞いを付け外しできる
  ようになりました。`CharacterMotor.AddAbility` / `RemoveAbility` /
  `GetAbility<T>` で登録し、速度を決めたいアビリティは優先度つきで
  所有権を取り合います。
- 標準のアビリティ3つ：通常移動（`LocomotionAbility`）、
  ジャンプ（`JumpAbility`）、しゃがみ（`CrouchAbility`）。
  最初から付いているので、付け外さなければ動きは従来どおりです。

### Changed

- 設定（`MotorSettings`）の内訳がアビリティごとに分かれました：
  移動は `Locomotion`、ジャンプは `Jump`、しゃがみは `Crouch` の中です。
  値そのものは従来どおりです。
- しゃがみの状態（`IsCrouched` / `IsCrouchedState`）は
  `CrouchAbility` 側へ移りました。`GetAbility<CrouchAbility>()` で取ります。

### Removed

- カスタム移動モード（`IMovementMode` / `SetMovementMode`）を削除しました。
  モードは、速度の所有権を望むアビリティとして表す形に一本化されています。
- `LocomotionAbility` を取り外して代わりを付けないと、速度を決める者が
  いなくなり、モーターは速度をそのまま通すだけになります（外力と
  ルートモーションは引き続き効きます）。

## [0.2.0] - 2026-11-30

### Added

- ジャンプまわり：コヨーテタイムと先行入力（ジャンプバッファ）。
- 着地の通知 `Landed`（衝撃速度と接地情報を運ぶ）と、状態の問い合わせ
  （`WasGrounded`、`GroundState`、`TryGetHeightAboveGround`）。
- 外力：`AddForce`、`AddImpulse`、`AddExplosionForce`、`Launch`。
- 位置と速度の直接変更：`SetPosition`、`Teleport`、`SetRotation`、`SetVelocity`。
- 衝突の無効化コントロール（`IgnoreCollision` / `IsIgnoringCollision`）と、
  接地の拘束を止める・再開する・消す操作
  （`PauseGroundConstraint` / `ResumeGroundConstraint` / `ClearGround`）。
- しゃがみ（`Crouch` / `UnCrouch`、頭上に余裕が無いときは立ち上がらない）。
- カスタム移動モード（`IMovementMode`）。有効な間はモードが速度方針を持ちます。
- ルートモーション対応（`ApplyRootMotion` と `RootMotionDriver`）。
- NavMesh ドライバ（別アセンブリ `UnityKits.Movement.NavMesh`）：
  経路の角を平面距離でたどり、経路から外れたら目的地へ引き直します。
- 入力コンポーネント（別アセンブリ `UnityKits.Movement.Input`）：
  Input System がある環境でのみ有効になります。
  `MotorInput` と `FollowCameraInput` を含みます。
- `FollowCamera` に衝突を追加：壁があると球キャストで手前に寄ります。

## [0.1.0] - 2026-11-30

### Added

- カプセル型キャラクター移動の最初の版です。
- `CharacterMotor`：キネマティックな Rigidbody を FixedUpdate で駆動するモーター。
  接地判定（斜面制限と崖端のはみ出し許容つき）、重力と落下上限、入力方向への回転、
  壁ずり、段差の乗り越え（0.45 mまで）と段差下りの吸着、2段までのジャンプと
  離し打ち切りに対応します。
- 動く床の運搬と、離脱時にその点の台の速度（線形＋接線）を引き継ぐ処理。
- 物理相互作用：動的ボディと他のキャラクターを質量比で押し、
  動的な台の上にいる間は質量ぶんの荷重をかけます。
- `FollowCamera`（別アセンブリ `UnityKits.Movement.Camera`）：対象を一定の
  距離・角度から追うだけのカメラ。距離は 2〜10、ピッチは ±80 度に収めます。
- 接地状態は R3 の `IsGroundedState` で公開します。
