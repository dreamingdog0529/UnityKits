using System;
using System.Text.Json;
using NUnit.Framework;
using UnityKits.Debug.Signals;

namespace UnityKits.Debug.Tests
{
    public sealed class SignalValueAndConstraintsTests
    {
        [Test]
        public void SignalValue_FactoriesAccessorsAndEquality_WorkCorrectly()
        {
            var none = SignalValue.None;
            var b = SignalValue.From(true);
            var i = SignalValue.From(42);
            var d = SignalValue.From(3.5);
            var s = SignalValue.From("hello");
            var nullStr = SignalValue.From((string?)null);

            Assert.That(none.IsNone, Is.True);
            Assert.That(nullStr.IsNone, Is.True);
            Assert.That(b.Kind, Is.EqualTo(SignalValueKind.Bool));
            Assert.That(b.TryGetBool(out var bv) && bv, Is.True);
            Assert.That(i.Kind, Is.EqualTo(SignalValueKind.Number));
            Assert.That(i.TryGetInt(out var iv) && iv == 42, Is.True);
            Assert.That(d.TryGetNumber(out var dv) && Math.Abs(dv - 3.5) < 1e-9, Is.True);
            Assert.That(s.Kind, Is.EqualTo(SignalValueKind.String));
            Assert.That(s.TryGetString(out var sv) && sv == "hello", Is.True);

            Assert.That(SignalValue.From(42), Is.EqualTo(SignalValue.FromNumber(42.0)));
            Assert.That(SignalValue.From("a"), Is.Not.EqualTo(SignalValue.From("b")));
            Assert.That(() => SignalValue.FromNumber(double.NaN), Throws.TypeOf<ArgumentOutOfRangeException>());
            Assert.That(
                () => SignalValue.FromNumber(double.PositiveInfinity),
                Throws.TypeOf<ArgumentOutOfRangeException>()
            );
        }

        [Test]
        public void SignalValue_JsonRoundTrip_HandlesScalarsAndRejectsContainers()
        {
            var values = new[]
            {
                SignalValue.None,
                SignalValue.FromBool(false),
                SignalValue.FromNumber(12.25),
                SignalValue.FromString("日本語"),
            };

            foreach (var v in values)
            {
                var elem = v.ToJsonElement();
                Assert.That(SignalValue.TryFromJsonElement(elem, out var roundTripped), Is.True);
                Assert.That(roundTripped, Is.EqualTo(v));
            }

            using var objDoc = JsonDocument.Parse("{\"a\":1}");
            Assert.That(SignalValue.TryFromJsonElement(objDoc.RootElement, out _), Is.False);
            Assert.That(() => SignalValue.FromJsonElement(objDoc.RootElement), Throws.TypeOf<ArgumentException>());

            using var arrDoc = JsonDocument.Parse("[1,2]");
            Assert.That(SignalValue.TryFromJsonElement(arrDoc.RootElement, out _), Is.False);
        }

        [Test]
        public void SignalRange_ValidatesBoundsAndStep()
        {
            var range = new SignalRange(0, 10, step: 2.5);
            Assert.That(range.Contains(0), Is.True);
            Assert.That(range.Contains(5), Is.True);
            Assert.That(range.Contains(10), Is.True);
            Assert.That(range.Contains(-0.1), Is.False);
            Assert.That(range.Contains(10.1), Is.False);
            Assert.That(range.Contains(double.NaN), Is.False);

            Assert.That(range.TryValidate(SignalValue.From(5.0), out var ok, out var err), Is.True);
            Assert.That(ok, Is.EqualTo(5.0));
            Assert.That(err, Is.Null);

            Assert.That(range.TryValidate(SignalValue.From(11.0), out _, out var oobErr), Is.False);
            Assert.That(oobErr, Is.Not.Null);

            Assert.That(range.TryValidate(SignalValue.From("5"), out _, out var typeErr), Is.False);
            Assert.That(typeErr, Is.Not.Null);

            Assert.That(() => new SignalRange(10, 5), Throws.TypeOf<ArgumentOutOfRangeException>());
            Assert.That(() => new SignalRange(0, 10, step: 0), Throws.TypeOf<ArgumentOutOfRangeException>());
        }

        private static readonly string[] _qualityOptions = { "Low", "Medium", "High" };

        [Test]
        public void SignalOptions_ValidatesAllowedValues()
        {
            var options = new SignalOptions(_qualityOptions);
            Assert.That(options.Contains("Medium"), Is.True);
            Assert.That(options.Contains("Ultra"), Is.False);

            Assert.That(options.TryValidate(SignalValue.From("High"), out var opt, out var err), Is.True);
            Assert.That(opt, Is.EqualTo("High"));
            Assert.That(err, Is.Null);

            Assert.That(options.TryValidate(SignalValue.From("Ultra"), out _, out var invalidErr), Is.False);
            Assert.That(invalidErr, Is.Not.Null);

            Assert.That(options.TryValidate(SignalValue.From(1), out _, out var typeErr), Is.False);
            Assert.That(typeErr, Is.Not.Null);

            Assert.That(() => new SignalOptions(Array.Empty<string>()), Throws.TypeOf<ArgumentException>());
        }
    }
}
