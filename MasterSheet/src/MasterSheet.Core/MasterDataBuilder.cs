using System;
using MasterMemory;
using MasterMemory.Validation;

namespace UnityKits.MasterSheet.Core;

public static class MasterDataBuilder
{
    public static byte[] Build(DatabaseBuilderBase builder, Action<DatabaseBuilderBase> appendAll)
    {
        if (builder == null)
        {
            throw new ArgumentNullException(nameof(builder));
        }

        if (appendAll == null)
        {
            throw new ArgumentNullException(nameof(appendAll));
        }

        appendAll(builder);
        return builder.Build();
    }

    public static void ValidateOrThrow(Func<ValidateResult> validate)
    {
        if (validate == null)
        {
            throw new ArgumentNullException(nameof(validate));
        }

        var result = validate();
        if (result.IsValidationFailed)
        {
            throw new InvalidOperationException(result.FormatFailedResults());
        }
    }
}
