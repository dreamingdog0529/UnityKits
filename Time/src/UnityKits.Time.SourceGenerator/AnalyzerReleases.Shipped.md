## Release 0.2.0

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
TC0001 | UnityKits.Time.SourceGenerator | Error | TimeChannels のルート型および包含型は partial でなければなりません
TC0002 | UnityKits.Time.SourceGenerator | Error | 入れ子のチャネル型は partial でなければなりません
TC0003 | UnityKits.Time.SourceGenerator | Error | 入れ子のチャネル型は TimeChannel を土台とする非 static 非 abstract 非ジェネリッククラスでなければなりません
TC0004 | UnityKits.Time.SourceGenerator | Error | 入れ子のチャネル型の名前は Channel 接尾辞でなければなりません
TC0005 | UnityKits.Time.SourceGenerator | Error | TimeChannels ルート型は非 static 非 abstract 非ジェネリッククラスであり引数なしコンストラクタを手書きできません
TC0006 | UnityKits.Time.SourceGenerator | Error | 生成されるプロパティ名が予約メンバー名または既存メンバーと衝突しています
TC0007 | UnityKits.Time.SourceGenerator | Warning | TimeChannels ルート型に入れ子チャネルが定義されていません
