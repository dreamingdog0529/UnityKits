using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using UnityKits.SignalRouter.Recording;
using UnityKits.SignalRouter.Replay;

namespace UnityKits.SignalRouter.Tck
{
    public sealed class TckCaseResult
    {
        public TckCaseResult(string name, bool passed, string detail)
        {
            Name = name;
            Passed = passed;
            Detail = detail;
        }

        public string Name { get; }

        public bool Passed { get; }

        public string Detail { get; }
    }

    public sealed class TckReport
    {
        public TckReport(IReadOnlyList<TckCaseResult> cases)
        {
            Cases = cases;
            var passed = 0;
            foreach (var item in cases)
            {
                if (item.Passed)
                    passed++;
            }

            PassedCount = passed;
        }

        public IReadOnlyList<TckCaseResult> Cases { get; }

        public int PassedCount { get; }

        public int TotalCount => Cases.Count;

        public bool AllPassed => PassedCount == TotalCount;
    }

    public static class SideEffectExecutorConformanceTests
    {
        [SuppressMessage("Quality", "CA1510:Use ArgumentNullException.ThrowIfNull", Justification = "ThrowIfNull is not available on netstandard2.1, one of this project's target frameworks.")]
        public static TckReport Run(Func<ISideEffectExecutor> createExecutor)
        {
            if (createExecutor == null)
                throw new ArgumentNullException(nameof(createExecutor));
            var cases = new List<TckCaseResult> { RunCase("SynchronousCompletionIsAppliedOnTick", () => CheckOutcome(createExecutor(), OutcomeKind.Succeeded)), RunCase("NotCoveredRequiresAReason", () =>
                {
                    try
                    {
                        SideEffectResult.NotCovered(" ");
                        return "NotCovered accepted a blank reason.";
                    }
                    catch (ArgumentException)
                    {
                        return null;
                    }
                }), RunCase("ExecutorOutcomeIsPreserved", () => CheckOutcome(SideEffectExecutor.Create(_ => SideEffectResult.NotCovered("no handler")), OutcomeKind.NotCovered)), RunCase("ExecutorExceptionIsIsolatedAsFailure", () => CheckOutcome(SideEffectExecutor.Create(_ => throw new InvalidOperationException("boom")), OutcomeKind.Failed)), RunCase("AsyncCompletionIsAppliedOnALaterTick", AsyncCompletion) };
            return new TckReport(cases);
        }

        private static string? CheckOutcome(ISideEffectExecutor executor, OutcomeKind expected)
        {
            using (var kernel = BuildKernel())
            {
                kernel.Start(executor);
                var id = kernel.Submit("node", "invoke");
                for (var i = 0; i < 20 && kernel.GetOperation(id) == null; i++)
                    kernel.Tick();
                var result = kernel.GetOperation(id);
                if (result == null)
                    return "The operation never completed.";
                if (result.Outcome != expected)
                    return "Expected " + expected + " but got " + result.Outcome + ".";
                if (expected == OutcomeKind.NotCovered && string.IsNullOrWhiteSpace(result.Reason))
                    return "A NotCovered outcome carried no reason.";
                return null;
            }
        }

        private static string? AsyncCompletion()
        {
            var source = new TaskCompletionSource<SideEffectResult>();
            using (var kernel = BuildKernel())
            {
                kernel.Start(SideEffectExecutor.Create((request, _) => new ValueTask<SideEffectResult>(source.Task)));
                var id = kernel.Submit("node", "invoke");
                kernel.Tick();
                if (kernel.GetOperation(id) != null)
                    return "An incomplete async operation completed too early.";
                source.SetResult(SideEffectResult.Succeeded());
                kernel.Tick();
                var result = kernel.GetOperation(id);
                return result != null && result.Outcome == OutcomeKind.Succeeded ? null : "The async completion was not applied on the next tick.";
            }
        }

        internal static SignalKernel BuildKernel()
        {
            var builder = SignalKernel.CreateBuilder();
            builder.AddInvokeNode("node");
            builder.AddStateDocument("doc", doc => doc.AddInt32("score"));
            return builder.Build();
        }

        private static TckCaseResult RunCase(string name, Func<string?> check)
        {
            try
            {
                var detail = check();
                return new TckCaseResult(name, detail == null, detail ?? "ok");
            }
            catch (Exception exception)
            {
                return new TckCaseResult(name, false, exception.GetType().Name + ": " + exception.Message);
            }
        }
    }

    public static class ReplayConformanceTests
    {
        public static TckReport Run()
        {
            var cases = new List<TckCaseResult>();
            cases.Add(RunCase("RecordAndReplayMatch", () =>
                {
                    using (var stream = new MemoryStream())
                    {
                        RecordScenario(stream);
                        stream.Position = 0;
                        var result = new ReplayRunner().Run(stream, () => SideEffectExecutorConformanceTests.BuildKernel());
                        return result.IsMatch ? null : "Verdict was " + result.Verdict + ".";
                    }
                }));
            cases.Add(RunCase("TamperedRecordingIsCorrupted", () =>
                {
                    using (var stream = new MemoryStream())
                    {
                        RecordScenario(stream);
                        var bytes = stream.ToArray();
                        bytes[bytes.Length / 2] = (byte)(bytes[bytes.Length / 2] == 'a' ? 'b' : 'a');
                        using (var tampered = new MemoryStream(bytes))
                        {
                            var result = new ReplayRunner().Run(tampered, () => SideEffectExecutorConformanceTests.BuildKernel());
                            return result.Verdict == ReplayVerdict.CorruptedRecording || result.Verdict == ReplayVerdict.Mismatch ? null : "Verdict was " + result.Verdict + ".";
                        }
                    }
                }));
            return new TckReport(cases);
        }

        private static void RecordScenario(Stream stream)
        {
            using (var kernel = SideEffectExecutorConformanceTests.BuildKernel())
            {
                kernel.Start(SideEffectExecutor.Create(_ => SideEffectResult.Succeeded()));
                using (kernel.StartRecording(stream, null, true))
                {
                    kernel.State.Publish("doc", writer => writer.Set("score", 3));
                    var id = kernel.Submit("node", "invoke");
                    for (var i = 0; i < 20 && kernel.GetOperation(id) == null; i++)
                        kernel.Tick();
                }
            }
        }

        private static TckCaseResult RunCase(string name, Func<string?> check)
        {
            try
            {
                var detail = check();
                return new TckCaseResult(name, detail == null, detail ?? "ok");
            }
            catch (Exception exception)
            {
                return new TckCaseResult(name, false, exception.GetType().Name + ": " + exception.Message);
            }
        }
    }
}
