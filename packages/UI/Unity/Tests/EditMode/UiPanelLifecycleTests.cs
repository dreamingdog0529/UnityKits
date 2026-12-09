using System;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.UIElements;
using UnityKits.UI.R3;

namespace UnityKits.UI.Tests
{
    public sealed class UiPanelLifecycleTests
    {
        private GameObject? _host;
        private PanelSettings? _panelSettings;
        private VisualElement? _root;

        [SetUp]
        public void SetUp()
        {
            _panelSettings = ScriptableObject.CreateInstance<PanelSettings>();
            _host = new GameObject("UiPanelLifecycleTestsHost");
            var document = _host.AddComponent<UIDocument>();
            document.panelSettings = _panelSettings;
            _root = document.rootVisualElement;
        }

        [TearDown]
        public void TearDown()
        {
            if (_host != null)
            {
                UnityEngine.Object.DestroyImmediate(_host);
                _host = null;
            }

            if (_panelSettings != null)
            {
                UnityEngine.Object.DestroyImmediate(_panelSettings);
                _panelSettings = null;
            }

            _root = null;
        }

        [Test]
        public void BindAttach_HandlesAttachDetachAndReattachCyclesWithoutR3()
        {
            var attachCount = 0;
            var disposeCount = 0;
            var element = new VisualElement();

            using var binding = element.BindAttach(() =>
            {
                attachCount++;
                return Disposable.Create(() => disposeCount++);
            });

            Assert.That(attachCount, Is.EqualTo(0));
            Assert.That(disposeCount, Is.EqualTo(0));

            _root!.Add(element);
            Assert.That(attachCount, Is.EqualTo(1));
            Assert.That(disposeCount, Is.EqualTo(0));

            element.RemoveFromHierarchy();
            Assert.That(disposeCount, Is.EqualTo(1));

            _root.Add(element);
            Assert.That(attachCount, Is.EqualTo(2));
            Assert.That(disposeCount, Is.EqualTo(1));
        }

        [Test]
        public void BindToPanel_DisposesSubscriptionWhenElementDetaches()
        {
            var subject = new Subject<int>();
            var received = 0;
            var element = new VisualElement();
            _root!.Add(element);

            subject.Subscribe(value => received = value).BindToPanel(element);

            subject.OnNext(10);
            Assert.That(received, Is.EqualTo(10));

            element.RemoveFromHierarchy();
            subject.OnNext(20);
            Assert.That(received, Is.EqualTo(10));
        }

        [Test]
        public void BindWhileAttached_HandlesAttachDetachAndReattachCycles()
        {
            var subject = new Subject<int>();
            var subscribeCount = 0;
            var received = 0;
            var element = new VisualElement();

            using var binding = element.BindWhileAttached(disposables =>
            {
                subscribeCount++;
                subject.Subscribe(value => received = value).AddTo(disposables);
            });

            Assert.That(subscribeCount, Is.EqualTo(0));
            subject.OnNext(1);
            Assert.That(received, Is.EqualTo(0));

            _root!.Add(element);
            Assert.That(subscribeCount, Is.EqualTo(1));
            subject.OnNext(2);
            Assert.That(received, Is.EqualTo(2));

            element.RemoveFromHierarchy();
            subject.OnNext(3);
            Assert.That(received, Is.EqualTo(2));

            _root.Add(element);
            Assert.That(subscribeCount, Is.EqualTo(2));
            subject.OnNext(4);
            Assert.That(received, Is.EqualTo(4));
        }

        [Test]
        public void BindWhileAttached_SubscribesImmediatelyWhenAlreadyAttached()
        {
            var subject = new Subject<int>();
            var received = 0;
            var element = new VisualElement();
            _root!.Add(element);

            using var binding = element.BindWhileAttached(disposables =>
            {
                subject.Subscribe(value => received = value).AddTo(disposables);
            });

            subject.OnNext(42);
            Assert.That(received, Is.EqualTo(42));

            element.RemoveFromHierarchy();
            subject.OnNext(99);
            Assert.That(received, Is.EqualTo(42));
        }
    }
}
