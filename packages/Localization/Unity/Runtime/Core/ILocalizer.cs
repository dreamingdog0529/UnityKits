using System;
using System.Collections.Generic;

namespace UnityKits.Localization
{
    public interface ILocalizer
    {
        LocaleCode CurrentLocale { get; }

        event Action<LocaleCode>? LocaleChanged;

        string Get(TextKey key);

        bool TryGet(TextKey key, out string value);

        string Format(TextKey key, IReadOnlyDictionary<string, object?> args);

        string Format(TextKey key, (string Key, object? Value) arg1);

        string Format(TextKey key, (string Key, object? Value) arg1, (string Key, object? Value) arg2);

        string Format(
            TextKey key,
            (string Key, object? Value) arg1,
            (string Key, object? Value) arg2,
            (string Key, object? Value) arg3
        );

        string Format(
            TextKey key,
            (string Key, object? Value) arg1,
            (string Key, object? Value) arg2,
            (string Key, object? Value) arg3,
            (string Key, object? Value) arg4
        );

        bool TryGetFontId(out ResolvedFontId font);

        bool TryGetFontId(LocaleCode locale, out ResolvedFontId font);
    }
}
