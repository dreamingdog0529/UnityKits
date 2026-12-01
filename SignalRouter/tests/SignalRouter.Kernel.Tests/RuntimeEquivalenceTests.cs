using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SignalRouter.AdapterSdk;
using SignalRouter.Contracts;

namespace SignalRouter.Kernel.Tests;

public sealed class RuntimeEquivalenceTests
{
    private static readonly ViewContractRef _agentView = new(
        new ViewContractId("agent-standard"),
        new ContractVersion(1, 0)
    );

    private sealed class RecordingRegistrationObserver : IRegistrationObserver
    {
        internal List<RegistrationReceipt> Receipts { get; } = new();

        public void OnCompleted(RegistrationReceipt receipt) => Receipts.Add(receipt);
    }

    private sealed class World
    {
        internal ManualClock Clock { get; } = new();

        internal ScriptedExecutor Executor { get; } = new();

        internal KernelRuntime Runtime { get; }

        private long _logicalNow = 100;

        private readonly ExposurePolicy _visibleToAll = new(
            ValueArray<SecurityDomainId>.From(
                new[]
                {
                    KernelFixture._agentDomain,
                    KernelFixture._humanDomain,
                    KernelFixture._recordDomain,
                }
            )
        );

        internal World(bool reversedBootstrap, bool churn)
        {
            var options = new KernelOptions(
                Clock,
                new byte[] { 1, 2, 3, 4 },
                ValueArray<PrincipalDomainBinding>.From(
                    new[]
                    {
                        new PrincipalDomainBinding(
                            Principal.WellKnownKinds.AgentSession,
                            KernelFixture._agentDomain
                        ),
                        new PrincipalDomainBinding(
                            Principal.WellKnownKinds.LocalUser,
                            KernelFixture._humanDomain
                        ),
                        new PrincipalDomainBinding(
                            Principal.WellKnownKinds.TestHarness,
                            KernelFixture._recordDomain
                        ),
                    }
                ),
                KernelFixture._recordDomain,
                // TestCanonicalStateCodec ではなく、本物のコーデックを使います。ADR 0012 では時間の脚を
                // ペイロードの外に置くので、出し入れで進んだリビジョンでも、見える状態が変わらなければ
                // 同じ ContentId にアドレスし直されます。ここで固定したいのは、まさにその性質です。
                // （FNV のテスト用ダブルは、リビジョンをペイロードに描いてしまうので、ずれてしまいます。）
                //
                canonicalStateCodec: new SignalRouter.Codec.CanonicalState.CanonicalStateCodec()
            );
            Runtime = new KernelRuntime(new RuntimeIncarnationId("incarnation-1"), options);

            // 能力の契約はいつも最初に登録されます（ノードがそれを宣言するからです）。
            // 並べ替えるのは、ノードとソースとビューの組です。
            Runtime.Bootstrap.RegisterCapabilityContract(
                new CapabilityContractDescriptor(
                    KernelFixture._invoke,
                    ArgumentSchema.Empty,
                    precondition: null,
                    KernelFixture._applied,
                    postcondition: null
                )
            );

            var steps = new Action[]
            {
                () =>
                    Runtime.Bootstrap.RegisterNode(
                        new NodeRegistration(
                            new AuthorKey("save"),
                            NodeRole.Button,
                            parent: null,
                            ValueArray<NodeAttribute>.From(
                                new[]
                                {
                                    new NodeAttribute(
                                        "label",
                                        FieldValue.Of("Save"),
                                        Sensitivity.Standard
                                    ),
                                }
                            ),
                            ValueArray<CapabilityDeclaration>.From(
                                new[]
                                {
                                    new CapabilityDeclaration(
                                        KernelFixture._invoke,
                                        initiallyAvailable: true
                                    ),
                                }
                            ),
                            _visibleToAll
                        )
                    ),
                () =>
                    Runtime.Bootstrap.RegisterNode(
                        new NodeRegistration(
                            new AuthorKey("secret"),
                            NodeRole.Button,
                            parent: null,
                            ValueArray<NodeAttribute>.Empty,
                            ValueArray<CapabilityDeclaration>.From(
                                new[]
                                {
                                    new CapabilityDeclaration(
                                        KernelFixture._invoke,
                                        initiallyAvailable: true
                                    ),
                                }
                            ),
                            ExposurePolicy.Hidden
                        )
                    ),
                () =>
                    Runtime.Bootstrap.RegisterStateSource(
                        new StateSourceRegistration(
                            new StateSourceKey("inventory"),
                            new StateSourceContractDescriptor(
                                new StateSourceContractRef(
                                    new StateSourceContractId("inventory"),
                                    new ContractVersion(1, 0)
                                ),
                                ValueArray<SourceFieldSchema>.From(
                                    new[]
                                    {
                                        new SourceFieldSchema(
                                            "count",
                                            FieldType.Integer,
                                            Sensitivity.Standard
                                        ),
                                        new SourceFieldSchema(
                                            "secret",
                                            FieldType.String,
                                            Sensitivity.Sensitive
                                        ),
                                    }
                                ),
                                agentVisible: true,
                                recordVisible: true,
                                maxDocumentBytes: 4096
                            ),
                            StateSourceClass.RevisionBound
                        )
                    ),
                () =>
                    Runtime.Bootstrap.RegisterViewContract(
                        new ViewContractDescriptor(
                            _agentView,
                            ViewFamily.Agent,
                            "root",
                            maxNodes: 256,
                            maxFieldBytes: 4096,
                            includeKeylessNodes: false
                        )
                    ),
            };
            if (reversedBootstrap)
            {
                Array.Reverse(steps);
            }

            foreach (var step in steps)
            {
                step();
            }

            Runtime.Start(Executor);

            if (churn)
            {
                // 登録してから登録解除するダミーを使うケースです。内部のハンドル番号やスロットの
                // 再利用は、きれいなランタイムとはずれてきますが、持ち運べる出力は
                // ずれてはいけません。
                var observer = new RecordingRegistrationObserver();
                for (var i = 0; i < 3; i++)
                {
                    Runtime.Registry.Register(
                        new NodeRegistration(
                            new AuthorKey("churn-" + i),
                            NodeRole.Button,
                            parent: null,
                            ValueArray<NodeAttribute>.Empty,
                            ValueArray<CapabilityDeclaration>.Empty,
                            _visibleToAll
                        ),
                        observer
                    );
                }

                PumpUntilIdle();
                Assert.That(observer.Receipts.Count, Is.EqualTo(3));
                foreach (var receipt in observer.Receipts)
                {
                    Assert.That(receipt.Succeeded, Is.True);
                    Runtime.Registry.Unregister(receipt.Node!.Value, null);
                }

                PumpUntilIdle();
            }

            // どちらの世界でも、開始後の同じノードを最後に登録します。出し入れした世界では、
            // 登録解除したダミーが空けた再利用スロットに入り、きれいな世界では新しいスロットに
            // 入ります。本物のスロット再利用ですが、見える世界はどちらも同じです。
            //
            var lateObserver = new RecordingRegistrationObserver();
            Runtime.Registry.Register(
                new NodeRegistration(
                    new AuthorKey("late"),
                    NodeRole.Button,
                    parent: null,
                    ValueArray<NodeAttribute>.From(
                        new[]
                        {
                            new NodeAttribute(
                                "marker",
                                FieldValue.Of("fresh"),
                                Sensitivity.Standard
                            ),
                        }
                    ),
                    ValueArray<CapabilityDeclaration>.Empty,
                    _visibleToAll
                ),
                lateObserver
            );
            PumpUntilIdle();
            Assert.That(lateObserver.Receipts.Single().Succeeded, Is.True);
        }

        internal void PumpUntilIdle(int maxPumps = 16)
        {
            for (var i = 0; i < maxPumps; i++)
            {
                var report = Runtime.Pump(
                    new PumpBudget(
                        maxTurns: 64,
                        deadline: long.MaxValue,
                        new LogicalTime(_logicalNow),
                        FramePhase.Update
                    )
                );
                if (!report.WorkRemaining)
                {
                    return;
                }
            }

            throw new InvalidOperationException("The kernel did not become idle.");
        }

        internal void RunStandardEpisode()
        {
            var answer = Runtime.Ingress.PublishSourceDocument(
                new SourcePublication(
                    new StateSourceKey("inventory"),
                    new SourceDocument(
                        ValueArray<NamedField>.From(
                            new[] { new NamedField("count", FieldValue.Of(3L)) }
                        )
                    ),
                    EventCausation.None
                )
            );
            Assert.That(answer, Is.EqualTo(PublicationAnswer.Accepted));
            PumpUntilIdle();

            // 拒否されたエフェクトは、決定的な、エフェクトなしのターミナルになります。
            // 完了の段取りはなく、どのランタイムでも同じです。
            Executor.Behavior = ScriptedExecutor.Mode.Refuse;
            Runtime.Ingress.Submit(
                new IntentSubmission(
                    new RequestId("r1"),
                    KernelFixture._invoke,
                    TargetReference.ForKey(new AuthorKey("save")),
                    InvocationPayload.Empty,
                    new IdentityEnvelope(
                        KernelFixture._agent,
                        IngressPath.InProcessApi,
                        Provenance.Automation,
                        Causality.Root()
                    ),
                    new RecordingObserver()
                )
            );
            PumpUntilIdle();
        }

        internal PinnedSnapshot Pin()
        {
            var observer = new RecordingSnapshotObserver();
            Runtime.Control.RequestSnapshot(_agentView, KernelFixture._agent, "root", observer);
            PumpUntilIdle();
            Assert.That(observer.Refused, Is.Empty, "expected a pinned answer");
            return observer.Pinned.Single().Snapshot;
        }

        internal List<string> TraceRendering()
        {
            var events = new List<string>();
            foreach (var semanticEvent in Runtime.Trace.Snapshot())
            {
                events.Add(
                    string.Join(
                        "|",
                        semanticEvent.Kind.Value,
                        semanticEvent.Incarnation.Value,
                        semanticEvent.Causation.ToString(),
                        semanticEvent.Request?.Value ?? "-",
                        semanticEvent.Operation?.Value ?? "-",
                        semanticEvent.Order?.ToString() ?? "-",
                        semanticEvent.Revision?.Value.ToString(
                            System.Globalization.CultureInfo.InvariantCulture
                        ) ?? "-",
                        semanticEvent.DetailCode ?? "-"
                    )
                );
            }

            return events;
        }
    }

    [Test]
    public void BootstrapOrderNeverLeaksIntoPortableOutput()
    {
        var forward = new World(reversedBootstrap: false, churn: false);
        var reversed = new World(reversedBootstrap: true, churn: false);
        forward.RunStandardEpisode();
        reversed.RunStandardEpisode();

        Assert.That(
            reversed.Runtime.Queries.Query(new RequestId("r1"), KernelFixture._agent),
            Is.EqualTo(forward.Runtime.Queries.Query(new RequestId("r1"), KernelFixture._agent)),
            "query answers are portable"
        );
        Assert.That(
            reversed.TraceRendering(),
            Is.EqualTo(forward.TraceRendering()),
            "the full trace event sequence is portable"
        );

        var forwardPin = forward.Pin();
        var reversedPin = reversed.Pin();
        Assert.That(forwardPin.Snapshot.IsAddressed, Is.True);
        Assert.That(
            reversedPin.Snapshot.ContentId,
            Is.EqualTo(forwardPin.Snapshot.ContentId),
            "the snapshot ContentId is a function of visible state, not registration order"
        );
        Assert.That(
            reversedPin.Materialization.Nodes.Select(node => node.Key.Value).ToArray(),
            Is.EqualTo(forwardPin.Materialization.Nodes.Select(node => node.Key.Value).ToArray())
        );
    }

    [Test]
    public void HandleChurnAndSlotReuseNeverLeakIntoPortableOutput()
    {
        var pristine = new World(reversedBootstrap: false, churn: false);
        var churned = new World(reversedBootstrap: false, churn: true);
        pristine.RunStandardEpisode();
        churned.RunStandardEpisode();

        Assert.That(
            churned.Runtime.Queries.Query(new RequestId("r1"), KernelFixture._agent),
            Is.EqualTo(pristine.Runtime.Queries.Query(new RequestId("r1"), KernelFixture._agent))
        );

        var pristinePin = pristine.Pin();
        var churnedPin = churned.Pin();
        Assert.That(
            churnedPin.Snapshot.ContentId,
            Is.EqualTo(pristinePin.Snapshot.ContentId),
            "unregistered churn nodes leave no residue in the snapshot"
        );
        Assert.That(
            churnedPin.Lookup.Lookup(new FieldPath("nodes/save/attributes/label")),
            Is.EqualTo(FieldLookup.Present(FieldValue.Of("Save")))
        );
        Assert.That(
            churnedPin.Lookup.Lookup(new FieldPath("nodes/churn-0/attributes/label")),
            Is.EqualTo(FieldLookup.OutOfScope),
            "an unregistered node answers exactly like one that never existed"
        );
        Assert.That(
            churnedPin.Lookup.Lookup(new FieldPath("nodes/late/attributes/marker")),
            Is.EqualTo(FieldLookup.Present(FieldValue.Of("fresh"))),
            "the node in the recycled slot serves its own record, not a stale one"
        );
    }

    [Test]
    public void RepeatedReadsAtOneRevisionAreIdentical()
    {
        var world = new World(reversedBootstrap: false, churn: false);
        world.RunStandardEpisode();

        var first = world.Pin();
        var second = world.Pin();
        Assert.That(
            second.Snapshot.ContentId,
            Is.EqualTo(first.Snapshot.ContentId),
            "materialization at one revision is deterministic"
        );
        Assert.That(second.Snapshot.Basis.Revision, Is.EqualTo(first.Snapshot.Basis.Revision));
        foreach (
            var path in new[]
            {
                "nodes/save/attributes/label",
                "nodes/save",
                "sources/inventory/count",
                "nodes/secret/attributes/label",
            }
        )
        {
            Assert.That(
                second.Lookup.Lookup(new FieldPath(path)),
                Is.EqualTo(first.Lookup.Lookup(new FieldPath(path))),
                $"lookup at '{path}' must answer identically at one revision"
            );
        }
    }

    [Test]
    public void AHiddenNodeAnswersExactlyLikeAnUnregisteredOne()
    {
        // ルックアップの層での存在の隠し方です（guarantees.md §3.5）。登録はされているけれど
        // 隠れている `secret` ノードと、登録されたことのないノードは、エージェントの領域から
        // 見て区別がつかないことが大事です。
        var world = new World(reversedBootstrap: false, churn: false);
        world.RunStandardEpisode();
        var pin = world.Pin();

        var hidden = pin.Lookup.Lookup(new FieldPath("nodes/secret/attributes/label"));
        var unregistered = pin.Lookup.Lookup(new FieldPath("nodes/never-existed/attributes/label"));
        Assert.That(hidden, Is.EqualTo(unregistered));
        Assert.That(hidden, Is.EqualTo(FieldLookup.OutOfScope));

        var hiddenCount = pin.Lookup.CountCollection(new FieldPath("nodes/secret"));
        var unregisteredCount = pin.Lookup.CountCollection(new FieldPath("nodes/never-existed"));
        Assert.That(hiddenCount, Is.EqualTo(unregisteredCount));
    }
}
