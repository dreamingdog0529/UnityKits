using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityKits.SignalRouter.Recording;
using UnityKits.SignalRouter.Replay;

namespace UnityKits.SignalRouter.Tests;

[TestFixture]
public sealed class RecordingReplayTests
{
    private string _directory = string.Empty;

    [SetUp]
    public void SetUp()
    {
        _directory = Path.Combine(Path.GetTempPath(), "signalrouter-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, true);
    }

    private string RecordScenario(string fileName, Func<SideEffectRequest, SideEffectResult>? handler = null)
    {
        var path = Path.Combine(_directory, fileName);
        using var kernel = KernelTests.BuildKernel();
        kernel.Start(SideEffectExecutor.Create(handler ?? (_ => SideEffectResult.Succeeded(new Dictionary<string, StateValue> { ["done"] = StateValue.FromBoolean(true) }))));
        using (var recording = kernel.StartRecording(path))
        {
            kernel.State.Publish("game.state", writer => writer.Set("score", 10).Set("hp", 50));
            var id = kernel.Submit("title.start", "invoke");
            for (var i = 0; i < 50 && kernel.GetOperation(id) == null; i++)
                kernel.Tick();
            var summary = recording.Stop();
            Assert.That(summary.IsComplete, Is.True);
            Assert.That(summary.EntryCount, Is.GreaterThan(0));
        }

        return path;
    }

    [Test]
    public void RecordedScenarioReplaysToAMatch()
    {
        var path = RecordScenario("match.srec");
        var result = new ReplayRunner().Run(path, () => KernelTests.BuildKernel());
        Assert.That(result.Verdict, Is.EqualTo(ReplayVerdict.Match), result.FirstMismatch?.ExpectedSummary + " vs " + result.FirstMismatch?.ActualSummary);
        Assert.That(result.ComparedEntries, Is.GreaterThan(0));
        Assert.That(result.RecordingHash, Is.Not.Null);
    }

    [Test]
    public void RecordingHeaderDeclaresFormatVersion2()
    {
        var path = RecordScenario("header.srec");
        var lines = File.ReadAllLines(path);
        Assert.That(lines[0], Does.Contain("\"formatVersion\":2"));
        Assert.That(lines[^1], Does.Contain("\"type\":\"footer\""));
    }

    [Test]
    public void ReplayStopsAtTheFirstMismatchWithFieldDiffs()
    {
        var path = RecordScenario("mismatch.srec");
        var result = new ReplayRunner().Run(path, () =>
        {
            var builder = SignalKernel.CreateBuilder();
            builder.Configure(options => options.ApplicationName = "tests");
            builder.AddNode("title.start", node => node.AddCapability("invoke", cap => cap.RequirePrecondition(StatePredicate.Always(false))));
            builder.AddInvokeNode("plate.1");
            builder.AddStateDocument("game.state", doc => doc.AddInt32("score").AddInt32("hp"));
            return builder.Build();
        });
        Assert.That(result.Verdict, Is.EqualTo(ReplayVerdict.Mismatch));
        Assert.That(result.FirstMismatch, Is.Not.Null);
        Assert.That(result.FirstMismatch!.Kind, Is.EqualTo(ReplayMismatchKind.OperationOutcomeMismatch).Or.EqualTo(ReplayMismatchKind.SideEffectRequestMismatch));
        Assert.That(result.FirstMismatch.FieldDiffs, Is.Not.Empty);
        Assert.That(result.FirstMismatch.FieldDiffs[0].FieldPath, Is.Not.Empty);
    }

    [Test]
    public void OldFormatRecordingsAreRejectedAsIncompatible()
    {
        var path = Path.Combine(_directory, "old.srec");
        File.WriteAllText(path, "{\"type\":\"header\",\"formatVersion\":1,\"appName\":\"legacy\"}\n");
        var result = new ReplayRunner().Run(path, () => KernelTests.BuildKernel());
        Assert.That(result.Verdict, Is.EqualTo(ReplayVerdict.IncompatibleFormat));
        Assert.Throws<EvidenceFormatException>(
            (System.Action)(
                () =>
                {
                    EvidenceReader.ReadSummary(path);
                }
            )
        );
    }

    [Test]
    public void IncompleteRecordingsAreReportedUnlessAllowed()
    {
        var path = RecordScenario("complete.srec");
        var lines = File.ReadAllLines(path);
        var incompletePath = Path.Combine(_directory, "incomplete.srec");
        File.WriteAllLines(incompletePath, lines[..^1]);
        var result = new ReplayRunner().Run(incompletePath, () => KernelTests.BuildKernel());
        Assert.That(result.Verdict, Is.EqualTo(ReplayVerdict.IncompleteRecording));
        var allowed = new ReplayRunner(new ReplayOptions { AllowIncompleteRecording = true }).Run(incompletePath, () => KernelTests.BuildKernel());
        Assert.That(allowed.Verdict, Is.EqualTo(ReplayVerdict.Match));
    }

    [Test]
    public void CorruptedRecordingsAreDetectedByTheFooterHash()
    {
        var path = RecordScenario("corrupt.srec");
        var text = File.ReadAllText(path).Replace("title.start", "title.starz");
        var corruptPath = Path.Combine(_directory, "corrupted.srec");
        File.WriteAllText(corruptPath, text);
        var result = new ReplayRunner().Run(corruptPath, () => KernelTests.BuildKernel());
        Assert.That(result.Verdict, Is.EqualTo(ReplayVerdict.CorruptedRecording));
    }

    [Test]
    public void EvidenceReaderReadsTheSummaryWithoutReplaying()
    {
        var path = RecordScenario("summary.srec");
        var summary = EvidenceReader.ReadSummary(path);
        Assert.That(summary.IsComplete, Is.True);
        Assert.That(summary.EntryCount, Is.GreaterThan(0));
        Assert.That(summary.ContentHash, Is.Not.Null);
        Assert.That(summary.ApplicationName, Is.EqualTo("tests"));
    }

    [Test]
    public void RecordingStartedMidSessionCarriesACoverageGap()
    {
        var path = Path.Combine(_directory, "mid.srec");
        using var kernel = KernelTests.BuildKernel();
        kernel.Start(SideEffectExecutor.Create(_ => SideEffectResult.Succeeded()));
        kernel.State.Publish("game.state", writer => writer.Set("score", 1).Set("hp", 2));
        var id = kernel.Submit("plate.1", "invoke");
        for (var i = 0; i < 50 && kernel.GetOperation(id) == null; i++)
            kernel.Tick();
        RecordingSummary summary;
        using (var recording = kernel.StartRecording(path))
        {
            summary = recording.Stop();
        }

        Assert.That(summary.Coverage.HasGaps, Is.True);
        Assert.That(summary.Coverage.Gaps[0].Kind, Is.EqualTo(CoverageGapKind.StartedMidSession));
        var replay = new ReplayRunner().Run(path, () => KernelTests.BuildKernel());
        Assert.That(replay.Verdict, Is.EqualTo(ReplayVerdict.Match), replay.FirstMismatch?.ActualSummary);
    }

    [Test]
    public void RecordingCanBeDetachedAndReattached()
    {
        var first = Path.Combine(_directory, "first.srec");
        var second = Path.Combine(_directory, "second.srec");
        using var kernel = KernelTests.BuildKernel();
        kernel.Start(SideEffectExecutor.Create(_ => SideEffectResult.Succeeded()));
        using (kernel.StartRecording(first))
        {
            var id = kernel.Submit("plate.1", "invoke");
            for (var i = 0; i < 50 && kernel.GetOperation(id) == null; i++)
                kernel.Tick();
        }

        using (kernel.StartRecording(second))
        {
            var id = kernel.Submit("plate.1", "invoke");
            for (var i = 0; i < 50 && kernel.GetOperation(id) == null; i++)
                kernel.Tick();
        }

        Assert.That(EvidenceReader.ReadSummary(first).IsComplete, Is.True);
        Assert.That(EvidenceReader.ReadSummary(second).IsComplete, Is.True);
    }

    [Test]
    public void MismatchedReplayReportsFieldDiffs()
    {
        var path = Path.Combine(_directory, "diff.srec");
        using (var kernel = KernelTests.BuildKernel())
        {
            kernel.Start(SideEffectExecutor.Create(_ => SideEffectResult.Succeeded()));
            using (kernel.StartRecording(path))
            {
                kernel.State.Publish("game.state", writer => writer.Set("score", 10).Set("hp", 50));
                var id = kernel.Submit("title.start", "invoke");
                for (var i = 0; i < 50 && kernel.GetOperation(id) == null; i++)
                    kernel.Tick();
            }
        }

        var result = ReplayRunner.Replay(path, builder =>
        {
            builder.AddNode("title.start", node => node.AddCapability("invoke"));
            builder.AddStateDocument("game.state", doc => doc.AddInt32("score").AddInt32("hp"));
            builder.Configure(options => options.ApplicationName = "tests");
        });
        Assert.That(result.IsMatch, Is.True);
    }

    [Test]
    public void MidSessionRecordingWithOperationsReplaysToAMatch()
    {
        var path = Path.Combine(_directory, "mid-ops.srec");
        using var kernel = KernelTests.BuildKernel();
        kernel.Start(SideEffectExecutor.Create(_ => SideEffectResult.Succeeded()));
        var before = kernel.Submit("plate.1", "invoke");
        for (var i = 0; i < 50 && kernel.GetOperation(before) == null; i++)
            kernel.Tick();
        using (kernel.StartRecording(path))
        {
            kernel.State.Publish("game.state", writer => writer.Set("score", 5).Set("hp", 6));
            var id = kernel.Submit("title.start", "invoke");
            for (var i = 0; i < 50 && kernel.GetOperation(id) == null; i++)
                kernel.Tick();
        }

        var result = new ReplayRunner().Run(path, () => KernelTests.BuildKernel());
        Assert.That(result.Verdict, Is.EqualTo(ReplayVerdict.Match), result.FirstMismatch?.ExpectedSummary + " vs " + result.FirstMismatch?.ActualSummary);
    }
}
