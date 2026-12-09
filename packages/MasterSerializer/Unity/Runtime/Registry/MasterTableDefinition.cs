using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using UnityKits.MasterSerializer.Schema;

namespace UnityKits.MasterSerializer;

public sealed class MasterTableDefinition<TRow>
{
    public delegate bool RowParser(
        in TableRow row,
        [MaybeNullWhen(false)] out TRow value,
        ICollection<ValidationProblem> problems
    );

    readonly RowParser _tryParseRow;

    public MasterTableDefinition(MasterSchema schema, RowParser tryParseRow)
    {
        Schema = schema ?? throw new ArgumentNullException(nameof(schema));
        _tryParseRow = tryParseRow ?? throw new ArgumentNullException(nameof(tryParseRow));
    }

    public MasterSchema Schema { get; }

    public bool TryParseRow(
        in TableRow row,
        [MaybeNullWhen(false)] out TRow value,
        ICollection<ValidationProblem> problems
    )
    {
        if (problems == null)
        {
            throw new ArgumentNullException(nameof(problems));
        }

        return _tryParseRow(in row, out value, problems);
    }
}
