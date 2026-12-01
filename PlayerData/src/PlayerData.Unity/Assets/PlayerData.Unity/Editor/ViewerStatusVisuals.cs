using UnityEngine;

namespace PlayerData.Unity.Editor
{
    /// <summary>
    /// ビューワーのステータスの色のルールを、ここに一本化しています。同じ
    /// <see cref="DocumentState"/> は、どこに出てきても同じアクセントカラーに対応します。ツリーのドット、
    /// 詳細ヘッダーのバッジ、詳細カードの左側のアクセントがそうです。色が飾りではなく、データとして
    /// 読めるようにするためです（このドキュメントは信用できるか、編集できるか、といったことです）。UIToolkit に依存しない純粋な作りにしているので、
    /// EditMode テストではウィンドウなしで対応関係を確認できます。
    /// </summary>
    public static class ViewerStatusVisuals
    {
        // 明るいエディタースキンでも暗いスキンでも読みやすいよう、中くらいのトーンを選んでいます。
        private static readonly Color _editable = new Color(0.24f, 0.62f, 0.31f); // 緑
        private static readonly Color _viewOnly = new Color(0.78f, 0.57f, 0.18f); // 琥珀色
        private static readonly Color _unknown = new Color(0.43f, 0.48f, 0.54f); // スレート色
        private static readonly Color _unreadable = new Color(0.78f, 0.35f, 0.35f); // 赤
        private static readonly Color _live = new Color(0.24f, 0.61f, 0.69f); // ティール色

        public static Color AccentColor(DocumentState state)
        {
            switch (state)
            {
                case DocumentState.Editable:
                    return _editable;
                case DocumentState.ReadOnlyRoundTrip:
                case DocumentState.ReadOnlyFormatVersion:
                    return _viewOnly;
                case DocumentState.UnknownKey:
                    return _unknown;
                case DocumentState.Unreadable:
                    return _unreadable;
                default:
                    return _unknown;
            }
        }

        /// <summary>
        /// ライブ（プレイモード中）のドキュメント向けのアクセントです。そのディスク上の <see cref="DocumentState"/> は
        /// 開くまで定まらないので、ツリーでは状態を推測せず「live」と示します。
        /// </summary>
        public static Color LiveAccentColor() => _live;

        public static Color BadgeBackground(Color accent) => WithAlpha(accent, 0.18f);

        public static Color BadgeBorder(Color accent) => WithAlpha(accent, 0.5f);

        private static Color WithAlpha(Color color, float alpha) =>
            new Color(color.r, color.g, color.b, alpha);
    }
}
