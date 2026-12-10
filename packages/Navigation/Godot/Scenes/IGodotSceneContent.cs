using System;
using System.Collections.Generic;

namespace UnityKits.Navigation.Godot
{
    /// <summary>
    /// Godot サブシーンのルートノードが <see cref="SceneHandler"/> や <see cref="IScreenNavigator"/> を公開するための契約です。
    /// </summary>
    public interface IGodotSceneContent
    {
        /// <summary>
        /// シーンのライフサイクルハンドラを取得します。未設定の場合は <see langword="null"/> です。
        /// </summary>
        SceneHandler? Handler { get; }

        /// <summary>
        /// シーン内画面スタックを管理する <see cref="IScreenNavigator"/> を取得します。未設定の場合は <see langword="null"/> です。
        /// </summary>
        IScreenNavigator? ScreenNavigator { get; }

        /// <summary>
        /// シーン終了時に逆順で解放する非同期クリーンアップ一覧を取得します。
        /// </summary>
        IReadOnlyList<IAsyncDisposable> AsyncCleanups { get; }
    }
}
