#nullable enable
using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace UnityKits.Assets
{
    /// <summary>
    /// Addressables のアセットを読み込み、ハンドルの解放までを所有するローダ。
    /// 読み込んだアセットはアドレスと型の組でキャッシュし、同じ組の再読み込みでは読み直さずに同じアセットを返す。
    /// 所有の形は2つある。1つはローダ自身による保持で、<see cref="LoadAsync{T}"/> で読み込んだアセットは
    /// <see cref="Release{T}"/>、<see cref="ReleaseAll"/>、破棄のいずれかで手放すまで保持される。
    /// もう1つはリース（<see cref="AcquireAsync{T}"/>）による参照カウントで、リースが全て破棄され、
    /// ローダ自身の保持も無くなった時点で解放される。
    /// </summary>
    public interface IAssetLoader : IDisposable
    {
        /// <summary>現在読み込まれていて、ローダまたはリースが保持しているアセットの数</summary>
        int LoadedCount { get; }

        /// <summary>
        /// アドレスでアセットを読み込む。同じアドレスと型の組がキャッシュにあれば、それを返す。
        /// 読み込んだアセットはローダ自身が保持し、<see cref="Release{T}"/> 等で手放すまで解放されない。
        /// ロードを開始した呼び出しのキャンセルトークンがロード自体を中断する。
        /// 進行中のロードに相乗りした呼び出しのトークンは、ロードには効かない。
        /// </summary>
        UniTask<T> LoadAsync<T>(string address, CancellationToken cancellation = default)
            where T : UnityEngine.Object;

        /// <summary>
        /// アドレスでアセットを読み込み、リースとして返す。同じアドレスと型の組がキャッシュにあれば読み直さない。
        /// リースの保持者が複数いても実ロードは1回で、最後のリースが破棄され、
        /// ローダ自身の保持も無くなった時点でアセットが解放される。
        /// ロードを開始した呼び出しのキャンセルトークンがロード自体を中断する。
        /// 進行中のロードに相乗りした呼び出しのトークンは、ロードには効かない。
        /// </summary>
        UniTask<IAssetLease<T>> AcquireAsync<T>(string address, CancellationToken cancellation = default)
            where T : UnityEngine.Object;

        /// <summary>
        /// ローダ自身が保持するアセットを1つ手放す。リースが残っていない場合はその場で解放され、キャッシュからも外れる。
        /// リースが残っている場合は、リースが全て破棄された時点で解放される。
        /// ローダ自身が保持していない（未読み込み、またはリースのみで保持されている）場合は false を返す。
        /// ロード中のアセットは対象にならない。
        /// </summary>
        bool Release<T>(string address)
            where T : UnityEngine.Object;

        /// <summary>
        /// ローダ自身が保持するアセットをすべて手放す。
        /// リースが残っているアセットは、リースが全て破棄された時点で解放される。
        /// </summary>
        void ReleaseAll();
    }

    /// <summary>
    /// シーンスコープで解決するローダ。そのシーンで読み込んだアセットは、シーンの破棄
    /// （スコープの破棄）に合わせて自動で解放される。リースもスコープの破棄で全て解放される。
    /// 保持されてアンロードされないシーンでは解放されない。
    /// </summary>
    public interface ISceneAssetLoader : IAssetLoader { }

    /// <summary>
    /// ルートスコープで解決する共有ローダ。シーンをまたいで生きるアセット用で、
    /// シーンの破棄では解放されない。リースの保持者が複数いる場合は、
    /// 最後のリースが破棄されるまでアセットは生き続ける。
    /// </summary>
    public interface ISharedAssetLoader : IAssetLoader { }
}
