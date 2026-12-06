using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.UIElements;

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

            // 未アタッチ状態ではまだ購読されない
            Assert.That(subscribeCount, Is.EqualTo(0));
            subject.OnNext(1);
            Assert.That(received, Is.EqualTo(0));

            // 1 回目のアタッチ
            _root!.Add(element);
            Assert.That(subscribeCount, Is.EqualTo(1));
            subject.OnNext(2);
            Assert.That(received, Is.EqualTo(2));

            // デタッチで購読解放
            element.RemoveFromHierarchy();
            subject.OnNext(3);
            Assert.That(received, Is.EqualTo(2));

            // 再アタッチで再購読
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

        [Test]
        public void UiViewElement_InvokesLifecycleHooksAndDisposesOnDetach()
        {
            var subject = new Subject<int>();
            var view = new TestViewElement(subject);

            Assert.That(view.FirstAttachCount, Is.EqualTo(0));
            Assert.That(view.AttachedCount, Is.EqualTo(0));
            Assert.That(view.DetachedCount, Is.EqualTo(0));
            Assert.That(view.IsAttachedToPanel, Is.False);

            _root!.Add(view);
            Assert.That(view.FirstAttachCount, Is.EqualTo(1));
            Assert.That(view.AttachedCount, Is.EqualTo(1));
            Assert.That(view.IsAttachedToPanel, Is.True);

            subject.OnNext(5);
            Assert.That(view.LastValue, Is.EqualTo(5));

            view.RemoveFromHierarchy();
            Assert.That(view.DetachedCount, Is.EqualTo(1));
            Assert.That(view.IsAttachedToPanel, Is.False);

            subject.OnNext(6);
            Assert.That(view.LastValue, Is.EqualTo(5));

            // 再アタッチ時: OnFirstAttach は再実行されず、OnAttached のみ再実行される
            _root.Add(view);
            Assert.That(view.FirstAttachCount, Is.EqualTo(1));
            Assert.That(view.AttachedCount, Is.EqualTo(2));
            Assert.That(view.IsAttachedToPanel, Is.True);

            subject.OnNext(7);
            Assert.That(view.LastValue, Is.EqualTo(7));
        }

        private sealed class TestViewElement : UiViewElement
        {
            private readonly Observable<int> _source;

            public TestViewElement(Observable<int> source)
            {
                _source = source;
            }

            public int FirstAttachCount { get; private set; }

            public int AttachedCount { get; private set; }

            public int DetachedCount { get; private set; }

            public int LastValue { get; private set; }

            protected override void OnFirstAttach() => FirstAttachCount++;

            protected override void OnAttached(CompositeDisposable disposables)
            {
                AttachedCount++;
                _source.Subscribe(value => LastValue = value).AddTo(disposables);
            }

            protected override void OnDetached() => DetachedCount++;
        }
    }
}
