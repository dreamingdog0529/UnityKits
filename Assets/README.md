# Assets

アセット読み込みの基盤を担うパッケージ

## 概要

Addressables の上に、参照カウントつきのリースでアセットを共有するローダを置く。同じアドレスは1回だけ読み込んで使い回し、リースが全部手放された時点で解放する。シーン単位のまとまりもあり、シーンを閉じるときにそのシーンの分をまとめて手放せる。読み込みの実体は IAssetBackend の受け口越しで、標準では Addressables 用の実装が付いている。

## 入れ方

UPM で入れる。

```json
"com.dreamingdog0529.assets": "https://github.com/dreamingdog0529/UnityKits.git?path=/Assets/src/Assets.Unity/Assets/UnityKits.Assets"
```
