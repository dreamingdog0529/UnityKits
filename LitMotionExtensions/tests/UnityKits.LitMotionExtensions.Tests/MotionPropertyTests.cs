using System.Collections.Generic;
using NUnit.Framework;

namespace UnityKits.LitMotionExtensions.Tests
{
    public class MotionPropertyTests
    {
        [Test]
        public void BuiltInPropertiesAreDistinctAndValid()
        {
            MotionProperty[] builtIns =
            {
                MotionProperty.Position,
                MotionProperty.LocalPosition,
                MotionProperty.Rotation,
                MotionProperty.LocalRotation,
                MotionProperty.LocalScale,
                MotionProperty.AnchoredPosition,
                MotionProperty.SizeDelta,
                MotionProperty.Alpha,
                MotionProperty.Color,
                MotionProperty.FillAmount,
            };

            var unique = new HashSet<MotionProperty>();
            foreach (MotionProperty property in builtIns)
            {
                Assert.That(property.IsValid, Is.True);
                Assert.That(property, Is.Not.EqualTo(default(MotionProperty)));
                Assert.That(unique.Add(property), Is.True, $"Duplicate built-in property: {property}");
            }

            Assert.That(MotionProperty.Position.ToString(), Is.EqualTo(nameof(MotionProperty.Position)));
            Assert.That(MotionProperty.LocalPosition.ToString(), Is.EqualTo(nameof(MotionProperty.LocalPosition)));
            Assert.That(MotionProperty.Rotation.ToString(), Is.EqualTo(nameof(MotionProperty.Rotation)));
            Assert.That(MotionProperty.LocalRotation.ToString(), Is.EqualTo(nameof(MotionProperty.LocalRotation)));
            Assert.That(MotionProperty.LocalScale.ToString(), Is.EqualTo(nameof(MotionProperty.LocalScale)));
            Assert.That(
                MotionProperty.AnchoredPosition.ToString(),
                Is.EqualTo(nameof(MotionProperty.AnchoredPosition))
            );
            Assert.That(MotionProperty.SizeDelta.ToString(), Is.EqualTo(nameof(MotionProperty.SizeDelta)));
            Assert.That(MotionProperty.Alpha.ToString(), Is.EqualTo(nameof(MotionProperty.Alpha)));
            Assert.That(MotionProperty.Color.ToString(), Is.EqualTo(nameof(MotionProperty.Color)));
            Assert.That(MotionProperty.FillAmount.ToString(), Is.EqualTo(nameof(MotionProperty.FillAmount)));
        }

        [Test]
        public void CreateReturnsUniquePropertiesEvenWithSameName()
        {
            MotionProperty first = MotionProperty.Create("Value");
            MotionProperty second = MotionProperty.Create("Value");
            MotionProperty unnamedFirst = MotionProperty.Create();
            MotionProperty unnamedSecond = MotionProperty.Create();

            Assert.That(first, Is.Not.EqualTo(second));
            Assert.That(first != second, Is.True);
            Assert.That(first == second, Is.False);
            Assert.That(first.ToString(), Is.EqualTo("Value"));
            Assert.That(second.ToString(), Is.EqualTo("Value"));

            Assert.That(unnamedFirst, Is.Not.EqualTo(unnamedSecond));
            Assert.That(unnamedFirst.IsValid, Is.True);
            Assert.That(unnamedFirst.ToString(), Does.StartWith("MotionProperty("));
        }

        [Test]
        public void EqualityAndHashCodeFollowValueSemantics()
        {
            MotionProperty property = MotionProperty.Create("Dissolve");
            MotionProperty copy = property;
            MotionProperty other = MotionProperty.Create("Dissolve");

            Assert.That(property.Equals(copy), Is.True);
            Assert.That(property.Equals((object)copy), Is.True);
            Assert.That(property == copy, Is.True);
            Assert.That(property != copy, Is.False);
            Assert.That(property.GetHashCode(), Is.EqualTo(copy.GetHashCode()));

            Assert.That(property.Equals(other), Is.False);
            Assert.That(property.Equals((object)other), Is.False);
            Assert.That(property.Equals(null), Is.False);
            Assert.That(property.Equals("Dissolve"), Is.False);

            MotionProperty defaultProperty = default;
            Assert.That(defaultProperty.IsValid, Is.False);
            Assert.That(defaultProperty.ToString(), Is.EqualTo("MotionProperty(default)"));
            Assert.That(defaultProperty == default, Is.True);
        }
    }
}
