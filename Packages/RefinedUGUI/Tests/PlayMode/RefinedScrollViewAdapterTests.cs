using System.Collections.Generic;
using NUnit.Framework;
using R3;
using UnityEngine;

namespace UnityKits.RefinedUGUI.Tests
{
    public class RefinedScrollViewSurfaceTests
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
        public void NormalizedPositionState_EmitsCurrentValueThenPerPositionChange()
        {
            var view = CreateScrollView();
            var positions = new List<Vector2>();
            using var subscription = view.NormalizedPosition.Subscribe(positions.Add);

            view.SetNormalizedPosition(new Vector2(0f, 0.5f));
            view.SetNormalizedPosition(new Vector2(0f, 0.5f));
            view.SetNormalizedPosition(new Vector2(0f, 0.25f));

            Assert.AreEqual(new[] { new Vector2(0f, 1f), new Vector2(0f, 0.5f), new Vector2(0f, 0.25f) }, positions);
        }

        [Test]
        public void NormalizedPositionState_Disposed_StopsEmitting()
        {
            var view = CreateScrollView();
            var positions = new List<Vector2>();
            var subscription = view.NormalizedPosition.Subscribe(positions.Add);

            view.SetNormalizedPosition(new Vector2(0f, 0.5f));
            subscription.Dispose();
            view.SetNormalizedPosition(new Vector2(0f, 0.25f));

            Assert.AreEqual(new[] { new Vector2(0f, 1f), new Vector2(0f, 0.5f) }, positions);
        }

        [Test]
        public void ScrollbarValue_EmitsCurrentValueThenPerValueChange()
        {
            var bar = CreateScrollbar();
            var values = new List<float>();
            using var subscription = bar.Value.Subscribe(values.Add);

            bar.SetValue(0.5f);
            bar.SetValue(0.5f);
            bar.SetValue(0.25f);

            Assert.AreEqual(new[] { 0f, 0.5f, 0.25f }, values);
        }

        [Test]
        public void ScrollbarValue_Disposed_StopsEmitting()
        {
            var bar = CreateScrollbar();
            var values = new List<float>();
            var subscription = bar.Value.Subscribe(values.Add);

            bar.SetValue(0.5f);
            subscription.Dispose();
            bar.SetValue(0.75f);

            Assert.AreEqual(new[] { 0f, 0.5f }, values);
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
