using System;
using System.Collections.Generic;
using NUnit.Framework;
using SignalRouter.Contracts;

namespace SignalRouter.Contracts.Tests;

public sealed class ValueArrayCharacterizationTests
{
    private static readonly int[] _source9 = new[] { 7, 8, 9 };
    private static readonly int[] _source8 = new[] { 5, 4 };
    private static readonly string[] _source7 = new[] { "x", "y" };
    private static readonly string[] _source6 = new[] { "b", "a" };
    private static readonly string[] _source5 = new[] { "a", "b" };
    private static readonly int[] _source4 = new[] { 1, 2 };
    private static readonly int[] _source3 = new[] { 3, 2, 1 };
    private static readonly int[] _source2 = new[] { 1, 2, 3 };
    private static readonly int[] _source = new[] { 3, 1, 2 };

    [Test]
    public void FromDefensivelyCopiesTheSource()
    {
        var source = new[] { "a", "b", "c" };
        var list = ValueArray<string>.From(source);

        source[1] = "mutated";

        Assert.That(list[1], Is.EqualTo("b"), "later mutation of the source never shows through");
        Assert.That(list.Count, Is.EqualTo(3));
    }

    [Test]
    public void FromRejectsNullSourceAndNullElements()
    {
        AssertEx.Throws<ArgumentNullException>(() => ValueArray<string>.From(null!));
        AssertEx.Throws<ArgumentException>(() =>
            ValueArray<string>.From(new[] { "a", null!, "c" })
        );
    }

    [Test]
    public void DefaultIsTheEmptyList()
    {
        // ADR 0013 のとおり、default == Empty です。「ないことと空であること」は、それを囲む型
        // （nullable）で表します。区別された既定値では表しません。
        ValueArray<string> uninitialized = default;

        Assert.That(uninitialized.Count, Is.EqualTo(0));
        Assert.That(uninitialized, Is.EqualTo(ValueArray<string>.Empty));
        Assert.That(uninitialized.AsSpan().Length, Is.EqualTo(0));
        Assert.That(ValueArray<string>.From(Array.Empty<string>()), Is.EqualTo(uninitialized));

        var enumerated = 0;
        foreach (var _ in uninitialized)
        {
            enumerated++;
        }

        Assert.That(enumerated, Is.EqualTo(0), "default enumerates nothing");
    }

    [Test]
    public void EnumerationPreservesInsertionOrder()
    {
        var list = ValueArray<int>.From(_source);
        var seen = new List<int>();
        foreach (var item in list)
        {
            seen.Add(item);
        }

        Assert.That(
            seen,
            Is.EqualTo(_source),
            "the list never reorders; sorting is the caller's job"
        );
    }

    [Test]
    public void EqualityIsElementWiseAndOrderSensitive()
    {
        var left = ValueArray<int>.From(_source2);
        var sameElements = ValueArray<int>.From(_source2);
        var reordered = ValueArray<int>.From(_source3);
        var shorter = ValueArray<int>.From(_source4);

        Assert.That(left.Equals(sameElements), Is.True);
        Assert.That(left == sameElements, Is.True);
        Assert.That(left.Equals(reordered), Is.False, "order participates in equality");
        Assert.That(left.Equals(shorter), Is.False);
        Assert.That(left.Equals(default(ValueArray<int>)), Is.False);
        Assert.That(left.GetHashCode(), Is.EqualTo(sameElements.GetHashCode()));
    }

    [Test]
    public void ValueTypeElementsCompareByValueEquality()
    {
        var left = ValueArray<SourceRevision>.From(
            new[] { new SourceRevision(1), new SourceRevision(2) }
        );
        var right = ValueArray<SourceRevision>.From(
            new[] { new SourceRevision(1), new SourceRevision(2) }
        );

        Assert.That(left.Equals(right), Is.True);
        Assert.That(left.GetHashCode(), Is.EqualTo(right.GetHashCode()));
    }

    [Test]
    public void WorksAsADictionaryKey()
    {
        var index = new Dictionary<ValueArray<string>, int>
        {
            [ValueArray<string>.From(_source5)] = 1,
        };

        Assert.That(index[ValueArray<string>.From(_source5)], Is.EqualTo(1));
        Assert.That(index.ContainsKey(ValueArray<string>.From(_source6)), Is.False);
    }

    [Test]
    public void IndexerAnswersByPositionAndThrowsOutOfRange()
    {
        var list = ValueArray<string>.From(_source7);

        Assert.That(list[0], Is.EqualTo("x"));
        Assert.That(list[1], Is.EqualTo("y"));
        AssertEx.Throws<ArgumentOutOfRangeException>(() => _ = list[2]);
        AssertEx.Throws<ArgumentOutOfRangeException>(() => _ = list[-1]);
        AssertEx.Throws<ArgumentOutOfRangeException>(() => _ = default(ValueArray<string>)[0]);
    }

    [Test]
    public void ImplementsIReadOnlyListWithTheSameOrder()
    {
        // このテストは IReadOnlyList<T> としての振る舞いを見るため、意図的に
        // インターフェース型で受ける（CA1859 はここでは対象外とする）
#pragma warning disable CA1859
        IReadOnlyList<int> list = ValueArray<int>.From(_source8);
#pragma warning restore CA1859
        Assert.That(list.Count, Is.EqualTo(2));
        Assert.That(list[0], Is.EqualTo(5));
        Assert.That(list[1], Is.EqualTo(4));
    }

    [Test]
    public void AsSpanExposesTheElementsWithoutExposingTheStorage()
    {
        var list = ValueArray<int>.From(_source9);
        var span = list.AsSpan();

        Assert.That(span.Length, Is.EqualTo(3));
        Assert.That(span[1], Is.EqualTo(8));
    }
}
