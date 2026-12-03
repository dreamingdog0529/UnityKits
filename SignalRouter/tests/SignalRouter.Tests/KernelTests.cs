using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NUnit.Framework;

namespace UnityKits.SignalRouter.Tests;

[TestFixture]
public sealed class KernelTests
{
    internal static SignalKernel BuildKernel(Action<SignalKernelBuilder>? configure = null)
    {
        var builder = SignalKernel.CreateBuilder();
        builder.Configure(options => options.ApplicationName = "tests");
        builder.AddNode("title.start", node => node.AddCapability("invoke"));
        builder.AddInvokeNode("plate.1");
        builder.AddStateDocument("game.state", doc => doc.AddInt32("score").AddInt32("hp"));
        configure?.Invoke(builder);
        return builder.Build();
    }

    private static OperationResult Complete(SignalKernel kernel, OperationId id)
    {
        for (var i = 0; i < 50 && kernel.GetOperation(id) == null; i++)
            kernel.Tick();
        var result = kernel.GetOperation(id);
        Assert.That(result, Is.Not.Null);
        return result!;
    }

    [Test]
    public void SubmitAndTickCompletesWithSucceeded()
    {
        using var kernel = BuildKernel();
        kernel.Start(SideEffectExecutor.Create(_ => SideEffectResult.Succeeded()));
        var id = kernel.Submit("title.start", "invoke");
        var result = Complete(kernel, id);
        Assert.That(result.Outcome, Is.EqualTo(OutcomeKind.Succeeded));
        Assert.That(result.NodeId, Is.EqualTo("title.start"));
        Assert.That(kernel.CurrentTick, Is.GreaterThanOrEqualTo(1));
    }

    [Test]
    public void UnknownNodeIsRejectedDeterministically()
    {
        using var kernel = BuildKernel();
        kernel.Start(SideEffectExecutor.Create(_ => SideEffectResult.Succeeded()));
        var result = Complete(kernel, kernel.Submit("missing.node", "invoke"));
        Assert.That(result.Outcome, Is.EqualTo(OutcomeKind.Rejected));
        Assert.That(result.Reason, Is.Not.Null.And.Not.Empty);
    }

    [Test]
    public void UnknownCapabilityIsRejected()
    {
        using var kernel = BuildKernel();
        kernel.Start(SideEffectExecutor.Create(_ => SideEffectResult.Succeeded()));
        var result = Complete(kernel, kernel.Submit("title.start", "explode"));
        Assert.That(result.Outcome, Is.EqualTo(OutcomeKind.Rejected));
    }

    [Test]
    public void MissingRequiredArgumentIsRejected()
    {
        using var kernel = BuildKernel(builder => builder.AddNode("needs.arg", node => node.AddCapability("run", cap => cap.AddParameter("amount", StateFieldKind.Int32))));
        kernel.Start(SideEffectExecutor.Create(_ => SideEffectResult.Succeeded()));
        var result = Complete(kernel, kernel.Submit("needs.arg", "run"));
        Assert.That(result.Outcome, Is.EqualTo(OutcomeKind.Rejected));
        Assert.That(result.Reason, Does.Contain("amount"));
    }

    [Test]
    public void NotCoveredOutcomeKeepsItsReason()
    {
        using var kernel = BuildKernel();
        kernel.Start(SideEffectExecutor.Create(_ => SideEffectResult.NotCovered("No handler for this node.")));
        var result = Complete(kernel, kernel.Submit("plate.1", "invoke"));
        Assert.That(result.Outcome, Is.EqualTo(OutcomeKind.NotCovered));
        Assert.That(result.Reason, Is.EqualTo("No handler for this node."));
    }

    [Test]
    public void NotCoveredWithoutReasonThrows()
    {
        Assert.Throws<ArgumentException>(
            (System.Action)(
                () =>
                {
                    SideEffectResult.NotCovered(" ");
                }
            )
        );
        Assert.Throws<ArgumentException>(
            (System.Action)(
                () =>
                {
                    SideEffectResult.NotCovered(null!);
                }
            )
        );
    }

    [Test]
    public void ExecutorExceptionBecomesFailed()
    {
        using var kernel = BuildKernel();
        kernel.Start(SideEffectExecutor.Create(_ => throw new InvalidOperationException("broken")));
        var result = Complete(kernel, kernel.Submit("plate.1", "invoke"));
        Assert.That(result.Outcome, Is.EqualTo(OutcomeKind.Failed));
        Assert.That(result.Reason, Does.Contain("broken"));
    }

    [Test]
    public void PreconditionFailureIsRefused()
    {
        using var kernel = BuildKernel(builder => builder.AddNode("gated", node => node.AddCapability("invoke", cap => cap.RequirePrecondition(StatePredicate.GreaterThan("game.state", "score", StateValue.FromInt32(10))))));
        kernel.Start(SideEffectExecutor.Create(_ => SideEffectResult.Succeeded()));
        kernel.State.Publish("game.state", writer => writer.Set("score", 3).Set("hp", 10));
        var result = Complete(kernel, kernel.Submit("gated", "invoke"));
        Assert.That(result.Outcome, Is.EqualTo(OutcomeKind.Refused));
    }

    [Test]
    public void PostconditionFailureBecomesFailed()
    {
        using var kernel = BuildKernel(builder => builder.AddNode("checker", node => node.AddCapability("invoke", cap => cap.RequirePostcondition(StatePredicate.GreaterThan("game.state", "score", StateValue.FromInt32(10))))));
        kernel.Start(SideEffectExecutor.Create(_ => SideEffectResult.Succeeded()));
        kernel.State.Publish("game.state", writer => writer.Set("score", 3).Set("hp", 10));
        var result = Complete(kernel, kernel.Submit("checker", "invoke"));
        Assert.That(result.Outcome, Is.EqualTo(OutcomeKind.Failed));
    }

    [Test]
    public void AsyncCompletionsAreAppliedInOperationIdOrderOnTick()
    {
        var sources = new Dictionary<string, TaskCompletionSource<SideEffectResult>>();
        using var kernel = BuildKernel(builder => builder.Configure(options => options.MaxConcurrentSideEffects = 4));
        kernel.Start(
            SideEffectExecutor.Create(
                (request, _) =>
                {
                    var source = new TaskCompletionSource<SideEffectResult>();
                    sources[request.OperationId.ToString()] = source;
                    return new ValueTask<SideEffectResult>(source.Task);
                }
            )
        );
        var first = kernel.Submit("plate.1", "invoke");
        var second = kernel.Submit("plate.1", "invoke");
        kernel.Tick();
        Assert.That(kernel.GetOperation(first), Is.Null);
        sources[second.ToString()].SetResult(SideEffectResult.Succeeded());
        sources[first.ToString()].SetResult(SideEffectResult.Succeeded());
        kernel.Tick();
        var recent = kernel.GetRecentOperations();
        Assert.That(recent.Count, Is.EqualTo(2));
        Assert.That(recent[0].OperationId, Is.EqualTo(first));
        Assert.That(recent[1].OperationId, Is.EqualTo(second));
    }

    [Test]
    public void SameScenarioProducesTheSameSemanticHashes()
    {
        var hashes = new List<string>();
        for (var run = 0; run < 2; run++)
        {
            using var kernel = BuildKernel();
            kernel.Start(SideEffectExecutor.Create(_ => SideEffectResult.Succeeded(new Dictionary<string, StateValue> { ["echo"] = StateValue.FromInt32(7) })));
            kernel.State.Publish("game.state", writer => writer.Set("score", 5).Set("hp", 9));
            var result = Complete(kernel, kernel.Submit("plate.1", "invoke"));
            hashes.Add(result.SemanticHash.ToString());
        }

        Assert.That(hashes[1], Is.EqualTo(hashes[0]));
    }

    [Test]
    public void TickBeforeStartThrows()
    {
        using var kernel = BuildKernel();
        Assert.Throws<InvalidOperationException>(
            (System.Action)(
                () =>
                {
                    kernel.Tick();
                }
            )
        );
    }

    [Test]
    public void DynamicRegistrationAddsAndRemovesNodes()
    {
        using var kernel = BuildKernel();
        kernel.Start(SideEffectExecutor.Create(_ => SideEffectResult.Succeeded()));
        using (kernel.Nodes.Register(new NodeDescriptor("dynamic", new[] { new CapabilityDescriptor("invoke") })))
        {
            var inside = Complete(kernel, kernel.Submit("dynamic", "invoke"));
            Assert.That(inside.Outcome, Is.EqualTo(OutcomeKind.Succeeded));
        }

        var outside = Complete(kernel, kernel.Submit("dynamic", "invoke"));
        Assert.That(outside.Outcome, Is.EqualTo(OutcomeKind.Rejected));
    }

    [Test]
    public void OperationIdsAreMonotonic()
    {
        using var kernel = BuildKernel();
        kernel.Start(SideEffectExecutor.Create(_ => SideEffectResult.Succeeded()));
        var first = kernel.Submit("plate.1", "invoke");
        var second = kernel.Submit("plate.1", "invoke");
        Assert.That(second, Is.GreaterThan(first));
    }
}
