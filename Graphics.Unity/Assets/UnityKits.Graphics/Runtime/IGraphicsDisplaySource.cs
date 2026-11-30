using System.Collections.Generic;
using UnityEngine;

namespace UnityKits.Graphics
{
    /// <summary>
    /// 現在の表示状態（ウィンドウ寸法、表示モード、選択可能な解像度）を読み取る部分。
    /// 初期状態の出所はここに寄せ、<see cref="GraphicsService"/> は保持と検証だけを担う。
    /// 差し替えることで、ウィンドウ表示のような実機でしか起きない初期状態もテストで検証できる。
    /// </summary>
    public interface IGraphicsDisplaySource
    {
        /// <summary>現在のウィンドウの幅。ディスプレイ解像度ではない</summary>
        int CurrentWidth { get; }

        /// <summary>現在のウィンドウの高さ。ディスプレイ解像度ではない</summary>
        int CurrentHeight { get; }

        bool IsFullScreen { get; }

        IReadOnlyList<Resolution> AvailableResolutions { get; }
    }
}
