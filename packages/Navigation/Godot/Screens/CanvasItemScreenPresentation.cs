using System;
using System.Threading;
using System.Threading.Tasks;
using Godot;

namespace UnityKits.Navigation.Godot
{
    /// <summary>
    /// <see cref="CanvasItem"/> の <see cref="CanvasItem.Visible"/> を用いて画面の表示・非表示および入力ブロックを制御する <see cref="IScreenPresentation"/> 実装です。
    /// </summary>
    public sealed class CanvasItemScreenPresentation : IScreenPresentation
    {
        private readonly CanvasItem _root;
        private readonly CanvasItem? _inputBlocker;

        /// <summary>
        /// 対象のルート <see cref="CanvasItem"/> と任意の入力ブロッカーを指定してインスタンスを生成します。
        /// </summary>
        /// <param name="root">表示・非表示を切り替える画面ルート。</param>
        /// <param name="inputBlocker">下位画面化時に入力を遮断するためのオーバーレイノード（<see cref="Control.MouseFilterEnum.Stop"/> を設定した <see cref="Control"/> 等）。省略時は入力ブロック制御を行いません。</param>
        public CanvasItemScreenPresentation(CanvasItem root, CanvasItem? inputBlocker = null)
        {
            ArgumentNullException.ThrowIfNull(root);
            ObjectDisposedException.ThrowIf(!IsAlive(root), root);
            if (inputBlocker is not null)
            {
                ObjectDisposedException.ThrowIf(!IsAlive(inputBlocker), inputBlocker);
            }

            _root = root;
            _inputBlocker = inputBlocker;
        }

        /// <summary>
        /// 表示制御対象の画面ルートを取得します。
        /// </summary>
        public CanvasItem Root => _root;

        /// <summary>
        /// 入力ブロック制御対象のオーバーレイノードを取得します。未設定の場合は <see langword="null"/> です。
        /// </summary>
        public CanvasItem? InputBlocker => _inputBlocker;

        /// <inheritdoc />
        public ValueTask ShowAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (IsAlive(_root))
            {
                _root.Visible = true;
            }

            return default;
        }

        /// <inheritdoc />
        public ValueTask HideAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (IsAlive(_root))
            {
                _root.Visible = false;
            }

            return default;
        }

        /// <inheritdoc />
        public void SetInputBlocked(bool isBlocked)
        {
            if (IsAlive(_inputBlocker))
            {
                _inputBlocker!.Visible = isBlocked;
            }
        }

        private static bool IsAlive(CanvasItem? item) =>
            item is not null && GodotObject.IsInstanceValid(item) && !item.IsQueuedForDeletion();
    }
}
