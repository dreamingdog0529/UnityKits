using System;
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace UnityKits.Localization
{
    public static class TextElementLocalizationExtensions
    {
        public static bool TryGetFontDefinition(this ILocalizer localizer, out FontDefinition fontDefinition)
        {
            if (localizer is null)
            {
                throw new ArgumentNullException(nameof(localizer));
            }

            if (localizer.TryGetFont(out var resolved))
            {
                return resolved.TryGetFontDefinition(out fontDefinition);
            }

            fontDefinition = default;
            return false;
        }

        public static bool TryGetFontDefinition(
            this ILocalizer localizer,
            LocaleCode locale,
            out FontDefinition fontDefinition
        )
        {
            if (localizer is null)
            {
                throw new ArgumentNullException(nameof(localizer));
            }

            if (localizer.TryGetFont(locale, out var resolved))
            {
                return resolved.TryGetFontDefinition(out fontDefinition);
            }

            fontDefinition = default;
            return false;
        }

        public static IDisposable BindLocalizedText(
            this TextElement element,
            ILocalizer localizer,
            TextKey key,
            bool applyLocaleFont = false
        )
        {
            if (element is null)
            {
                throw new ArgumentNullException(nameof(element));
            }

            if (localizer is null)
            {
                throw new ArgumentNullException(nameof(localizer));
            }

            return new LocalizedTextBinding(element, localizer, () => localizer.Get(key), applyLocaleFont);
        }

        public static IDisposable BindLocalizedText(
            this TextElement element,
            ILocalizer localizer,
            TextKey key,
            Func<IReadOnlyDictionary<string, object?>> argsProvider,
            bool applyLocaleFont = false
        )
        {
            if (element is null)
            {
                throw new ArgumentNullException(nameof(element));
            }

            if (localizer is null)
            {
                throw new ArgumentNullException(nameof(localizer));
            }

            if (argsProvider is null)
            {
                throw new ArgumentNullException(nameof(argsProvider));
            }

            return new LocalizedTextBinding(
                element,
                localizer,
                () => localizer.Format(key, argsProvider()),
                applyLocaleFont
            );
        }

        public static IDisposable BindLocalizedText(
            this TextElement element,
            ILocalizer localizer,
            TextKey key,
            Func<(string Key, object? Value)> argProvider,
            bool applyLocaleFont = false
        )
        {
            if (element is null)
            {
                throw new ArgumentNullException(nameof(element));
            }

            if (localizer is null)
            {
                throw new ArgumentNullException(nameof(localizer));
            }

            if (argProvider is null)
            {
                throw new ArgumentNullException(nameof(argProvider));
            }

            return new LocalizedTextBinding(
                element,
                localizer,
                () => localizer.Format(key, argProvider()),
                applyLocaleFont
            );
        }

        public static IDisposable BindLocalizedFont(this VisualElement element, ILocalizer localizer)
        {
            if (element is null)
            {
                throw new ArgumentNullException(nameof(element));
            }

            if (localizer is null)
            {
                throw new ArgumentNullException(nameof(localizer));
            }

            return new LocalizedFontBinding(element, localizer);
        }

        private static void ApplyFont(VisualElement element, ILocalizer localizer)
        {
            if (localizer.TryGetFontDefinition(out var fontDefinition))
            {
                element.style.unityFontDefinition = fontDefinition;
            }
            else
            {
                element.style.unityFontDefinition = StyleKeyword.Null;
            }
        }

        private sealed class LocalizedTextBinding : IDisposable
        {
            private readonly TextElement _element;
            private readonly ILocalizer _localizer;
            private readonly Func<string> _textResolver;
            private readonly bool _applyLocaleFont;
            private bool _disposed;

            public LocalizedTextBinding(
                TextElement element,
                ILocalizer localizer,
                Func<string> textResolver,
                bool applyLocaleFont
            )
            {
                _element = element;
                _localizer = localizer;
                _textResolver = textResolver;
                _applyLocaleFont = applyLocaleFont;

                _localizer.LocaleChanged += OnLocaleChanged;
                _element.RegisterCallback<DetachFromPanelEvent>(OnDetachFromPanel);
                try
                {
                    Refresh();
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            private void OnLocaleChanged(LocaleCode _)
            {
                Refresh();
            }

            private void OnDetachFromPanel(DetachFromPanelEvent _)
            {
                Dispose();
            }

            private void Refresh()
            {
                if (_disposed)
                {
                    return;
                }

                _element.text = _textResolver();
                if (_applyLocaleFont)
                {
                    ApplyFont(_element, _localizer);
                }
            }

            public void Dispose()
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                _localizer.LocaleChanged -= OnLocaleChanged;
                _element.UnregisterCallback<DetachFromPanelEvent>(OnDetachFromPanel);
            }
        }

        private sealed class LocalizedFontBinding : IDisposable
        {
            private readonly VisualElement _element;
            private readonly ILocalizer _localizer;
            private bool _disposed;

            public LocalizedFontBinding(VisualElement element, ILocalizer localizer)
            {
                _element = element;
                _localizer = localizer;

                _localizer.LocaleChanged += OnLocaleChanged;
                _element.RegisterCallback<DetachFromPanelEvent>(OnDetachFromPanel);
                try
                {
                    ApplyFont(_element, _localizer);
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            private void OnLocaleChanged(LocaleCode _)
            {
                if (!_disposed)
                {
                    ApplyFont(_element, _localizer);
                }
            }

            private void OnDetachFromPanel(DetachFromPanelEvent _)
            {
                Dispose();
            }

            public void Dispose()
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                _localizer.LocaleChanged -= OnLocaleChanged;
                _element.UnregisterCallback<DetachFromPanelEvent>(OnDetachFromPanel);
            }
        }
    }
}
