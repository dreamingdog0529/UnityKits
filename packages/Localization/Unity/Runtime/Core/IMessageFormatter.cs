using System.Collections.Generic;

namespace UnityKits.Localization
{
    public interface IMessageFormatter
    {
        string Format(LocaleCode locale, string pattern, IReadOnlyDictionary<string, object?> args);
    }
}
