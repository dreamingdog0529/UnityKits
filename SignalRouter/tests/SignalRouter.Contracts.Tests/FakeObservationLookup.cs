using System.Collections.Generic;

namespace SignalRouter.Contracts.Tests;

internal sealed class FakeObservationLookup : IObservationLookup
{
    private readonly Dictionary<FieldPath, FieldLookup> _fields = new();
    private readonly Dictionary<FieldPath, CollectionCountLookup> _collections = new();

    internal FakeObservationLookup()
    {
        Basis = new ObservationBasis(
            TestData.Incarnation,
            new SourceRevision(7),
            TestData.RecordView,
            new SecurityDomainId("record"),
            "root"
        );
    }

    public ObservationBasis Basis { get; }

    internal FakeObservationLookup With(string path, FieldLookup answer)
    {
        _fields[new FieldPath(path)] = answer;
        return this;
    }

    internal FakeObservationLookup WithValue(string path, FieldValue value) =>
        With(path, FieldLookup.Present(value));

    internal FakeObservationLookup WithCollection(string path, CollectionCountLookup answer)
    {
        _collections[new FieldPath(path)] = answer;
        return this;
    }

    public FieldLookup Lookup(FieldPath path) =>
        _fields.TryGetValue(path, out var answer) ? answer : FieldLookup.Absent;

    public CollectionCountLookup CountCollection(FieldPath path) =>
        _collections.TryGetValue(path, out var answer) ? answer : CollectionCountLookup.Absent;
}
