using System;
using System.Text.Json;
using NUnit.Framework;

namespace UnityKits.SignalRouter.Tests
{
    [TestFixture]
    public sealed class SignalValueAndConstraintsTests
    {
        private static readonly string[] _duplicateOptions = { "a", "a" };
        private static readonly string[] _difficultyOptions = { "easy", "hard" };

        [Test]
        public void SignalValue_RoundTripsAllSupportedTypesAndNormalizesNegativeZero()
        {
            Assert.That(SignalValue.Null.IsNull, Is.True);
            Assert.That(SignalValue.From(true).GetBoolean(), Is.True);
            Assert.That(SignalValue.From(42).GetInt64(), Is.EqualTo(42L));
            Assert.That(SignalValue.From(42).GetDouble(), Is.EqualTo(42.0));
            Assert.That(SignalValue.From(3.5).GetDouble(), Is.EqualTo(3.5));
            Assert.That(SignalValue.From("hello").GetString(), Is.EqualTo("hello"));
            Assert.That(SignalValue.From((string?)null).IsNull, Is.True);

            var negZero = SignalValue.From(-0.0);
            var posZero = SignalValue.From(0.0);
            Assert.That(negZero, Is.EqualTo(posZero));
            Assert.That(negZero.GetHashCode(), Is.EqualTo(posZero.GetHashCode()));

            Assert.That((Action)(() => SignalValue.From(double.NaN)), Throws.TypeOf<ArgumentOutOfRangeException>());
            Assert.That(
                (Action)(() => SignalValue.From(double.PositiveInfinity)),
                Throws.TypeOf<ArgumentOutOfRangeException>()
            );
        }

        [Test]
        public void SignalValue_ParseHandlesJsonScalarsAndPlainStrings()
        {
            Assert.That(SignalValue.Parse("true"), Is.EqualTo(SignalValue.From(true)));
            Assert.That(SignalValue.Parse("123"), Is.EqualTo(SignalValue.From(123L)));
            Assert.That(SignalValue.Parse("1.25"), Is.EqualTo(SignalValue.From(1.25)));
            Assert.That(SignalValue.Parse("null"), Is.EqualTo(SignalValue.Null));
            Assert.That(SignalValue.Parse("\"quoted\""), Is.EqualTo(SignalValue.From("quoted")));
            Assert.That(SignalValue.Parse("plain-text"), Is.EqualTo(SignalValue.From("plain-text")));

            var json = JsonSerializer.Serialize(SignalValue.From("roundtrip"));
            var restored = JsonSerializer.Deserialize<SignalValue>(json);
            Assert.That(restored, Is.EqualTo(SignalValue.From("roundtrip")));
        }

        [Test]
        public void SignalRange_NormalizesStepAndRejectsOutOfBoundsOrNonNumeric()
        {
            var range = new SignalRange(0, 10, 0.5);

            Assert.That(range.TryNormalize(SignalValue.From(3.3), out var snapped, out var error), Is.True);
            Assert.That(snapped, Is.EqualTo(3.5).Within(1e-9));
            Assert.That(error, Is.Empty);

            Assert.That(range.TryNormalize(SignalValue.From(9.9), out var clamped, out _), Is.True);
            Assert.That(clamped, Is.EqualTo(10.0).Within(1e-9));

            Assert.That(range.TryNormalize(SignalValue.From(10.4), out _, out var rangeError), Is.False);
            Assert.That(rangeError, Does.Contain("between"));

            Assert.That(range.TryNormalize(SignalValue.From("loud"), out _, out var typeError), Is.False);
            Assert.That(typeError, Does.Contain("finite number"));
        }

        [Test]
        public void SignalOptions_ValidatesKnownOptionsAndRejectsDuplicates()
        {
            Assert.That(
                (Action)(() => _ = new SignalOptions(Array.Empty<string>())),
                Throws.TypeOf<ArgumentException>()
            );
            Assert.That((Action)(() => _ = new SignalOptions(_duplicateOptions)), Throws.TypeOf<ArgumentException>());

            var options = new SignalOptions(_difficultyOptions);
            Assert.That(options.TryValidate(SignalValue.From("hard"), out var selected, out var err), Is.True);
            Assert.That(selected, Is.EqualTo("hard"));
            Assert.That(err, Is.Empty);

            Assert.That(options.TryValidate(SignalValue.From("insane"), out _, out var unknownErr), Is.False);
            Assert.That(unknownErr, Does.Contain("Unknown option"));

            Assert.That(options.TryValidate(SignalValue.From(1), out _, out var typeErr), Is.False);
            Assert.That(typeErr, Does.Contain("string"));
        }
    }
}
