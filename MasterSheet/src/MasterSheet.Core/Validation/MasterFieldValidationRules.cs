using System;
using System.Collections.Generic;

namespace MasterSheet.Core;

public static class MasterFieldValidationRules
{
    public static bool IsUiKind(MasterFieldValidationKind kind) =>
        kind
            is MasterFieldValidationKind.OneOfList
                or MasterFieldValidationKind.Boolean
                or MasterFieldValidationKind.Reference;

    public static bool TryValidateComposition(
        IReadOnlyList<MasterFieldValidationSource> sources,
        out string? errorMessage
    )
    {
        if (sources == null)
        {
            throw new ArgumentNullException(nameof(sources));
        }

        var uiCount = 0;
        for (var i = 0; i < sources.Count; i++)
        {
            if (IsUiKind(sources[i].Kind))
            {
                uiCount++;
            }
        }

        if (uiCount > 0 && sources.Count > 1)
        {
            errorMessage =
                "Dropdown/checkbox validation (OneOfList/Boolean/Reference) cannot be combined with other validation sources.";
            return false;
        }

        errorMessage = null;
        return true;
    }

    public static bool TryValidateHint(bool hasHint, int sourceCount, out string? errorMessage)
    {
        if (hasHint && sourceCount == 0)
        {
            errorMessage = "MasterHint requires at least one validation source.";
            return false;
        }

        errorMessage = null;
        return true;
    }
}
