using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

namespace UnityKits.Localization.Tests
{
    [TestFixture]
    public sealed class TextPrimitivesAndLoaderTests
    {
        [Test]
        public void TextKey_ValidatesInputsAndImplementsOrdinalEquality()
        {
            Assert.That(TextKey.Empty.IsEmpty, Is.True);
            Assert.That(TextKey.Empty.TableId, Is.EqualTo(string.Empty));
            Assert.That(TextKey.Empty.Key, Is.EqualTo(string.Empty));
            Assert.That(TextKey.Empty.ToString(), Is.EqualTo(string.Empty));

            Assert.Throws<ArgumentException>(() => _ = new TextKey(null!, "Key"));
            Assert.Throws<ArgumentException>(() => _ = new TextKey(" ", "Key"));
            Assert.Throws<ArgumentException>(() => _ = new TextKey("Table", null!));
            Assert.Throws<ArgumentException>(() => _ = new TextKey("Table", " "));

            var a = new TextKey("Ui", "Confirm");
            var b = new TextKey("Ui", "Confirm");
            var differentCase = new TextKey("Ui", "confirm");

            Assert.That(a.IsEmpty, Is.False);
            Assert.That(a.ToString(), Is.EqualTo("Ui.Confirm"));
            Assert.That(a == b, Is.True);
            Assert.That(a != b, Is.False);
            Assert.That(a.Equals((object)b), Is.True);
            Assert.That(a.GetHashCode(), Is.EqualTo(b.GetHashCode()));
            Assert.That(a == differentCase, Is.False);
            Assert.That(a != differentCase, Is.True);
        }

        [Test]
        public void TextArgs_HandlesTuplesParamsAndFromObjectBoundaries()
        {
            Assert.That(TextArgs.Empty, Is.Empty);
            Assert.That(TextArgs.From(Array.Empty<(string, object?)>()), Is.SameAs(TextArgs.Empty));
            Assert.That(TextArgs.From(((string, object?)[]?)null!), Is.SameAs(TextArgs.Empty));

            var one = TextArgs.From(("a", 1));
            var two = TextArgs.From(("a", 1), ("b", "x"));
            var three = TextArgs.From(("a", 1), ("b", 2), ("c", 3));
            var four = TextArgs.From(("a", 1), ("b", 2), ("c", 3), ("d", 4));
            var duplicate = TextArgs.From(new (string, object?)[] { ("a", 1), ("a", 99) });

            Assert.That(one["a"], Is.EqualTo(1));
            Assert.That(two, Has.Count.EqualTo(2));
            Assert.That(three, Has.Count.EqualTo(3));
            Assert.That(four, Has.Count.EqualTo(4));
            Assert.That(duplicate["a"], Is.EqualTo(99));

            Assert.That(TextArgs.FromObject(null), Is.SameAs(TextArgs.Empty));
            Assert.That(TextArgs.FromObject(one), Is.SameAs(one));

            var mutable = new MutableOnlyDictionary { ["k"] = "v" };
            var copied = TextArgs.FromObject(mutable);
            mutable["k"] = "changed";
            Assert.That(copied["k"], Is.EqualTo("v"));

            var fromPoco = TextArgs.FromObject(new SamplePayload { Name = "Hero", Level = 10 });
            Assert.That(fromPoco["Name"], Is.EqualTo("Hero"));
            Assert.That(fromPoco["Level"], Is.EqualTo(10));
            Assert.That(fromPoco, Has.Count.EqualTo(2));
        }

        [Test]
        public async Task InMemoryTextTableDataLoader_HandlesBoundaryConditionsAndCancellation()
        {
            var loader = new InMemoryTextTableDataLoader();

            Assert.Throws<ArgumentNullException>(() => loader.AddSource(null!));
            Assert.Throws<ArgumentException>(() => loader.AddSource(TextTableData.Empty));
            Assert.Throws<ArgumentNullException>(() => loader.AddTranslation(null!));
            Assert.Throws<ArgumentException>(() => loader.AddTranslation(TextTableData.Empty));
            Assert.Throws<ArgumentException>(() =>
                loader.AddTranslation(
                    TextTableData.FromEntries("Ui", LocaleCode.Empty, new Dictionary<string, string>())
                )
            );

            loader
                .AddSource(
                    "Ui",
                    LocaleCode.Parse("ja"),
                    new Dictionary<string, string> { ["Ok"] = "はい", ["Blank"] = " " }
                )
                .AddTranslation(
                    "Ui",
                    LocaleCode.Parse("en"),
                    new Dictionary<string, string> { ["Ok"] = "OK", ["Blank"] = "   " }
                );

            var source = await loader.LoadSourceTableAsync("Ui");
            Assert.That(source, Is.Not.Null);
            Assert.That(source!.TryGet("Ok", out var okText, out var okNeedsFmt), Is.True);
            Assert.That(okText, Is.EqualTo("はい"));
            Assert.That(okNeedsFmt, Is.False);
            Assert.That(source.TryGet("Blank", out var blankText, out _), Is.True);
            Assert.That(blankText, Is.EqualTo(" "));

            var translation = await loader.LoadTranslationTableAsync("Ui", LocaleCode.Parse("en"));
            Assert.That(translation, Is.Not.Null);
            Assert.That(translation!.TryGet("Ok", out var enOk, out _), Is.True);
            Assert.That(enOk, Is.EqualTo("OK"));
            Assert.That(translation.TryGet("Blank", out _, out _), Is.False);

            Assert.That(await loader.LoadSourceTableAsync(" "), Is.Null);
            Assert.That(await loader.LoadSourceTableAsync("Missing"), Is.Null);
            Assert.That(await loader.LoadTranslationTableAsync("Ui", LocaleCode.Parse("fr")), Is.Null);
            Assert.That(await loader.LoadTranslationTableAsync(" ", LocaleCode.Parse("en")), Is.Null);

            using var cts = new CancellationTokenSource();
            cts.Cancel();
            Assert.ThrowsAsync<OperationCanceledException>(async () =>
                await loader.LoadSourceTableAsync("Ui", cts.Token)
            );
            Assert.ThrowsAsync<OperationCanceledException>(async () =>
                await loader.LoadTranslationTableAsync("Ui", LocaleCode.Parse("en"), cts.Token)
            );

            Assert.DoesNotThrow(() => loader.ReleaseTable("Ui", LocaleCode.Parse("en")));
        }

        private sealed class SamplePayload
        {
            public string Name { get; set; } = string.Empty;

            public int Level { get; set; }

            public string this[int index] => index.ToString(CultureInfo.InvariantCulture);
        }

        private sealed class MutableOnlyDictionary : IDictionary<string, object?>
        {
            private readonly Dictionary<string, object?> _inner = new(StringComparer.Ordinal);

            public object? this[string key]
            {
                get => _inner[key];
                set => _inner[key] = value;
            }

            public ICollection<string> Keys => _inner.Keys;

            public ICollection<object?> Values => _inner.Values;

            public int Count => _inner.Count;

            public bool IsReadOnly => false;

            public void Add(string key, object? value) => _inner.Add(key, value);

            public void Add(KeyValuePair<string, object?> item) =>
                ((ICollection<KeyValuePair<string, object?>>)_inner).Add(item);

            public void Clear() => _inner.Clear();

            public bool Contains(KeyValuePair<string, object?> item) =>
                ((ICollection<KeyValuePair<string, object?>>)_inner).Contains(item);

            public bool ContainsKey(string key) => _inner.ContainsKey(key);

            public void CopyTo(KeyValuePair<string, object?>[] array, int arrayIndex) =>
                ((ICollection<KeyValuePair<string, object?>>)_inner).CopyTo(array, arrayIndex);

            public IEnumerator<KeyValuePair<string, object?>> GetEnumerator() => _inner.GetEnumerator();

            public bool Remove(string key) => _inner.Remove(key);

            public bool Remove(KeyValuePair<string, object?> item) =>
                ((ICollection<KeyValuePair<string, object?>>)_inner).Remove(item);

            public bool TryGetValue(string key, out object? value) => _inner.TryGetValue(key, out value);

            IEnumerator IEnumerable.GetEnumerator() => _inner.GetEnumerator();
        }
    }
}
