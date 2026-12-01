using System;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SceneScope
{
    /// <summary>
    /// Inspector に保存できるシーンの指定です。ビルトインのシーンも Addressables の
    /// シーンも指せます。<see cref="ToSceneReference"/> で実行時用の
    /// <see cref="SceneReference"/>（<see cref="BuiltinSceneReference"/> か
    /// <see cref="AddressableSceneReference"/>）に変えられます。
    /// </summary>
    /// <remarks>
    /// Unity は readonly な構造体をシリアライズできないので、この型は readonly には
    /// していません（readonly でない <c>[Serializable] struct</c> です）。
    /// <c>default(SceneKey)</c> では <see cref="Kind"/> が
    /// <see cref="SceneKind.Builtin"/>（既定値の 0）のままで <see cref="_builtin"/> は
    /// 未設定になるので、<see cref="GetUnsafeReason"/> は <see cref="UnsafeReason.Empty"/> を
    /// 返し、<see cref="ToSceneReference"/> は例外になります。
    /// </remarks>
    [Serializable]
    public struct SceneKey
    {
        public enum SceneKind
        {
            Builtin,
            Addressable,
        }

        public enum State
        {
            Unsafe,
            Regular,
            Addressable,
        }

        public enum UnsafeReason
        {
            /// <summary>キーは安全で、報告することはありません。</summary>
            None,

            /// <summary>シーンパスやアドレスがまだ焼き込まれていません。</summary>
            Empty,

            /// <summary>
            /// Eflatun.SceneReference と名前をそろえるために用意した値です。SceneScope は
            /// 編集時に実行時用の文字列を直接焼き込む方式で、GUID の対応表を持ち続けることは
            /// しないので、「対応表から値が見つからない」という事態が起きず、
            /// <see cref="GetUnsafeReason"/> がこの値を返すことはありません。編集時だけの
            /// 同等の検出（ドラッグしたアセットが前回の焼き込み以降に名前変更・移動された
            /// ことの検出）は、Editor アセンブリ側の SceneCatalogCache にあります。Runtime
            /// アセンブリからは AssetDatabase を参照できないため、ここには置いていません。
            /// </summary>
            NotInMaps,

            /// <summary>
            /// 焼き込まれたビルトインのシーンパスが、Build Settings に今登録されていない
            /// （または無効になっている）状態です。
            /// </summary>
            NotInBuild,
        }

        // 編集時だけの意味です。SceneKeyPropertyDrawer のドラッグ＆ドロップ先になります。
        // Runtime アセンブリからは UnityEditor を参照できないので、型は UnityEditor.SceneAsset
        // ではなく基底の Object にしてあります。SceneAsset 固有の扱いはドロワー側にあります。
        // 実行時のロード処理からは読まれません。
        [SerializeField]
        UnityEngine.Object _asset;

        // 編集時だけの意味です。下の文字列フィールドを最後に焼き込んで以降に、_asset が
        // 名前変更・移動されていないかを SceneKeyPropertyDrawer が見分けるためのものです。
        // 実行時のロード処理からは読まれません。
        [SerializeField]
        string _guid;

        [SerializeField]
        SceneKind _kind;

        [SerializeField]
        string _builtin;

        [SerializeField]
        string _address;

        public SceneKind Kind => _kind;

        public static SceneKey FromBuiltin(string scenePath) =>
            new() { _kind = SceneKind.Builtin, _builtin = scenePath };

        public static SceneKey FromAddressable(string address) =>
            new() { _kind = SceneKind.Addressable, _address = address };

        public SceneReference ToSceneReference()
        {
            return _kind switch
            {
                SceneKind.Builtin => new BuiltinSceneReference(_builtin),
                SceneKind.Addressable => new AddressableSceneReference(_address),
                _ => throw new InvalidOperationException($"Unknown SceneKind: {_kind}"),
            };
        }

        public bool TryGetSceneReference(out SceneReference reference)
        {
            if (GetState() == State.Unsafe)
            {
                reference = null;
                return false;
            }
            reference = ToSceneReference();
            return true;
        }

        public bool TryGetBuiltinScenePath(out string scenePath)
        {
            if (_kind == SceneKind.Builtin && !string.IsNullOrEmpty(_builtin))
            {
                scenePath = _builtin;
                return true;
            }
            scenePath = null;
            return false;
        }

        public bool TryGetAddress(out string address)
        {
            if (_kind == SceneKind.Addressable && !string.IsNullOrEmpty(_address))
            {
                address = _address;
                return true;
            }
            address = null;
            return false;
        }

        public State GetState()
        {
            return GetUnsafeReason() == UnsafeReason.None
                ? (_kind == SceneKind.Builtin ? State.Regular : State.Addressable)
                : State.Unsafe;
        }

        public UnsafeReason GetUnsafeReason()
        {
            switch (_kind)
            {
                case SceneKind.Builtin:
                    if (string.IsNullOrEmpty(_builtin))
                        return UnsafeReason.Empty;
                    return IsRegisteredBuiltinScene(_builtin)
                        ? UnsafeReason.None
                        : UnsafeReason.NotInBuild;
                case SceneKind.Addressable:
                    return string.IsNullOrEmpty(_address) ? UnsafeReason.Empty : UnsafeReason.None;
                default:
                    return UnsafeReason.Empty;
            }
        }

        static bool IsRegisteredBuiltinScene(string scenePath)
        {
            var count = SceneManager.sceneCountInBuildSettings;
            for (var i = 0; i < count; i++)
            {
                if (SceneUtility.GetScenePathByBuildIndex(i) == scenePath)
                {
                    return true;
                }
            }
            return false;
        }
    }
}
