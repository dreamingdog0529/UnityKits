using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;

namespace UnityKits.RefinedUGUI.Tests
{
    public class RefinedSelectableSurfaceTests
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
        public void IsFocused_EmitsCurrentValueThenOnSelectAndDeselect()
        {
            var values = new List<bool>();
            using var subscription = _button.IsFocused.Subscribe(values.Add);

            Select();
            Deselect();

            Assert.AreEqual(new[] { false, true, false }, values);
        }

        [Test]
        public void Cancelled_EmitsOncePerCancel()
        {
            var count = 0;
            using var subscription = _button.Cancelled.Subscribe(_ => count++);

            Cancel();
            Assert.AreEqual(1, count);

            Cancel();
            Assert.AreEqual(2, count);
        }

        [UnityTest]
        public IEnumerator CancelledFirstAsync_CompletesOnCancel()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var completed = false;
                var task = WaitCancelAsync();

                await UniTask.Yield();
                Assert.IsFalse(completed);

                Cancel();

                await task;
                Assert.IsTrue(completed);

                async UniTask WaitCancelAsync()
                {
                    await _button.Cancelled.FirstAsync();
                    completed = true;
                }
            });
        }

        [UnityTest]
        public IEnumerator CancelledFirstAsync_Canceled_ThrowsOperationCanceled()
        {
            return UniTask.ToCoroutine(async () =>
            {
                using var cts = new CancellationTokenSource();
                var task = _button.Cancelled.FirstAsync(cts.Token).AsUniTask();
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
        public IEnumerator CancelledFirstAsync_Destroyed_TerminatesWithoutHanging()
        {
            return UniTask.ToCoroutine(async () =>
            {
                var task = _button.Cancelled.FirstAsync().AsUniTask();
                UnityEngine.Object.Destroy(_gameObject);

                try
                {
                    await task;
                    Assert.Fail("Expected InvalidOperationException when sequence completes with no elements.");
                }
                catch (InvalidOperationException) { }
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
