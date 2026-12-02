# PlayerData

プレイヤーのセーブデータを担うパッケージ

## 概要

.NET と Unity 向けの、セッション単位で扱うプレイヤーのセーブデータ。型付きのドキュメントを 1 つのセーブとしてまとめてコミットする。

## 入れ方

.NET では NuGet で入れる。

```bash
dotnet add package PlayerData.Core
```

Unity では NuGetForUnity などで Core を先に入れてから、UPM パッケージを足す。

```json
"com.dreamingdog0529.playerdata": "https://github.com/dreamingdog0529/UnityKits.git?path=/PlayerData/src/PlayerData.Unity/Assets/PlayerData.Unity"
```
