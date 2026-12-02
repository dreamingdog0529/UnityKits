using UnityEngine;

namespace UnityKits.PlayerData.Unity.Editor
{
    public static class ViewerStatusVisuals
    {
        private static readonly Color _editable = new Color(0.24f, 0.62f, 0.31f);
        private static readonly Color _viewOnly = new Color(0.78f, 0.57f, 0.18f);
        private static readonly Color _unknown = new Color(0.43f, 0.48f, 0.54f);
        private static readonly Color _unreadable = new Color(0.78f, 0.35f, 0.35f);
        private static readonly Color _live = new Color(0.24f, 0.61f, 0.69f);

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

        public static Color LiveAccentColor() => _live;

        public static Color BadgeBackground(Color accent) => WithAlpha(accent, 0.18f);

        public static Color BadgeBorder(Color accent) => WithAlpha(accent, 0.5f);

        private static Color WithAlpha(Color color, float alpha) => new Color(color.r, color.g, color.b, alpha);
    }
}
