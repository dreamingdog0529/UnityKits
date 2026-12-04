using System;
using System.Text;
using NUnit.Framework;

namespace UnityKits.SignalRouter.Tests;

public sealed class IdentifierFamilyTests
{
    [Test]
    public void StringIdentifiersCompareOrdinallyAndAreNeverNormalized()
    {
        Assert.That(new NodeId("Save"), Is.EqualTo(new NodeId("Save")));
        Assert.That(new NodeId("Save"), Is.Not.EqualTo(new NodeId("save")));
        Assert.That(new NodeId("Straße"), Is.Not.EqualTo(new NodeId("Strasse")));

        Assert.That(new CapabilityId("Invoke"), Is.EqualTo(new CapabilityId("Invoke")));
        Assert.That(new CapabilityId("Invoke"), Is.Not.EqualTo(new CapabilityId("invoke")));

        Assert.That(new OperationId("Op1"), Is.EqualTo(new OperationId("Op1")));
        Assert.That(new OperationId("Op1"), Is.Not.EqualTo(new OperationId("op1")));
    }

    [Test]
    public void StringIdentifiersValidateInputGrammar()
    {
        var tooLong = new string('a', ContractGrammar.MaxIdentifierLength + 1);

        AssertEx.Throws<ArgumentNullException>(() => _ = new NodeId(null!));
        AssertEx.Throws<ArgumentException>(() => _ = new NodeId(""));
        AssertEx.Throws<ArgumentException>(() => _ = new NodeId("line\nbreak"));
        AssertEx.Throws<ArgumentException>(() => _ = new NodeId("\uD800"));
        AssertEx.Throws<ArgumentException>(() => _ = new NodeId(tooLong));

        AssertEx.Throws<ArgumentNullException>(() => _ = new CapabilityId(null!));
        AssertEx.Throws<ArgumentException>(() => _ = new CapabilityId(""));
        AssertEx.Throws<ArgumentException>(() => _ = new CapabilityId("tab\tchar"));

        AssertEx.Throws<ArgumentNullException>(() => _ = new OperationId(null!));
        AssertEx.Throws<ArgumentException>(() => _ = new OperationId(""));
        AssertEx.Throws<ArgumentException>(() => _ = new OperationId("null\0char"));
    }

    [Test]
    public void DefaultIdentifiersAreDetectableAndRefuseValueAccess()
    {
        var defaultNode = default(NodeId);
        Assert.That(defaultNode.IsDefault, Is.True);
        Assert.That(defaultNode.ToString(), Is.EqualTo("(default)"));
        AssertEx.Throws<InvalidOperationException>(() => _ = defaultNode.Value);

        var defaultCapability = default(CapabilityId);
        Assert.That(defaultCapability.IsDefault, Is.True);
        Assert.That(defaultCapability.ToString(), Is.EqualTo("(default)"));
        AssertEx.Throws<InvalidOperationException>(() => _ = defaultCapability.Value);

        var defaultOperation = default(OperationId);
        Assert.That(defaultOperation.IsDefault, Is.True);
        Assert.That(defaultOperation.ToString(), Is.EqualTo("(default)"));
        AssertEx.Throws<InvalidOperationException>(() => _ = defaultOperation.Value);

        var defaultDigest = default(Digest);
        Assert.That(defaultDigest.IsDefault, Is.True);
        Assert.That(defaultDigest.Length, Is.EqualTo(0));
        Assert.That(defaultDigest.ToString(), Is.EqualTo("(default)"));
        AssertEx.Throws<InvalidOperationException>(() => _ = defaultDigest.Algorithm);
        AssertEx.Throws<InvalidOperationException>(() => _ = defaultDigest.ToArray());
        AssertEx.Throws<InvalidOperationException>(() => _ = defaultDigest.ToHex());
    }

    [Test]
    public void StringIdentifiersSupportParseAndTryParse()
    {
        Assert.That(NodeId.Parse("node-1"), Is.EqualTo(new NodeId("node-1")));
        Assert.That(NodeId.TryParse("node-2", out var parsedNode), Is.True);
        Assert.That(parsedNode, Is.EqualTo(new NodeId("node-2")));
        Assert.That(NodeId.TryParse(null, out var invalidNode), Is.False);
        Assert.That(invalidNode.IsDefault, Is.True);
        Assert.That(NodeId.TryParse("", out _), Is.False);
        Assert.That(NodeId.TryParse("bad\nnode", out _), Is.False);

        Assert.That(CapabilityId.Parse("Invoke"), Is.EqualTo(new CapabilityId("Invoke")));
        Assert.That(CapabilityId.TryParse("Activate", out var parsedCap), Is.True);
        Assert.That(parsedCap, Is.EqualTo(new CapabilityId("Activate")));
        Assert.That(CapabilityId.TryParse("", out var invalidCap), Is.False);
        Assert.That(invalidCap.IsDefault, Is.True);

        Assert.That(OperationId.Parse("op-1"), Is.EqualTo(new OperationId("op-1")));
        Assert.That(OperationId.TryParse("op-2", out var parsedOp), Is.True);
        Assert.That(parsedOp, Is.EqualTo(new OperationId("op-2")));
        Assert.That(OperationId.TryParse("\uDC00", out var invalidOp), Is.False);
        Assert.That(invalidOp.IsDefault, Is.True);
    }

    [Test]
    public void StringIdentifiersOrderOrdinallyWithComparisonOperators()
    {
        var nodeA = new NodeId("a");
        var nodeB = new NodeId("b");
        Assert.That(nodeA < nodeB, Is.True);
        Assert.That(nodeA <= nodeB, Is.True);
        Assert.That(nodeA <= new NodeId("a"), Is.True);
        Assert.That(nodeB > nodeA, Is.True);
        Assert.That(nodeB >= nodeA, Is.True);
        Assert.That(nodeB >= new NodeId("b"), Is.True);
        Assert.That(default(NodeId) < nodeA, Is.True);

        var capA = new CapabilityId("A");
        var capB = new CapabilityId("a");
        Assert.That(capA < capB, Is.True);
        Assert.That(capA <= capB, Is.True);
        Assert.That(capB > capA, Is.True);
        Assert.That(capB >= capA, Is.True);

        var op1 = new OperationId("op-1");
        var op2 = new OperationId("op-2");
        Assert.That(op1 < op2, Is.True);
        Assert.That(op1 <= op2, Is.True);
        Assert.That(op2 > op1, Is.True);
        Assert.That(op2 >= op1, Is.True);
    }

    [Test]
    public void DigestCopiesDefensivelyAndComparesAlgorithmAndBytes()
    {
        var bytes = new byte[] { 1, 2, 3 };
        var digest = Digest.From(bytes);
        bytes[0] = 99;
        Assert.That(digest, Is.EqualTo(Digest.From(new byte[] { 1, 2, 3 })));
        Assert.That(digest.GetHashCode(), Is.EqualTo(Digest.From(new byte[] { 1, 2, 3 }).GetHashCode()));

        var exposed = digest.ToArray();
        exposed[0] = 77;
        Assert.That(digest, Is.EqualTo(Digest.From(new byte[] { 1, 2, 3 })));

        Assert.That(digest, Is.Not.EqualTo(Digest.From(new byte[] { 1, 2, 3 }, "sha512")));
        Assert.That(digest, Is.Not.EqualTo(Digest.From(new byte[] { 9 })));
        Assert.That(digest, Is.Not.EqualTo(default(Digest)));
        Assert.That(default(Digest), Is.EqualTo(default(Digest)));
    }

    [Test]
    public void DigestSupportsSha256HexParseAndTryParse()
    {
        var shaFromArray = Digest.Sha256(Encoding.UTF8.GetBytes("hello"));
        var shaFromSpan = Digest.Sha256(Encoding.UTF8.GetBytes("hello").AsSpan());
        Assert.That(shaFromSpan, Is.EqualTo(shaFromArray));
        Assert.That(shaFromArray.Algorithm, Is.EqualTo(Digest.Sha256Algorithm));
        Assert.That(shaFromArray.Length, Is.EqualTo(32));

        var fromHex = Digest.FromHex("0A1bFF");
        Assert.That(fromHex.Algorithm, Is.EqualTo("sha256"));
        Assert.That(fromHex.ToHex(), Is.EqualTo("0a1bff"));
        Assert.That(fromHex.ToString(), Is.EqualTo("sha256:0a1bff"));

        Assert.That(Digest.Parse("0a1bff"), Is.EqualTo(fromHex));
        Assert.That(Digest.Parse("sha256:0A1BFF"), Is.EqualTo(fromHex));
        Assert.That(Digest.Parse("sha512:0a1b").Algorithm, Is.EqualTo("sha512"));

        Assert.That(Digest.TryParse("sha256:deadbeef", out var parsed), Is.True);
        Assert.That(parsed.ToHex(), Is.EqualTo("deadbeef"));
        Assert.That(Digest.TryParse(null, out var bad), Is.False);
        Assert.That(bad.IsDefault, Is.True);
        Assert.That(Digest.TryParse("", out _), Is.False);
        Assert.That(Digest.TryParse("abc", out _), Is.False);
        Assert.That(Digest.TryParse("zzzz", out _), Is.False);
        Assert.That(Digest.TryParse(":abcd", out _), Is.False);
        Assert.That(Digest.TryParse("bad\nalg:abcd", out _), Is.False);

        AssertEx.Throws<ArgumentNullException>(() => Digest.From(null!));
        AssertEx.Throws<ArgumentException>(() => Digest.From(Array.Empty<byte>()));
        AssertEx.Throws<ArgumentNullException>(() => Digest.Sha256((byte[])null!));
        AssertEx.Throws<ArgumentNullException>(() => Digest.FromHex(null!));
        AssertEx.Throws<FormatException>(() => Digest.FromHex("abc"));
        AssertEx.Throws<ArgumentNullException>(() => Digest.Parse(null!));
        AssertEx.Throws<FormatException>(() => Digest.Parse("not-hex"));
    }

    [Test]
    public void DigestOrdersByDefaultThenAlgorithmThenBytes()
    {
        var low = Digest.From(new byte[] { 0x01, 0x02 }, "sha256");
        var high = Digest.From(new byte[] { 0x01, 0x03 }, "sha256");
        var longer = Digest.From(new byte[] { 0x01, 0x02, 0x00 }, "sha256");
        var otherAlg = Digest.From(new byte[] { 0x00 }, "sha512");

        Assert.That(default(Digest) < low, Is.True);
        Assert.That(low < high, Is.True);
        Assert.That(low <= high, Is.True);
        Assert.That(low <= Digest.From(new byte[] { 0x01, 0x02 }, "sha256"), Is.True);
        Assert.That(high > low, Is.True);
        Assert.That(high >= low, Is.True);
        Assert.That(low < longer, Is.True);
        Assert.That(high < otherAlg, Is.True);
    }

    [Test]
    public void ContractGrammarVersionsOrderMajorThenMinor()
    {
        Assert.That(ContractGrammar.CompareVersions("1.9", "2.0"), Is.LessThan(0));
        Assert.That(ContractGrammar.CompareVersions("1.1", "1.0"), Is.GreaterThan(0));
        Assert.That(ContractGrammar.CompareVersions("1.10", "1.9"), Is.GreaterThan(0));
        AssertEx.Throws<ArgumentOutOfRangeException>(() => ContractGrammar.FormatVersion(-1, 0));
        AssertEx.Throws<ArgumentException>(() => ContractGrammar.ValidateVersion("bad", "version"));
    }
}
