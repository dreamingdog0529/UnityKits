using System;
using System.Collections.Generic;
using System.Reflection;

namespace MasterSheet.Core;

public static class MasterRowParser
{
    public static T ParseRow<T>(MasterSchema schema, SheetRow row)
    {
        if (!TryParseRow<T>(schema, row, out var record, out var report))
        {
            throw new MasterValidationException(report);
        }

        return record!;
    }

    public static bool TryParseRow<T>(
        MasterSchema schema,
        SheetRow row,
        out T? record,
        out ValidationReport report
    )
    {
        var problems = new List<ValidationProblem>();
        object instance;
        try
        {
            instance = Activator.CreateInstance(typeof(T))
                ?? throw new InvalidOperationException(
                    $"Could not create instance of '{typeof(T)}'."
                );
        }
        catch (Exception ex)
        {
            report = new ValidationReport(
                new[]
                {
                    new ValidationProblem(
                        schema.TableName,
                        row.SheetRowNumber,
                        "(row)",
                        "ConstructFailed",
                        ex.Message
                    ),
                }
            );
            record = default;
            return false;
        }

        for (var i = 0; i < schema.Columns.Count; i++)
        {
            var column = schema.Columns[i];
            var cell = row[i];
            if (
                !MasterCellParser.TryParse(
                    cell,
                    column,
                    out var value,
                    out var errorCode,
                    out var errorMessage
                )
            )
            {
                problems.Add(
                    new ValidationProblem(
                        schema.TableName,
                        row.SheetRowNumber,
                        column.Name,
                        errorCode!,
                        errorMessage!
                    )
                );
                continue;
            }

            var property = typeof(T).GetProperty(
                column.Name,
                BindingFlags.Public | BindingFlags.Instance
            );
            if (property == null)
            {
                problems.Add(
                    new ValidationProblem(
                        schema.TableName,
                        row.SheetRowNumber,
                        column.Name,
                        "MissingProperty",
                        $"Property '{column.Name}' not found on '{typeof(T)}'."
                    )
                );
                continue;
            }

            try
            {
                property.SetValue(instance, value);
            }
            catch (Exception ex)
            {
                problems.Add(
                    new ValidationProblem(
                        schema.TableName,
                        row.SheetRowNumber,
                        column.Name,
                        "AssignFailed",
                        ex.Message
                    )
                );
            }
        }

        report = new ValidationReport(problems);
        if (!report.IsValid)
        {
            record = default;
            return false;
        }

        record = (T)instance;
        return true;
    }
}
