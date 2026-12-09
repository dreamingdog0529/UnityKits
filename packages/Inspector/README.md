# UnityKits.Inspector

UI Toolkit ネイティブな Unity Inspector 拡張パッケージ（UPM 名: `com.dreamingdog0529.inspector`）。
外部パッケージ依存ゼロ・Unity 6000.6 前提で、以下の機能を提供します。

- **属性ベースの宣言的 Inspector 拡張**（`[InspectorGroup]` / `[ShowIf]` / `[HideIf]` / `[InspectorReadOnly]` / `[InspectorButton]` / `[SubclassSelector]`）
- **`[SerializeReference]` 検索付き型セレクタ**（`AdvancedDropdown` 検索、同名型の名前空間区別、型切替時の互換フィールド値保持、マルチオブジェクト編集対応）
- **専用 `CustomEditor` 向け UI Toolkit ヘルパ**（`InspectorUI`）

## 導入方法

### モノレポ内（ローカル参照）

`Packages/manifest.json`:

```json
{
  "dependencies": {
    "com.dreamingdog0529.inspector": "file:../../packages/Inspector/Unity"
  }
}
```

### 別プロジェクト（Git URL）

```json
{
  "dependencies": {
    "com.dreamingdog0529.inspector": "https://github.com/dreamingdog0529/UnityKits.git?path=/packages/Inspector/Unity"
  }
}
```

※ Unity Package Manager は Git URL 経由パッケージの `dependencies` にある別 Git URL パッケージを自動解決しないため、別パッケージが本パッケージに依存する場合は利用側の `manifest.json` にも `com.dreamingdog0529.inspector` を併記してください。

### asmdef 参照

`UnityKits.Inspector` は `autoReferenced: false` で定義されているため、利用側の `.asmdef` に明示参照を追加してください。

- Runtime アセンブリ: `"UnityKits.Inspector"` を `references` に追加
- Editor アセンブリ（`InspectorEditorBase` / `InspectorBuilder` / `InspectorUI` を使う場合）: `"UnityKits.Inspector.Editor"` を `references` に追加

## 使い方

### 1. PropertyDrawer 完結型（CustomEditor 不要）

`[SubclassSelector]`、`[ShowIf]` / `[HideIf]`、`[InspectorReadOnly]` は `PropertyDrawer` として登録されているため、フィールドに属性を付けるだけで任意の `MonoBehaviour` / `ScriptableObject` / シリアライズクラスで動作します。
Unity の `PropertyDrawer` 仕様上、CustomEditor を併用しない場合は 1 フィールドにつき 1 つの `PropertyAttribute` のみ適用されます。複数属性を組み合わせる場合は `InspectorEditorBase` を使用してください。

```csharp
using System;
using UnityEngine;
using UnityKits.Inspector;

public sealed class ExampleBehaviour : MonoBehaviour
{
    [InspectorReadOnly(PlayModeOnly = true)]
    [SerializeField]
    private int _id;

    [SerializeField]
    private bool _useOverride;

    [ShowIf(nameof(_useOverride))]
    [SerializeField]
    private float _overrideSpeed = 5f;

    [SerializeReference]
    [SubclassSelector]
    private IExampleAction _action;
}
```

### 2. Opt-in 継承型（グループ化・ボタン・属性併用を使う場合）

本パッケージは他アセットやカスタムエディタとの衝突を避けるため、グローバルな `[CustomEditor(typeof(UnityEngine.Object), true)]` を登録しません。`[InspectorGroup]`・`[InspectorButton]` や複数属性の併用を有効にしたい型に対して、Editor アセンブリ側で `InspectorEditorBase` を継承してください。

```csharp
using UnityEditor;
using UnityKits.Inspector.Editor;

[CustomEditor(typeof(ExampleBehaviour))]
[CanEditMultipleObjects]
internal sealed class ExampleBehaviourEditor : InspectorEditorBase { }
```

### 3. 専用 CustomEditor 向けヘルパ（`InspectorUI`）

Runtime に属性を付けずに専用 `CustomEditor` を組みたい場合は、`InspectorUI`（`CreateGroupBox`, `CreateFoldout`, `CreateSectionBox`, `AddPropertyField`, `BindVisibility`, `CreateActionButton`, `CreateSerializeReferenceElement`）を直接利用できます。

## 提供する属性

| 属性 | 対象 | 用途 |
| --- | --- | --- |
| `[InspectorGroup(name, Foldable = ..., DefaultExpanded = ...)]` | Field / Method | 折りたたみ可能または固定ボックスでグループ化（直下に入れ子クラスがグループを持つ場合に対応。同一グループ名は最初の指定を採用） |
| `[ShowIf(memberName, ...expectedValues)]` | Field / Method | 条件が真または指定値一致のとき表示（フィールド・プロパティ・引数なしメソッド対応。メソッド対象は `InspectorEditorBase` 経由でボタンに適用） |
| `[HideIf(memberName, ...expectedValues)]` | Field / Method | 条件が真または指定値一致のとき非表示（`[ShowIf]` と併用時は AND 評価） |
| `[InspectorReadOnly(PlayModeOnly = ...)]` | Field | 常時または PlayMode 中のみ読み取り専用 |
| `[InspectorButton(label, Mode = ...)]` | Method | インスタンスまたは静的の引数なし非ジェネリックメソッドをボタン化（インスタンスメソッドは `Undo.RecordObjects` 対応） |
| `[SubclassSelector(AllowNull = ..., PreserveValues = ...)]` | Field | `[SerializeReference]` 向けの検索付き型セレクタ（参照型のみ候補化、マルチオブジェクト対応） |
