using UnityEngine.UIElements;

namespace UnityKits.Logging.UI
{
    /// <summary>
    /// <see cref="LogViewerView"/> の初期化時に指定する構成オプションです。
    /// </summary>
    public sealed class LogViewerViewOptions
    {
        /// <summary>
        /// 使用する外部の <see cref="UnityEngine.UIElements.PanelSettings"/> を取得または設定します。
        /// 未指定の場合は既定設定で自動生成されます。
        /// </summary>
        public PanelSettings? PanelSettings { get; set; }

        /// <summary>
        /// 追加で適用する <see cref="UnityEngine.UIElements.StyleSheet"/> を取得または設定します。
        /// </summary>
        public StyleSheet? StyleSheet { get; set; }

        /// <summary>
        /// ログビューアのルート要素へ適用する <see cref="UnityEngine.UIElements.FontDefinition"/> を取得または設定します。
        /// </summary>
        public FontDefinition? FontDefinition { get; set; }

        /// <summary>
        /// パネルの描画順（sortingOrder）を取得または設定します。
        /// </summary>
        public int? SortingOrder { get; set; }
    }
}
