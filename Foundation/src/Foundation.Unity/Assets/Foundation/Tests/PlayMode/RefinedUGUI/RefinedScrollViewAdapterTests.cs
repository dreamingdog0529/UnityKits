using System.Collections.Generic;
using NUnit.Framework;
using R3;
using UnityEngine;

namespace RefinedUGUI.Tests
{
    public class RefinedScrollViewAdapterTests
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
        public void OnScrollPositionChangedAsObservable_EmitsPerPositionChange()
        {
            var view = CreateScrollView();
            var positions = new List<Vector2>();
            using var subscription = view.OnScrollPositionChangedAsObservable().Subscribe(positions.Add);

            view.NormalizedPosition = new Vector2(0f, 0.5f);
            view.NormalizedPosition = new Vector2(0f, 0.5f);
            view.NormalizedPosition = new Vector2(0f, 0.25f);

            Assert.AreEqual(new[] { new Vector2(0f, 0.5f), new Vector2(0f, 0.25f) }, positions);
        }

        [Test]
        public void OnScrollPositionChangedAsObservable_Disposed_StopsEmitting()
        {
            var view = CreateScrollView();
            var positions = new List<Vector2>();
            var subscription = view.OnScrollPositionChangedAsObservable().Subscribe(positions.Add);

            view.NormalizedPosition = new Vector2(0f, 0.5f);
            subscription.Dispose();
            view.NormalizedPosition = new Vector2(0f, 0.25f);

            Assert.AreEqual(new[] { new Vector2(0f, 0.5f) }, positions);
        }

        [Test]
        public void OnValueChangedAsObservable_EmitsPerValueChange()
        {
            var bar = CreateScrollbar();
            var values = new List<float>();
            using var subscription = bar.OnValueChangedAsObservable().Subscribe(values.Add);

            bar.Value = 0.5f;
            bar.Value = 0.5f;
            bar.Value = 0.25f;

            Assert.AreEqual(new[] { 0.5f, 0.25f }, values);
        }

        [Test]
        public void OnValueChangedAsObservable_Disposed_StopsEmitting()
        {
            var bar = CreateScrollbar();
            var values = new List<float>();
            var subscription = bar.OnValueChangedAsObservable().Subscribe(values.Add);

            bar.Value = 0.5f;
            subscription.Dispose();
            bar.Value = 0.75f;

            Assert.AreEqual(new[] { 0.5f }, values);
        }

        private RefinedScrollView CreateScrollView()
        {
            var viewportObject = new GameObject("Viewport", typeof(RectTransform));
            _roots.Add(viewportObject);
            var viewport = (RectTransform)viewportObject.transform;
            viewport.sizeDelta = new Vector2(200f, 200f);

            var contentObject = new GameObject("Content", typeof(RectTransform));
            contentObject.transform.SetParent(viewport);
            var content = (RectTransform)contentObject.transform;
            content.sizeDelta = new Vector2(200f, 600f);

            var view = viewportObject.AddComponent<RefinedScrollView>();
            view.Viewport = viewport;
            view.Content = content;
            return view;
        }

        private RefinedScrollbar CreateScrollbar()
        {
            var gameObject = new GameObject("Scrollbar");
            _roots.Add(gameObject);
            return gameObject.AddComponent<RefinedScrollbar>();
        }
    }
}
