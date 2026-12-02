using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace SceneScope.Navigation.Unity
{
    /// <summary>
    /// 画面の中の子ビューをタブ式に切り替える表示側の部品。同時に見せるのは
    /// 1つだけで、切り替えでは今のビューを隠してから次のビューを見せる。
    /// 履歴は持たないので、画面遷移や戻る操作とは関わらない
    /// </summary>
    public sealed class TabViewSwitcher
    {
        private readonly IScreenPresentation[] _views;

        public TabViewSwitcher(IEnumerable<IScreenPresentation> views)
        {
            if (views == null)
                throw new ArgumentNullException(nameof(views));

            var list = new List<IScreenPresentation>();
            foreach (var view in views)
            {
                if (view == null)
                    throw new ArgumentException("ビューに null は混ぜられない", nameof(views));
                if (!list.Contains(view))
                    list.Add(view);
            }

            _views = list.ToArray();
        }

        /// <summary>切り替え対象のビューを渡された順に並べたもの</summary>
        public IReadOnlyList<IScreenPresentation> Views => _views;

        /// <summary>今見せているビュー。何も見せていない場合は null</summary>
        public IScreenPresentation? Current { get; private set; }

        /// <summary>
        /// ビューを選んで見せる。今のビューは先に隠す。既に見せているビューを
        /// 選んだ場合は何もしない
        /// </summary>
        public async UniTask SelectAsync(IScreenPresentation view, CancellationToken cancellationToken = default)
        {
            if (view == null)
                throw new ArgumentNullException(nameof(view));
            if (Array.IndexOf(_views, view) < 0)
                throw new InvalidOperationException("このスイッチャーに渡されていないビューは選べない");

            if (ReferenceEquals(Current, view))
                return;

            if (Current != null)
                await Current.HideAsync(cancellationToken);

            Current = view;
            await view.ShowAsync(cancellationToken);
        }

        /// <summary>今見せているビューを隠し、何も見せていない状態に戻す</summary>
        public async UniTask ClearAsync(CancellationToken cancellationToken = default)
        {
            if (Current == null)
                return;

            var current = Current;
            Current = null;
            await current.HideAsync(cancellationToken);
        }
    }
}
