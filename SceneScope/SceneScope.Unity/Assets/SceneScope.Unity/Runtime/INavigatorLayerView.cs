using System.Collections.Generic;

namespace SceneScope
{
    /// <summary>
    /// 特定の <see cref="SceneLayer"/> の今の状態を見るためのビューです。
    /// <see cref="ISceneNavigator.Layer"/> から取得します。
    /// </summary>
    public interface INavigatorLayerView
    {
        int Depth { get; }

        bool CanGoBack { get; }

        /// <summary>このレイヤーで今ロードされている（一番上の）シーンの情報です。まだ何もロードしていなければ null です。</summary>
        SceneReference Current { get; }

        /// <summary>
        /// このレイヤーのスタックにある全エントリの情報を、一番下（最初に入ったもの）から
        /// 一番上（今表示されているもの）の順に並べたものです。まだ何もロードしていなければ空です。
        /// </summary>
        IReadOnlyList<SceneReference> Stack { get; }
    }
}
