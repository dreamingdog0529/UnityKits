using System;
using System.Collections;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;

namespace UnityKits.RefinedUGUI.Tests
{
    public class RefinedButtonSurfaceTests
    {
        private GameObject _gameObject = null!;
        private RefinedButton _button = null!;

        [SetUp]
        public void SetUp()
        {
            _gameObject = new GameObject("Button");
            _button = _gameObject.AddComponent<RefinedButton>();
        }

        [TearDown]
        public void TearDown()
        {
            if (_gameObject != null)
            {
                UnityEngine.Object.Destroy(_gameObject);
            }
        }

        [Test]
        public void Clicked_EmitsOncePerClick()
        {
            var count = 0;
            using var subscription = _button.Clicked.Subscribe(_ => count++);

            Click();
            Assert.AreEqual(1, count);

            Click();
            Assert.AreEqual(2, count);
        }

        [Test]
        public void Clicked_TwoSubscribers_DisposingOneKeepsOther()
        {
            var first = 0;
            var second = 0;
            var observable = _button.Clicked;
            var subscription1 = observable.Subscribe(_ => first++);
            using var subscription2 = observable.Subscribe(_ => second++);

            Click();
            Assert.AreEqual(1, first);
            Assert.AreEqual(1, second);

            subscription1.Dispose();
            Click();
            Assert.AreEqual(1, first);
            Assert.AreEqual(2, second);
        }

        [UnityTest]
        public IEnumerator ClickedFirstAsync_Canceled_ThrowsOperationCanceled()
        {
            return UniTask.ToCoroutine(async () =>
            {
                using var cts = new CancellationTokenSource();
                var task = _button.Clicked.FirstAsync(cts.Token).AsUniTask();
                cts.Cancel();

                try
                {
                    await task;
                    Assert.Fail("Expected OperationCanceledException.");
                }
                catch (OperationCanceledException) { }
            });
        }

        [UnityTest]
        public IEnumerator ClickedFirstAsync_Destroyed_TerminatesWithoutHanging()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var task = _button.Clicked.FirstAsync().AsUniTask();
                UnityEngine.Object.Destroy(_gameObject);

                try
                {
                    await task;
                    Assert.Fail("Expected InvalidOperationException when sequence completes with no elements.");
                }
                catch (InvalidOperationException) { }
            });
        }

        [UnityTest]
        public IEnumerator ClickedFirstAsync_CompletesOnClick()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var completed = false;
                var task = WaitClickAsync();

                await UniTask.Yield();
                Assert.IsFalse(completed);

                Click();

                await task;
                Assert.IsTrue(completed);

                async UniTask WaitClickAsync()
                {
                    await _button.Clicked.FirstAsync();
                    completed = true;
                }
            });
        }

        private void Click()
        {
            ((IPointerClickHandler)_button).OnPointerClick(new PointerEventData(null));
        }
    }
}
