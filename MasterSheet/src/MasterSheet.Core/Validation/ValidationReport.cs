using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace UnityKits.MasterSheet.Core;

public sealed class ValidationReport
{
    public ValidationReport(IReadOnlyList<ValidationProblem> problems)
    {
        Problems = problems ?? throw new ArgumentNullException(nameof(problems));
    }

    public IReadOnlyList<ValidationProblem> Problems { get; }

    public bool IsValid => Problems.Count == 0;

    public static ValidationReport Empty { get; } = new(Array.Empty<ValidationProblem>());

    public static ValidationReport Merge(params ValidationReport[] reports)
    {
        var problems = new List<ValidationProblem>();
        foreach (var report in reports)
        {
            if (report != null)
            {
                problems.AddRange(report.Problems);
            }
        }

        return new ValidationReport(problems);
    }

    public void ThrowIfInvalid()
    {
        if (IsValid)
        {
            return;
        }

        throw new MasterValidationException(this);
    }

    public string Format()
    {
        if (IsValid)
        {
            return string.Empty;
        }

        var sb = new StringBuilder();
        sb.AppendLine($"Master validation failed with {Problems.Count} problem(s):");
        foreach (var problem in Problems)
        {
            sb.AppendLine(problem.ToString());
        }

        return sb.ToString().TrimEnd();
    }
}

public sealed class MasterValidationException : InvalidOperationException
{
    public MasterValidationException(ValidationReport report)
        : base(report.Format())
    {
        Report = report;
    }

    public ValidationReport Report { get; }
}
