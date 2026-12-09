# UnityKits.Health

DOTS（Unity Entities + Burst）ベースの体力・ダメージ・回復・シールド・無敵・死亡および蘇生ライフサイクル基盤パッケージ。

## 特長

- `float` ベースの現在体力・最大体力・シールド・無敵時間の決定的な一括処理
- バッファ駆動のダメージ要求・回復要求・ライフサイクル要求と `Order` 昇順の安定ソートによるモディファイア計算パイプライン
- `HealthDeadTag` / `HealthInvulnerableTag`（`IEnableableComponent`）による構造変更なしの高速チャンクフィルタ
- 状態確定後にシングルトンイベントバッファへ追記するゼロ GC かつ再入安全なイベント通知
- `HealthAuthoring` / `HealthBaker` によるシーン配置と `HealthFactory` / `HealthCommands` によるコード生成対応
- 任意アダプタ同梱：`UnityKits.Health.R3`（`com.cysharp.r3` 存在時に自動有効化）、`UnityKits.Health.Debug`（`com.dreamingdog0529.debug` 存在時に自動有効化）

## 導入（UPM）

```text
https://github.com/dreamingdog0529/UnityKits.git?path=/packages/Health/Unity
```

## 必須依存パッケージ

- `com.unity.burst` (`2.0.0`)
- `com.unity.collections` (`6.6.0`)
- `com.unity.entities` (`6.6.0`)
- `com.unity.mathematics` (`1.4.0`)

## 基本的な使い方

```csharp
using Unity.Entities;
using UnityKits.Health;

var spec = HealthSpec.Create(
    maxHealth: 100f,
    maxShield: 30f,
    initialShield: 30f,
    hitInvulnerabilityDuration: 0.25f
);
var entity = HealthFactory.Create(entityManager, in spec);

// ダメージと回復の投入
HealthCommands.EnqueueDamage(entityManager.GetBuffer<DamageRequest>(entity), 45f);
HealthCommands.EnqueueHeal(entityManager.GetBuffer<HealRequest>(entity), 20f);
```

## システム実行順（`HealthSystemGroup`）

1. `HealthEventClearSystem`：前フレームのイベントバッファをクリア
2. `HealthTimerSystem`：無敵タイマーおよび時限モディファイアの減算と失効除去
3. `HealthLifecyclePreSystem`：最大体力・シールド・無敵設定・蘇生の確定
4. `HealthDamageSystem`：モディファイア適用・シールド吸収・体力減算・死亡判定・被弾無敵付与
5. `HealthHealSystem`：モディファイア適用・オーバーヒール制御・回復確定
6. `HealthKillSystem`：無敵やシールドを貫通する確定即死の実行と残余要求クリア
