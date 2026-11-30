using System;
using System.Collections;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;

namespace RefinedUGUI.Tests
{
    public class AdapterTests
    {
        private GameObject _gameObject;
        private RefinedButton _button;

        [SetUp]
        public void SetUp()
        {
            _gameObject = new GameObject("Button");
            _button = _gameObject.AddComponent<RefinedButton>();
        }

        [TearDown]
        public void TearDown()
        {
            UnityEngine.Object.Destroy(_gameObject);
        }

        [Test]
        public void OnClickAsObservable_EmitsOncePerClick()
        {
            var count = 0;
            using var subscription = _button.OnClickAsObservable().Subscribe(_ => count++);

            Click();
            Assert.AreEqual(1, count);

            Click();
            Assert.AreEqual(2, count);
        }

        [Test]
        public void OnClickAsObservable_TwoSubscribers_DisposingOneKeepsOther()
        {
            var first = 0;
            var second = 0;
            var observable = _button.OnClickAsObservable();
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
        public IEnumerator WaitUntilClickAsync_Canceled_ThrowsOperationCanceled()
        {
            return UniTask.ToCoroutine(async () =>
            {
                using var cts = new CancellationTokenSource();
                var task = _button.WaitUntilClickAsync(cts.Token);
                cts.Cancel();

                try
                {
                    await task;
                    Assert.Fail("Expected OperationCanceledException.");
                }
                catch (OperationCanceledException)
                {
                }
            });
        }

        [UnityTest]
        public IEnumerator WaitUntilClickAsync_Destroyed_ThrowsOperationCanceled()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var task = _button.WaitUntilClickAsync();
                UnityEngine.Object.Destroy(_gameObject);

                try
                {
                    await task;
                    Assert.Fail("Expected OperationCanceledException.");
                }
                catch (OperationCanceledException)
                {
                }
            });
        }

        [UnityTest]
        public IEnumerator WaitUntilClickAsync_CompletesOnClick()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var completed = false;
                var task = _button.WaitUntilClickAsync().ContinueWith(() => completed = true);

                await UniTask.Yield();
                Assert.IsFalse(completed);

                Click();

                await task;
                Assert.IsTrue(completed);
            });
        }

        private void Click()
        {
            var eventData = new PointerEventData(null);
            ((IPointerEnterHandler)_button).OnPointerEnter(eventData);
            ((IPointerDownHandler)_button).OnPointerDown(eventData);
            ((IPointerUpHandler)_button).OnPointerUp(eventData);
        }
    }
}
