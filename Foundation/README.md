# Foundation

共通部品をまとめたパッケージ

## 概要

どのドメインにも属さない共通部品の置き場。一番下の層として、他の自作パッケージには依存しない。

部品をここに入れるかの基準は次の3つをすべて満たすこと。

1. 特定のドメインに属さない汎用の仕組みか、ドメインの基本型までで、ドメインの振る舞い自体は入れない
2. 実装とアダプタと運用面を持つサブシステムではなく、小さく自己完結した部品である
3. 一番下の層で、自分の他のパッケージに依存しない。Unity と標準スタックへの依存は可

## 入れ方

.NET 側は NuGet で入れる。

```bash
dotnet add package Foundation.Base
```

Unity 側は UPM で入れる。

```json
"com.dreamingdog0529.foundation": "https://github.com/dreamingdog0529/UnityKits.git?path=/Foundation/src/Foundation.Unity/Assets/Foundation"
```

## 旧パッケージからの移行

旧パッケージ `com.dreamingdog0529.refinedugui` を使っていた場合は、先にそちらを外してから Foundation を入れる。両方を同時に入れると型と GUID が重複する。名前空間と公開 API、スクリプトと asmdef の GUID は従来通りなので、コードの書き換えとシリアライズ済みコンポーネントの付け替えは要らない。変わるのはアセンブリ参照の名前だけで、参照側の asmdef は新しい名前へ読み替える。
