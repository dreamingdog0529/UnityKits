using System;
using System.Collections;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;

namespace RefinedUGUI.Tests
{
    public class PressableFocusAdapterTests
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
        public void OnFocusChangedAsObservable_EmitsOnSelectAndDeselect()
        {
            var values = new List<bool>();
            using var subscription = _button.OnFocusChangedAsObservable().Subscribe(value => values.Add(value));

            Select();
            Deselect();

            Assert.AreEqual(new[] { true, false }, values);
        }

        [Test]
        public void OnCancelledAsObservable_EmitsOncePerCancel()
        {
            var count = 0;
            using var subscription = _button.OnCancelledAsObservable().Subscribe(_ => count++);

            Cancel();
            Assert.AreEqual(1, count);

            Cancel();
            Assert.AreEqual(2, count);
        }

        [UnityTest]
        public IEnumerator WaitUntilFocusChangedAsync_CompletesOnSelect()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var completed = false;
                var task = _button.WaitUntilFocusChangedAsync().ContinueWith(() => completed = true);

                await UniTask.Yield();
                Assert.IsFalse(completed);

                Select();

                await task;
                Assert.IsTrue(completed);
            });
        }

        [UnityTest]
        public IEnumerator WaitUntilCancelledAsync_CompletesOnCancel()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var completed = false;
                var task = _button.WaitUntilCancelledAsync().ContinueWith(() => completed = true);

                await UniTask.Yield();
                Assert.IsFalse(completed);

                Cancel();

                await task;
                Assert.IsTrue(completed);
            });
        }

        [UnityTest]
        public IEnumerator WaitUntilFocusChangedAsync_Canceled_ThrowsOperationCanceled()
        {
            return UniTask.ToCoroutine(async () =>
            {
                using var cts = new System.Threading.CancellationTokenSource();
                var task = _button.WaitUntilFocusChangedAsync(cts.Token);
                cts.Cancel();

                try
                {
                    await task;
                    Assert.Fail("Expected OperationCanceledException.");
                }
                catch (OperationCanceledException) { }
            });
        }

        private void Select()
        {
            ((ISelectHandler)_button).OnSelect(new BaseEventData(null));
        }

        private void Deselect()
        {
            ((IDeselectHandler)_button).OnDeselect(new BaseEventData(null));
        }

        private void Cancel()
        {
            ((ICancelHandler)_button).OnCancel(new BaseEventData(null));
        }
    }
}
