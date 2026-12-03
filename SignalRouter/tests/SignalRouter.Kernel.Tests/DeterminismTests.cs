using System.Collections.Generic;
using NUnit.Framework;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.Tests;

public sealed class DeterminismTests
{
    private static (List<string> Answers, List<string> Trace) RunScript()
    {
        var fixture = new KernelFixture();
        var answers = new List<string>();

        var first = fixture.Submit("r1");
        var hidden = fixture.Submit("g1", targetKey: "secret");
        fixture.AdvanceUntilIdle();
        fixture.Executor.CompleteLast(SideEffectResolution.Succeeded(new CompletionEvidence(KernelFixture._applied, CompletionEvidenceKind.Applied, default)));
        fixture.PublishInventory(3);
        var second = fixture.Submit("r2");
        fixture.AdvanceUntilIdle();
        fixture.Executor.CompleteLast(SideEffectResolution.Faulted(new OutcomeReason("AppFault")));
        fixture.AdvanceUntilIdle();

        foreach (var observer in new[] { first, hidden, second })
        {
            foreach (var accepted in observer.Accepted)
            {
                answers.Add("accepted:" + accepted);
            }

            foreach (var rejection in observer.Rejected)
            {
                answers.Add("rejected:" + rejection.Request + ":" + rejection.Reason);
            }
        }

        answers.Add("q1:" + fixture.Query("r1"));
        answers.Add("q2:" + fixture.Query("r2"));
        return (answers, fixture.TraceKinds());
    }

    [Test]
    public void TheSameScriptProducesIdenticalAnswersAndEventSequences()
    {
        var firstRun = RunScript();
        var secondRun = RunScript();

        Assert.That(secondRun.Answers, Is.EqualTo(firstRun.Answers));
        Assert.That(secondRun.Trace, Is.EqualTo(firstRun.Trace));
    }
}
