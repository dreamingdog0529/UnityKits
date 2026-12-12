# UnityKits.Localization

ICU MessageFormat・フォールバック解決・参照カウント付きテーブルロード・言語別フォント選択に対応したローカライズ基盤パッケージ。Pure C# コアの上に Unity 6000.6 アダプタと Godot 4 .NET アダプタを備える。

## 設計方針

- Pure C# コア `UnityKits.Localization` はロケール解決・フォールバック・ICU MessageFormat・テーブルデータ契約・参照カウント付きロード・欠落キー方針・擬似ローカライズ・フォント識別子解決を担い、UnityEngine と Godot のどちらにも依存しない。非同期 API は `Task` / `ValueTask`、ログは `Microsoft.Extensions.Logging.Abstractions` を使用する。
- フォント実体はエンジン側の関心事とし、本体は `ResolvedFontId` までの解決を担う。Unity 側では `ResolvedFont` と UI Toolkit 連携へ、Godot 側では `GodotFontRegistry` と `Control` テーマフォント上書きへ接続する。
- Godot アダプタは `LocalizationService` / `ILocalizer` を唯一の真実とし、Godot 標準の `TranslationServer` とは二重に状態を持たない。バインド対象 `Control` は `AutoTranslateMode = Disabled` として二重翻訳の干渉を防ぎ、`TreeExiting` または返却 `IDisposable` で購読解除する。

## パッケージ構成

| レイヤ | プロジェクト / パッケージ | 役割 |
| --- | --- | --- |
| Pure C# コア | `packages/Localization/src/UnityKits.Localization/UnityKits.Localization.csproj` | `netstandard2.1` 向けのエンジン非依存コア。`Unity/Runtime/Core/*.cs` を共有コンパイル |
| Unity アダプタ | `packages/Localization/Unity/` | Unity 6000.6 向け UPM パッケージ。ScriptableObject アセット・Resources/AssetLoading ローダー・UI Toolkit 連携・Editor 支援・任意アダプタを統合 |
| Godot アダプタ | `packages/Localization/Godot/UnityKits.Localization.Godot.csproj` | Godot 4 .NET 向けアダプタ。`res://` / `user://` JSON ローダー・`Control` テキスト/フォントバインディング・`GodotFontRegistry` を提供 |

## 導入

### Unity UPM

`Packages/manifest.json` に Git URL を追加する。

```json
"com.dreamingdog0529.localization": "https://github.com/dreamingdog0529/UnityKits.git?path=/packages/Localization/Unity"
```

### Godot 4 .NET

Godot プロジェクトの `.csproj` から `UnityKits.Localization.Godot.csproj` を参照する。ビルド時にリポジトリ直下の `.local-feed` へ NuGet パッケージも生成されるため、ローカルフィード経由でも導入できる。

```xml
<ItemGroup>
  <ProjectReference Include="path/to/packages/Localization/Godot/UnityKits.Localization.Godot.csproj" />
</ItemGroup>
```

## Unity 環境の必須プリコンパイル DLL

Unity アセンブリは `overrideReferences: true` で以下のプリコンパイル DLL を参照するため、使用するアセンブリに応じて `Assets/Packages` 等への配置が必要。

| プリコンパイル DLL | 参照するアセンブリ |
| --- | --- |
| `Jeffijoe.MessageFormat.dll` (`MessageFormat` 8.0.0) | `UnityKits.Localization`, `UnityKits.Localization.Editor` |
| `Microsoft.Extensions.Logging.Abstractions.dll` | `UnityKits.Localization` |
| `R3.dll` | `UnityKits.Localization.R3` |
| `System.Text.Json.dll` | `UnityKits.Localization.Debug` |

## Unity アセンブリ構成

| アセンブリ | 配置 | 役割 | `defineConstraints` |
| --- | --- | --- | --- |
| `UnityKits.Localization` | `Unity/Runtime/` | Pure C# コアと ScriptableObject アセット・UI Toolkit 連携を統合したランタイム | なし |
| `UnityKits.Localization.Editor` | `Unity/Editor/` | キー定数自動生成・ICU 検証・CSV/JSON 入出力・Inspector・Audit Window | なし（Editor 専用） |
| `UnityKits.Localization.AssetLoading` | `Unity/Runtime/AssetLoading/` | `UnityKits.AssetLoading` 向けテーブルローダー | `UNITYKITS_LOCALIZATION_ASSETLOADING` |
| `UnityKits.Localization.R3` | `Unity/Runtime/R3/` | R3 向けロケール・テキスト・フォント購読拡張 | `UNITYKITS_LOCALIZATION_R3` |
| `UnityKits.Localization.VContainer` | `Unity/Runtime/VContainer/` | VContainer 登録拡張 `RegisterLocalization` | `UNITYKITS_LOCALIZATION_VCONTAINER` |
| `UnityKits.Localization.Debug` | `Unity/Runtime/Debug/` | `UnityKits.Debug` 連携 `BindDebug` | `UNITYKITS_LOCALIZATION_DEBUG` |

## 基本的な使い方

### Pure C#

```csharp
using UnityKits.Localization;

var options = new LocalizationOptions
{
    DefaultLocale = "ja",
    FallbackLocale = "en",
};

var loader = new InMemoryTextTableDataLoader()
    .AddSource("Ui", LocaleCode.Parse("ja"), new Dictionary<string, string> { ["Confirm"] = "決定" })
    .AddTranslation("Ui", LocaleCode.Parse("en"), new Dictionary<string, string> { ["Confirm"] = "Confirm" });

using var service = LocalizationService.Create(options).WithLoader(loader).Build();
using var scope = await service.LoadTableAsync("Ui");

var text = service.Get(new TextKey("Ui", "Confirm"));
await service.SetLocaleAsync(LocaleCode.Parse("en"));
```

### Unity

`LocalizationSettings` と `TextTableCatalog`（または Resources / AssetLoading）を渡し、UI Toolkit の `BindLocalizedText` / `BindLocalizedFont` で反映する。

```csharp
using UnityKits.Localization;

using var service = LocalizationService
    .Create(settings)
    .WithDirectCatalog(catalog)
    .Build();

using var scope = await service.LoadTableAsync("UiCommon");
using var binding = label.BindLocalizedText(service, new TextKey("UiCommon", "Confirm"), applyLocaleFont: true);
await service.SetLocaleAsync(LocaleCode.Parse("en"));
```

### Godot

`WithGodotJsonFiles` で `user://` 優先・`res://` フォールバック等の読み込み元を指定し、各 `Control` へ `BindLocalizedText` / `BindLocalizedFont` で反映する。

```csharp
using Godot;
using UnityKits.Localization;
using UnityKits.Localization.Godot;

var options = new LocalizationOptions
{
    DefaultLocale = "ja",
    FallbackLocale = "en",
};
options.LocaleFontIds["ja"] = "font_ja";
options.LocaleFontIds["en"] = "font_en";

using var fontRegistry = new GodotFontRegistry()
    .RegisterResourcePath("font_ja", "res://Fonts/JaFont.ttf")
    .RegisterResourcePath("font_en", "res://Fonts/EnFont.ttf");

using var service = LocalizationService
    .Create(options)
    .WithGodotJsonFiles("user://localization", "res://Localization")
    .Build();

using var scope = await service.LoadTableAsync("Common");
using var textBinding = label.BindLocalizedText(service, new TextKey("Common", "Greeting"));
using var fontBinding = label.BindLocalizedFont(service, fontRegistry);
await service.SetLocaleAsync(LocaleCode.Parse("en"));
```

## テスト実行

```bash
# Pure C# コア単体テスト
dotnet test packages/Localization/Localization.slnx -c Release -warnaserror --nologo

# Godot ヘッドレス結合テスト
bash tools/check-godot-tests.sh --filter "Localization"

# Unity EditMode テスト
tools/check-unity-tests.sh --filter "UnityKits.Localization"
```
