using System.Collections.Generic;
using NUnit.Framework;
using R3;
using UnityEngine;

namespace RefinedUGUI.Tests
{
    public class RefinedSliderAdapterTests
    {
        private readonly List<GameObject> _roots = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var root in _roots)
            {
                Object.Destroy(root);
            }

            _roots.Clear();
        }

        [Test]
        public void OnValueChangedAsObservable_EmitsPerValueChange()
        {
            var slider = CreateSlider();
            var values = new List<float>();
            using var subscription = slider.OnValueChangedAsObservable().Subscribe(values.Add);

            slider.Value = 0.5f;
            slider.Value = 0.5f;
            slider.Value = 0.25f;

            Assert.AreEqual(new[] { 0.5f, 0.25f }, values);
        }

        [Test]
        public void OnValueChangedAsObservable_Disposed_StopsEmitting()
        {
            var slider = CreateSlider();
            var values = new List<float>();
            var subscription = slider.OnValueChangedAsObservable().Subscribe(values.Add);

            slider.Value = 0.5f;
            subscription.Dispose();
            slider.Value = 0.75f;

            Assert.AreEqual(new[] { 0.5f }, values);
        }

        private RefinedSlider CreateSlider()
        {
            var gameObject = new GameObject("Slider");
            _roots.Add(gameObject);
            return gameObject.AddComponent<RefinedSlider>();
        }
    }
}
