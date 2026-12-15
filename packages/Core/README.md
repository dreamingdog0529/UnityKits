# UnityKits.Core

UnityKits の共通基盤層パッケージ。汎用プリミティブ、アプリライフサイクル、階層時間管理、構造化ログ、オブジェクトプールを Pure C# コアとして提供し、Unity アダプタと Godot アダプタで各エンジンへ接続する。

## パッケージ構成

| レイヤ | プロジェクト / パッケージ | 役割 |
| --- | --- | --- |
| Pure C# コア | `packages/Core/src/UnityKits.Core/UnityKits.Core.csproj` | `netstandard2.1` 向けのエンジン非依存コア。Foundation・Lifecycle・Time・Logging・Pooling を提供 |
| Source Generator | `packages/Core/src/UnityKits.Time.SourceGenerator/UnityKits.Time.SourceGenerator.csproj` | `[TimeChannels]` から型安全な時間チャンネル階層を自動生成 |
| R3 アダプタ | `packages/Core/src/UnityKits.Core.R3/UnityKits.Core.R3.csproj` | Pure C# 向けの R3 リアクティブ拡張 |
| Unity アダプタ | `packages/Core/Unity/` | Unity 6000.6 向け UPM パッケージ。`UnityKits.Core`・`UnityKits.Core.R3`・`UnityKits.Core.VContainer` と `Unity/Analyzers/UnityKits.Time.SourceGenerator.dll` を同梱 |
| Godot アダプタ | `packages/Core/Godot/UnityKits.Core.Godot.csproj` | Godot 4 .NET 向けアダプタ。`GodotTimeDriverNode`・`TimeGodotExtensions`・`GodotAppLifecycleBridge`・`NodeDisposableExtensions`・`GodotLoggingPaths` を提供 |

## 導入

### Unity UPM

`Packages/manifest.json` に Git URL を追加する。

```json
"com.dreamingdog0529.core": "https://github.com/dreamingdog0529/UnityKits.git?path=/packages/Core/Unity"
```

### Godot 4 .NET

Godot プロジェクトの `.csproj` から `UnityKits.Core.Godot.csproj` を参照する。`[TimeChannels]` を使う場合は `UnityKits.Time.SourceGenerator.csproj` を Analyzer として追加する。ビルド時にリポジトリ直下の `.local-feed` へ NuGet パッケージも生成されるため、ローカルフィード経由でも導入できる。

```xml
<ItemGroup>
  <ProjectReference Include="path/to/packages/Core/Godot/UnityKits.Core.Godot.csproj" />
  <ProjectReference
    Include="path/to/packages/Core/src/UnityKits.Time.SourceGenerator/UnityKits.Time.SourceGenerator.csproj"
    OutputItemType="Analyzer"
    ReferenceOutputAssembly="false"
  />
</ItemGroup>
```

## 基本的な使い方

### Pure C# / Unity

```csharp
using UnityKits.Pooling;
using UnityKits.Time;

[TimeChannels]
public sealed partial class GameTimeChannels
{
    public sealed partial class GameplayChannel
    {
        public sealed partial class WorldChannel { }
        public sealed partial class UiChannel { }
    }
}

var time = new Time<GameTimeChannels>();
time.Channels.Gameplay.Scale = 0.5f;
time.Tick(1f / 60f);

using var pool = ObjectPool.Create(() => new byte[1024]).Build();
using var handle = pool.Rent();
```

### Godot

`TimeGodotExtensions.AttachToNode` で `Time<TChannels>` を `Node._Process` 駆動へ接続し、`GodotAppLifecycleBridge` でアプリケーション通知を `AppLifecycle` へ中継する。`IDisposable` は `NodeDisposableExtensions.BindToNode` でノードのツリー離脱に連動して破棄でき、ログ出力先は `GodotLoggingPaths.DefaultLogDirectory` から取得する。

```csharp
using Godot;
using UnityKits.Foundation.Disposables;
using UnityKits.Lifecycle;
using UnityKits.Logging;
using UnityKits.Time;

public sealed partial class BootstrapNode : Node
{
    private readonly Time<GameTimeChannels> _time = new();
    private readonly AppLifecycle _lifecycle = new();

    public override void _Ready()
    {
        _time.AttachToNode(this).BindToNode(this);
        new GodotAppLifecycleBridge(_lifecycle, this).BindToNode(this);

        var logDir = GodotLoggingPaths.DefaultLogDirectory;
        GD.Print($"Log directory: {logDir}");
    }
}
```

## テスト実行

```bash
dotnet test packages/Core/tests/UnityKits.Core.Tests/UnityKits.Core.Tests.csproj -c Release
dotnet test packages/Core/tests/UnityKits.Core.R3.Tests/UnityKits.Core.R3.Tests.csproj -c Release
dotnet test packages/Core/tests/UnityKits.Time.SourceGenerator.Tests/UnityKits.Time.SourceGenerator.Tests.csproj -c Release
```
