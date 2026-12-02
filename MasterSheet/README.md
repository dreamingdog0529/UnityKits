# MasterSheet

マスタデータの管理を担うパッケージ

## 概要

MasterMemory 向けのマスタデータ用ツール。スキーマは C# で定義し、値は Google Sheets や CSV で編集する。取り込むときに検証し、型付きのバイナリを作る。

## 試し方

試すだけなら Google も Unity もいらない。

```bash
dotnet run --project MasterSheet/samples/CsvQuickstart
```

## 入れ方

NuGet は `MasterSheet.Core` が必須で、使うストアに合わせて `MasterSheet.Csv` / `MasterSheet.GoogleSync` などを足す。Unity 連携は UPM で入れる。NuGet の DLL が先、UPM は後。

```json
"com.dreamingdog0529.mastersheet": "https://github.com/dreamingdog0529/UnityKits.git?path=/MasterSheet/src/MasterSheet.Unity/Assets/MasterSheet.Unity"
```
