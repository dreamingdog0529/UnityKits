using System;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SceneScope
{
    // Unityはreadonlyな構造体をシリアライズできないため、この型はreadonlyにしない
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
            None,

            Empty,

            // GUIDの対応表を持ち続けないため、GetUnsafeReasonがこの値を返すことはない
            NotInMaps,

            NotInBuild,
        }

        // RuntimeアセンブリからはUnityEditorを参照できないため、型はSceneAssetではなくObjectにする
        [SerializeField]
        UnityEngine.Object _asset;

        [SerializeField]
        string _guid;

        [SerializeField]
        SceneKind _kind;

        [SerializeField]
        string _builtin;

        [SerializeField]
        string _address;

        public SceneKind Kind => _kind;

        public static SceneKey FromBuiltin(string scenePath) => new() { _kind = SceneKind.Builtin, _builtin = scenePath };

        public static SceneKey FromAddressable(string address) => new() { _kind = SceneKind.Addressable, _address = address };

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
            return GetUnsafeReason() == UnsafeReason.None ? (_kind == SceneKind.Builtin ? State.Regular : State.Addressable) : State.Unsafe;
        }

        public UnsafeReason GetUnsafeReason()
        {
            switch (_kind)
            {
                case SceneKind.Builtin:
                    if (string.IsNullOrEmpty(_builtin))
                        return UnsafeReason.Empty;
                    return IsRegisteredBuiltinScene(_builtin) ? UnsafeReason.None : UnsafeReason.NotInBuild;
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
