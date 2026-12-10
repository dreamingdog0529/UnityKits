using System;
using Godot;

namespace UnityKits.Foundation.Disposables
{
    /// <summary><see cref="IDisposable"/> の寿命を Godot <see cref="Node"/> のツリー離脱へ連動させる拡張メソッド群</summary>
    public static class NodeDisposableExtensions
    {
        /// <summary>対象 <see cref="Node"/> がツリーから離脱した際に <paramref name="disposable"/> を自動破棄</summary>
        /// <remarks>
        /// <see cref="Node.TreeExiting"/> シグナルに連動するため、再配置（Reparent）時にも破棄が発火する。
        /// シーンツリー未参加のノードを直接 <c>Free()</c> した場合には発火しない。
        /// </remarks>
        public static T BindToNode<T>(this T disposable, Node node)
            where T : notnull, IDisposable
        {
            ArgumentNullException.ThrowIfNull(disposable);
            ArgumentNullException.ThrowIfNull(node);

            if (!GodotObject.IsInstanceValid(node) || node.IsQueuedForDeletion())
            {
                disposable.Dispose();
                return disposable;
            }

            Action? onTreeExiting = null;
            onTreeExiting = () =>
            {
                if (GodotObject.IsInstanceValid(node))
                {
                    node.TreeExiting -= onTreeExiting;
                }

                disposable.Dispose();
            };

            node.TreeExiting += onTreeExiting;
            return disposable;
        }
    }
}
