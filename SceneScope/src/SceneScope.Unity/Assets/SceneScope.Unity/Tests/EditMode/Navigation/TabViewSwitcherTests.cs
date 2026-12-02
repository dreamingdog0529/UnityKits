using System;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using SceneScope.Navigation.Unity;

namespace SceneScope.Navigation.Tests.EditMode
{
    public class TabViewSwitcherTests
    {
        private EventLog _log = null!;
        private FakePresentation _presentationA = null!;
        private FakePresentation _presentationB = null!;
        private TabViewSwitcher _switcher = null!;

        [SetUp]
        public void SetUp()
        {
            _log = new EventLog();
            _presentationA = new FakePresentation("A", _log);
            _presentationB = new FakePresentation("B", _log);
            _switcher = new TabViewSwitcher(new IScreenPresentation[] { _presentationA, _presentationB });
        }

        private static void Run(UniTask task) => task.GetAwaiter().GetResult();

        private void AssertEvents(params string[] expected) => Assert.AreEqual(expected, _log.Events.ToArray());

        [Test]
        public void Select_FirstView_ShowsOnlyIt()
        {
            Run(_switcher.SelectAsync(_presentationA));

            Assert.AreSame(_presentationA, _switcher.Current);
            Assert.IsTrue(_presentationA.Shown);
            Assert.IsFalse(_presentationB.Shown);
            AssertEvents("A.Show");
        }

        [Test]
        public void Select_Switch_HidesPreviousThenShowsNext()
        {
            Run(_switcher.SelectAsync(_presentationA));
            _log.Clear();

            Run(_switcher.SelectAsync(_presentationB));

            Assert.AreSame(_presentationB, _switcher.Current);
            Assert.IsFalse(_presentationA.Shown);
            Assert.IsTrue(_presentationB.Shown);
            AssertEvents("A.Hide", "B.Show");
        }

        [Test]
        public void Select_CurrentView_DoesNothing()
        {
            Run(_switcher.SelectAsync(_presentationA));
            _log.Clear();

            Run(_switcher.SelectAsync(_presentationA));

            Assert.AreSame(_presentationA, _switcher.Current);
            AssertEvents();
        }

        [Test]
        public void Select_UnregisteredView_Throws()
        {
            var other = new FakePresentation("C", _log);

            Assert.Throws<InvalidOperationException>(() => Run(_switcher.SelectAsync(other)));
            Assert.IsNull(_switcher.Current);
        }

        [Test]
        public void Clear_HidesCurrent_AndSelectsNothing()
        {
            Run(_switcher.SelectAsync(_presentationA));
            _log.Clear();

            Run(_switcher.ClearAsync());

            Assert.IsNull(_switcher.Current);
            Assert.IsFalse(_presentationA.Shown);
            AssertEvents("A.Hide");
        }

        [Test]
        public void Clear_NothingSelected_DoesNothing()
        {
            Run(_switcher.ClearAsync());

            Assert.IsNull(_switcher.Current);
            AssertEvents();
        }
    }
}
