# SceneScope

シーン遷移を担うパッケージ

## 概要

Unity でシーン遷移を Push / Pop で扱うための、小さなライブラリ。前の画面に戻る、ポーズ画面を上に重ねるといったことを、VContainer と Addressables の上で扱う。シーン内の画面遷移も同じパッケージで扱う。

## 入れ方

UPM で入れる。

```json
"com.dreamingdog0529.scenescope": "https://github.com/dreamingdog0529/UnityKits.git?path=/SceneScope/src/SceneScope.Unity/Assets/SceneScope.Unity"
```

## 使い方

```csharp
// 画面を進める
await navigator.PushAsync(new BuiltinSceneReference("Assets/Scenes/Gameplay.unity"));
// 1つ戻る
await navigator.PopAsync();
```
