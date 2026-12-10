using System;
using System.Collections.Generic;
using Godot;

namespace UnityKits.Localization.Godot
{
    /// <summary>
    /// <see cref="ResolvedFontId.FontId"/> から <see cref="Font"/> リソースを解決するスレッドセーフなレジストリです。
    /// </summary>
    public sealed class GodotFontRegistry : IDisposable
    {
        private readonly object _lock = new();
        private readonly Dictionary<string, Font> _fonts = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _resourcePaths = new(StringComparer.Ordinal);
        private readonly HashSet<string> _ownedFontIds = new(StringComparer.Ordinal);
        private readonly HashSet<string> _failedResourceIds = new(StringComparer.Ordinal);

        /// <summary>
        /// 指定したフォント ID に <see cref="Font"/> インスタンスを登録します。
        /// 外部から登録されたインスタンスの所有権は呼び出し元に残ります。
        /// </summary>
        /// <param name="fontId">フォント識別子（<see cref="LocalizationOptions.LocaleFontIds"/> の値に対応）。</param>
        /// <param name="font">対応付ける <see cref="Font"/> リソース。</param>
        /// <returns>メソッドチェーン用の自身のインスタンス。</returns>
        /// <exception cref="ArgumentException"><paramref name="fontId"/> が空または空白のみの場合。</exception>
        /// <exception cref="ArgumentNullException"><paramref name="font"/> が <see langword="null"/> の場合。</exception>
        public GodotFontRegistry Register(string fontId, Font font)
        {
            if (string.IsNullOrWhiteSpace(fontId))
            {
                throw new ArgumentException("Font ID must not be null or whitespace.", nameof(fontId));
            }

            ArgumentNullException.ThrowIfNull(font);
            ObjectDisposedException.ThrowIf(!GodotObject.IsInstanceValid(font), font);

            Font? previousOwned = null;
            lock (_lock)
            {
                if (_ownedFontIds.Remove(fontId) && _fonts.TryGetValue(fontId, out var existing))
                {
                    previousOwned = existing;
                }

                _resourcePaths.Remove(fontId);
                _failedResourceIds.Remove(fontId);
                _fonts[fontId] = font;
            }

            DisposeOwnedFont(previousOwned);
            return this;
        }

        /// <summary>
        /// 指定したフォント ID に Godot リソースパス（<c>res://</c> または <c>user://</c>）を登録します。
        /// 初回解決時に <see cref="ResourceLoader.Load{T}(string, string, ResourceLoader.CacheMode)"/> で遅延ロードされます。
        /// </summary>
        /// <param name="fontId">フォント識別子。</param>
        /// <param name="resourcePath">ロード対象の <c>res://</c> または <c>user://</c> パス。</param>
        /// <returns>メソッドチェーン用の自身のインスタンス。</returns>
        /// <exception cref="ArgumentException"><paramref name="fontId"/> または <paramref name="resourcePath"/> が不正な場合。</exception>
        public GodotFontRegistry RegisterResourcePath(string fontId, string resourcePath)
        {
            if (string.IsNullOrWhiteSpace(fontId))
            {
                throw new ArgumentException("Font ID must not be null or whitespace.", nameof(fontId));
            }

            var normalizedPath = GodotJsonTextTableLoader.ValidateGodotResourcePath(resourcePath, nameof(resourcePath));
            Font? previousOwned = null;
            lock (_lock)
            {
                if (_ownedFontIds.Remove(fontId) && _fonts.TryGetValue(fontId, out var existing))
                {
                    previousOwned = existing;
                }

                _fonts.Remove(fontId);
                _failedResourceIds.Remove(fontId);
                _resourcePaths[fontId] = normalizedPath;
            }

            DisposeOwnedFont(previousOwned);
            return this;
        }

        /// <summary>
        /// 指定したフォント ID の登録を解除します。内部ロード済みの <see cref="Font"/> は解放されます。
        /// </summary>
        /// <param name="fontId">解除するフォント識別子。</param>
        /// <returns>登録が存在して解除された場合は <see langword="true"/>。</returns>
        public bool Unregister(string fontId)
        {
            if (string.IsNullOrWhiteSpace(fontId))
            {
                return false;
            }

            Font? ownedToDispose = null;
            bool removed;
            lock (_lock)
            {
                if (_ownedFontIds.Remove(fontId) && _fonts.TryGetValue(fontId, out var existing))
                {
                    ownedToDispose = existing;
                }

                var removedFont = _fonts.Remove(fontId);
                var removedPath = _resourcePaths.Remove(fontId);
                _failedResourceIds.Remove(fontId);
                removed = removedFont || removedPath;
            }

            DisposeOwnedFont(ownedToDispose);
            return removed;
        }

        /// <summary>
        /// 登録済みのすべてのフォントおよびリソースパスをクリアし、内部ロード済みの <see cref="Font"/> を解放します。
        /// </summary>
        public void Clear()
        {
            List<Font>? ownedToDispose = null;
            lock (_lock)
            {
                if (_ownedFontIds.Count > 0)
                {
                    ownedToDispose = new List<Font>(_ownedFontIds.Count);
                    foreach (var ownedId in _ownedFontIds)
                    {
                        if (_fonts.TryGetValue(ownedId, out var existing))
                        {
                            ownedToDispose.Add(existing);
                        }
                    }
                }

                _fonts.Clear();
                _resourcePaths.Clear();
                _ownedFontIds.Clear();
                _failedResourceIds.Clear();
            }

            if (ownedToDispose is not null)
            {
                for (var i = 0; i < ownedToDispose.Count; i++)
                {
                    DisposeOwnedFont(ownedToDispose[i]);
                }
            }
        }

        /// <summary>
        /// レジストリをクリアし、内部ロード済みの <see cref="Font"/> リソースを解放します。
        /// </summary>
        public void Dispose()
        {
            Clear();
        }

        /// <summary>
        /// 指定したフォント ID が登録されているかどうかを返します。
        /// </summary>
        /// <param name="fontId">確認するフォント識別子。</param>
        /// <returns>登録されている場合は <see langword="true"/>。</returns>
        public bool Contains(string fontId)
        {
            if (string.IsNullOrWhiteSpace(fontId))
            {
                return false;
            }

            lock (_lock)
            {
                return _fonts.ContainsKey(fontId) || _resourcePaths.ContainsKey(fontId);
            }
        }

        /// <summary>
        /// フォント ID から対応する <see cref="Font"/> を解決します。
        /// </summary>
        /// <param name="fontId">解決するフォント識別子。</param>
        /// <param name="font">解決された <see cref="Font"/>。見つからない場合は <see langword="null"/>。</param>
        /// <returns>有効な <see cref="Font"/> を解決できた場合は <see langword="true"/>。</returns>
        public bool TryGetFont(string fontId, out Font? font)
        {
            if (string.IsNullOrWhiteSpace(fontId))
            {
                font = null;
                return false;
            }

            string? pathToLoad;
            lock (_lock)
            {
                if (_fonts.TryGetValue(fontId, out var cached))
                {
                    if (GodotObject.IsInstanceValid(cached))
                    {
                        font = cached;
                        return true;
                    }

                    _fonts.Remove(fontId);
                    _ownedFontIds.Remove(fontId);
                }

                if (_failedResourceIds.Contains(fontId) || !_resourcePaths.TryGetValue(fontId, out pathToLoad))
                {
                    font = null;
                    return false;
                }
            }

            var loaded = ResourceLoader.Load<Font>(pathToLoad);
            if (loaded is not null && GodotObject.IsInstanceValid(loaded))
            {
                var shouldDisposeLoaded = false;
                lock (_lock)
                {
                    if (
                        _resourcePaths.TryGetValue(fontId, out var currentPath)
                        && string.Equals(currentPath, pathToLoad, StringComparison.Ordinal)
                        && !_fonts.ContainsKey(fontId)
                    )
                    {
                        _fonts[fontId] = loaded;
                        _ownedFontIds.Add(fontId);
                        font = loaded;
                        return true;
                    }

                    shouldDisposeLoaded = true;
                    if (_fonts.TryGetValue(fontId, out var existing) && GodotObject.IsInstanceValid(existing))
                    {
                        font = existing;
                    }
                    else
                    {
                        font = null;
                    }
                }

                if (shouldDisposeLoaded)
                {
                    DisposeOwnedFont(loaded);
                }

                return font is not null;
            }

            lock (_lock)
            {
                if (
                    _resourcePaths.TryGetValue(fontId, out var currentPath)
                    && string.Equals(currentPath, pathToLoad, StringComparison.Ordinal)
                )
                {
                    _failedResourceIds.Add(fontId);
                }
            }

            font = null;
            return false;
        }

        /// <summary>
        /// <see cref="ResolvedFontId"/> から対応する <see cref="Font"/> を解決します。
        /// </summary>
        /// <param name="resolvedFontId"><see cref="ILocalizer.TryGetFontId(out ResolvedFontId)"/> で解決されたフォント ID。</param>
        /// <param name="font">解決された <see cref="Font"/>。見つからない場合は <see langword="null"/>。</param>
        /// <returns>有効な <see cref="Font"/> を解決できた場合は <see langword="true"/>。</returns>
        public bool TryGetFont(ResolvedFontId resolvedFontId, out Font? font)
        {
            if (!resolvedFontId.HasFont)
            {
                font = null;
                return false;
            }

            return TryGetFont(resolvedFontId.FontId, out font);
        }

        private static void DisposeOwnedFont(Font? font)
        {
            if (font is not null && GodotObject.IsInstanceValid(font))
            {
                font.Dispose();
            }
        }
    }
}
