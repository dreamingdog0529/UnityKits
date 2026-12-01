using System.Text.Json;
using NUnit.Framework;
using SignalRouter.Contracts;

namespace SignalRouter.Adapter.Unity.Tests
{
    public sealed class FieldValueJsonTests
    {
        [Test]
        public void ScalarsConvertBothWays()
        {
            AssertRoundTrip("\"text\"", FieldValue.Of("text"));
            AssertRoundTrip("42", FieldValue.Of(42L));
            AssertRoundTrip("-7", FieldValue.Of(-7L));
            AssertRoundTrip("true", FieldValue.Of(true));
            AssertRoundTrip("false", FieldValue.Of(false));
            AssertRoundTrip("null", FieldValue.Null);
        }

        [Test]
        public void FloatConvertsBothWays()
        {
            using (var document = JsonDocument.Parse("1.5"))
            {
                var value = FieldValueJson.FromJson(document.RootElement);
                Assert.That(value.Kind, Is.EqualTo(FieldValueKind.Float));
                Assert.That(value.AsFloat, Is.EqualTo(1.5));
            }

            Assert.That(FieldValueJson.ToJsonText(FieldValue.Of(1.5)), Is.EqualTo("1.5"));
        }

        [Test]
        public void ObjectConvertsToCanonicalString()
        {
            using (var document = JsonDocument.Parse("{\"b\":1,\"a\":[true,null,\"x\"]}"))
            {
                var value = FieldValueJson.FromJson(document.RootElement);
                Assert.That(value.Kind, Is.EqualTo(FieldValueKind.String));
                Assert.That(value.AsString, Is.EqualTo("{\"a\":[true,null,\"x\"],\"b\":1}"));
            }
        }

        [Test]
        public void CanonicalFormSortsKeysAtEveryDepth()
        {
            using (var document = JsonDocument.Parse("{\"z\":{\"d\":4,\"c\":3},\"a\":0}"))
            {
                Assert.That(
                    FieldValueJson.ToCanonicalJson(document.RootElement),
                    Is.EqualTo("{\"a\":0,\"z\":{\"c\":3,\"d\":4}}")
                );
            }
        }

        [Test]
        public void ArrayConvertsToCanonicalString()
        {
            using (var document = JsonDocument.Parse("[3,{\"b\":2,\"a\":1}]"))
            {
                var value = FieldValueJson.FromJson(document.RootElement);
                Assert.That(value.Kind, Is.EqualTo(FieldValueKind.String));
                Assert.That(value.AsString, Is.EqualTo("[3,{\"a\":1,\"b\":2}]"));
            }
        }

        [Test]
        public void StringFieldBecomesAJsonStringNotAStructure()
        {
            var element = FieldValueJson.ToJson(FieldValue.Of("{\"a\":1}"));
            Assert.That(element.ValueKind, Is.EqualTo(JsonValueKind.String));
            Assert.That(element.GetString(), Is.EqualTo("{\"a\":1}"));
        }

        private static void AssertRoundTrip(string json, FieldValue expected)
        {
            using (var document = JsonDocument.Parse(json))
            {
                Assert.That(
                    FieldValueJson.FromJson(document.RootElement),
                    Is.EqualTo(expected),
                    json
                );
            }

            Assert.That(FieldValueJson.ToJsonText(expected), Is.EqualTo(json), json);
        }
    }
}
