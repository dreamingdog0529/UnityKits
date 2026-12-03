using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.Tests
{
    public sealed class KernelLoggerTests
    {
        [Test]
        public void CodecFailureWithoutALoggerStillReachesTheTerminal()
        {
            var fixture = new KernelFixture(codec: new ThrowingCodec());
            fixture.Submit("r1");
            fixture.AdvanceUntilIdle();
            fixture.Executor.CompleteLast(SideEffectResolution.Succeeded(new CompletionEvidence(KernelFixture._applied, CompletionEvidenceKind.Applied, default)));
            fixture.AdvanceUntilIdle();

            Assert.That(fixture.Query("r1"), Is.EqualTo(QueryAnswer.Terminal(InteractionOutcome.Succeeded)));
        }

        [Test]
        public void CodecFailureIsReportedToTheConstructorSuppliedLogger()
        {
            var logger = new CaptureLogger();
            var fixture = new KernelFixture(codec: new ThrowingCodec(), logger: logger);
            fixture.Submit("r1");
            fixture.AdvanceUntilIdle();
            fixture.Executor.CompleteLast(SideEffectResolution.Succeeded(new CompletionEvidence(KernelFixture._applied, CompletionEvidenceKind.Applied, default)));
            fixture.AdvanceUntilIdle();

            Assert.That(logger.Exceptions, Has.Some.TypeOf<InvalidOperationException>());
        }

        private sealed class ThrowingCodec : IDeterministicStateCodec
        {
            public CanonicalStateResult Encode(ObservationMaterialization materialization) => throw new InvalidOperationException("codec exploded");
        }

        private sealed class CaptureLogger : ILogger<KernelRuntime>
        {
            public readonly List<Exception> Exceptions = new List<Exception>();

            public IDisposable BeginScope<TState>(TState state)
                where TState : notnull => NullScope.Instance;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                if (exception != null)
                {
                    Exceptions.Add(exception);
                }
            }

            private sealed class NullScope : IDisposable
            {
                public static readonly NullScope Instance = new NullScope();

                public void Dispose() { }
            }
        }
    }
}
