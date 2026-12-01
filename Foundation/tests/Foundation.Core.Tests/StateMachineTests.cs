using System;
using System.Collections.Generic;
using Foundation.StateMachines;
using NUnit.Framework;

namespace Foundation.Tests
{
    [TestFixture]
    public class StateMachineTests
    {
        private enum TestEvent
        {
            Begin,
            End,
            Reset,
        }

        private sealed class RecordingState : State<TestEvent>
        {
            private readonly List<string> _log;
            private readonly string _name;

            public RecordingState(string name, List<string> log)
            {
                _name = name;
                _log = log;
            }

            public bool CanEnterValue { get; set; } = true;

            public override bool CanEnter()
            {
                return CanEnterValue;
            }

            public override void OnEnter()
            {
                _log.Add(_name + ":enter");
            }

            public override void OnTick(float deltaTime)
            {
                _log.Add(_name + ":tick");
            }

            public override void OnExit()
            {
                _log.Add(_name + ":exit");
            }
        }

        private static (
            StateMachine<TestEvent> Machine,
            RecordingState A,
            RecordingState B
        ) CreateFlat(List<string> log)
        {
            var machine = new StateMachine<TestEvent>();
            var a = new RecordingState("A", log);
            var b = new RecordingState("B", log);
            machine.AddState(a);
            machine.AddState(b);
            return (machine, a, b);
        }

        [Test]
        public void StartEntersInitialState()
        {
            var log = new List<string>();
            (StateMachine<TestEvent> machine, RecordingState a, _) = CreateFlat(log);

            machine.Start(a);

            Assert.That(machine.CurrentState, Is.SameAs(a));
            Assert.That(string.Join(";", log), Is.EqualTo("A:enter"));
            Assert.That(machine.PreviousState, Is.Null);
        }

        [Test]
        public void StartTwiceThrows()
        {
            var log = new List<string>();
            (StateMachine<TestEvent> machine, RecordingState a, _) = CreateFlat(log);
            machine.Start(a);

            Assert.Throws<InvalidOperationException>(() => machine.Start(a));
        }

        [Test]
        public void UseBeforeStartThrows()
        {
            var log = new List<string>();
            (StateMachine<TestEvent> machine, _, _) = CreateFlat(log);

            Assert.Throws<InvalidOperationException>(() => machine.Send(TestEvent.Begin));
            Assert.Throws<InvalidOperationException>(() => machine.Tick(0.1f));
            Assert.Throws<InvalidOperationException>(() => _ = machine.CurrentState);
        }

        [Test]
        public void StartWithUnregisteredStateThrows()
        {
            var log = new List<string>();
            (StateMachine<TestEvent> machine, _, _) = CreateFlat(log);
            var stranger = new RecordingState("X", log);

            Assert.Throws<InvalidOperationException>(() => machine.Start(stranger));
        }

        [Test]
        public void AddingSameStateTwiceThrows()
        {
            var log = new List<string>();
            (StateMachine<TestEvent> machine, RecordingState a, _) = CreateFlat(log);

            Assert.Throws<InvalidOperationException>(() => machine.AddState(a));
        }

        [Test]
        public void EventTransitionMovesAndRecordsPrevious()
        {
            var log = new List<string>();
            (StateMachine<TestEvent> machine, RecordingState a, RecordingState b) = CreateFlat(log);
            machine.AddTransition(a, TestEvent.Begin, b);
            machine.Start(a);
            log.Clear();

            bool handled = machine.Send(TestEvent.Begin);

            Assert.That(handled, Is.True);
            Assert.That(machine.CurrentState, Is.SameAs(b));
            Assert.That(machine.PreviousState, Is.SameAs(a));
            Assert.That(string.Join(";", log), Is.EqualTo("A:exit;B:enter"));
        }

        [Test]
        public void UnhandledEventReturnsFalseAndChangesNothing()
        {
            var log = new List<string>();
            (StateMachine<TestEvent> machine, RecordingState a, _) = CreateFlat(log);
            machine.Start(a);
            log.Clear();

            bool handled = machine.Send(TestEvent.End);

            Assert.That(handled, Is.False);
            Assert.That(machine.CurrentState, Is.SameAs(a));
            Assert.That(log, Is.Empty);
        }

        [Test]
        public void GuardBlocksEventTransition()
        {
            var log = new List<string>();
            (StateMachine<TestEvent> machine, RecordingState a, RecordingState b) = CreateFlat(log);
            bool allowed = false;
            machine.AddTransition(a, TestEvent.Begin, b, () => allowed);
            machine.Start(a);

            Assert.That(machine.Send(TestEvent.Begin), Is.False);
            Assert.That(machine.CurrentState, Is.SameAs(a));

            allowed = true;
            Assert.That(machine.Send(TestEvent.Begin), Is.True);
            Assert.That(machine.CurrentState, Is.SameAs(b));
        }

        [Test]
        public void CanEnterFalseBlocksEventTransition()
        {
            var log = new List<string>();
            (StateMachine<TestEvent> machine, RecordingState a, RecordingState b) = CreateFlat(log);
            b.CanEnterValue = false;
            machine.AddTransition(a, TestEvent.Begin, b);
            machine.Start(a);

            Assert.That(machine.Send(TestEvent.Begin), Is.False);
            Assert.That(machine.CurrentState, Is.SameAs(a));
        }

        [Test]
        public void GuardedTransitionFiresOnTickInsteadOfOnTickCallback()
        {
            var log = new List<string>();
            (StateMachine<TestEvent> machine, RecordingState a, RecordingState b) = CreateFlat(log);
            bool ready = false;
            machine.AddTransition(a, b, () => ready);
            machine.Start(a);
            log.Clear();

            machine.Tick(0.1f);
            Assert.That(string.Join(";", log), Is.EqualTo("A:tick"));

            ready = true;
            log.Clear();
            machine.Tick(0.1f);
            Assert.That(machine.CurrentState, Is.SameAs(b));
            Assert.That(string.Join(";", log), Is.EqualTo("A:exit;B:enter"));
        }

        [Test]
        public void SelfTransitionReentersTheState()
        {
            var log = new List<string>();
            (StateMachine<TestEvent> machine, RecordingState a, _) = CreateFlat(log);
            machine.AddTransition(a, TestEvent.Reset, a);
            machine.Start(a);
            log.Clear();

            Assert.That(machine.Send(TestEvent.Reset), Is.True);
            Assert.That(string.Join(";", log), Is.EqualTo("A:exit;A:enter"));
        }

        [Test]
        public void ForceStateMovesImmediately()
        {
            var log = new List<string>();
            (StateMachine<TestEvent> machine, RecordingState a, RecordingState b) = CreateFlat(log);
            machine.Start(a);
            log.Clear();

            machine.ForceState(b);

            Assert.That(machine.CurrentState, Is.SameAs(b));
            Assert.That(string.Join(";", log), Is.EqualTo("A:exit;B:enter"));
        }

        [Test]
        public void ForceStateToCurrentIsNoOp()
        {
            var log = new List<string>();
            (StateMachine<TestEvent> machine, RecordingState a, _) = CreateFlat(log);
            machine.Start(a);
            log.Clear();

            machine.ForceState(a);

            Assert.That(log, Is.Empty);
        }

        [Test]
        public void LambdaStateInvokesDelegates()
        {
            var log = new List<string>();
            var machine = new StateMachine<TestEvent>();
            var lambda = new LambdaState<TestEvent>(
                onEnter: () => log.Add("enter"),
                onTick: _ => log.Add("tick"),
                onExit: () => log.Add("exit")
            );
            var other = new RecordingState("B", log);
            machine.AddState(lambda);
            machine.AddState(other);

            machine.Start(lambda);
            machine.Tick(0.1f);
            machine.ForceState(other);

            Assert.That(string.Join(";", log), Is.EqualTo("enter;tick;exit;B:enter"));
        }
    }

    [TestFixture]
    public class HierarchicalStateMachineTests
    {
        private enum TestEvent
        {
            Swap,
            Leave,
            Enter,
        }

        private sealed class RecordingState : State<TestEvent>
        {
            private readonly List<string> _log;
            private readonly string _name;

            public RecordingState(string name, List<string> log)
            {
                _name = name;
                _log = log;
            }

            public override void OnEnter()
            {
                _log.Add(_name + ":enter");
            }

            public override void OnTick(float deltaTime)
            {
                _log.Add(_name + ":tick");
            }

            public override void OnExit()
            {
                _log.Add(_name + ":exit");
            }
        }

        // P (children A=initial, B) and Q (child C=initial)
        private sealed class Tree
        {
            public Tree(List<string> log)
            {
                Machine = new StateMachine<TestEvent>();
                P = new RecordingState("P", log);
                Q = new RecordingState("Q", log);
                A = new RecordingState("A", log);
                B = new RecordingState("B", log);
                C = new RecordingState("C", log);
                Machine.AddState(P);
                Machine.AddState(Q);
                Machine.AddState(A, P);
                Machine.AddState(B, P);
                Machine.AddState(C, Q);
            }

            public StateMachine<TestEvent> Machine { get; }

            public RecordingState P { get; }

            public RecordingState Q { get; }

            public RecordingState A { get; }

            public RecordingState B { get; }

            public RecordingState C { get; }
        }

        [Test]
        public void StartEntersInitialChildChain()
        {
            var log = new List<string>();
            var tree = new Tree(log);

            tree.Machine.Start(tree.P);

            Assert.That(tree.Machine.CurrentState, Is.SameAs(tree.A));
            Assert.That(tree.Machine.ActivePath.Count, Is.EqualTo(2));
            Assert.That(tree.Machine.ActivePath[0], Is.SameAs(tree.P));
            Assert.That(tree.Machine.ActivePath[1], Is.SameAs(tree.A));
            Assert.That(string.Join(";", log), Is.EqualTo("P:enter;A:enter"));
        }

        [Test]
        public void ChildTransitionKeepsParentActive()
        {
            var log = new List<string>();
            var tree = new Tree(log);
            tree.Machine.AddTransition(tree.A, TestEvent.Swap, tree.B);
            tree.Machine.Start(tree.P);
            log.Clear();

            Assert.That(tree.Machine.Send(TestEvent.Swap), Is.True);

            Assert.That(tree.Machine.CurrentState, Is.SameAs(tree.B));
            Assert.That(string.Join(";", log), Is.EqualTo("A:exit;B:enter"));
        }

        [Test]
        public void EventFallsBackToParentWhenChildDoesNotHandleIt()
        {
            var log = new List<string>();
            var tree = new Tree(log);
            tree.Machine.AddTransition(tree.P, TestEvent.Leave, tree.Q);
            tree.Machine.Start(tree.P);
            log.Clear();

            Assert.That(tree.Machine.Send(TestEvent.Leave), Is.True);

            Assert.That(tree.Machine.CurrentState, Is.SameAs(tree.C));
            Assert.That(string.Join(";", log), Is.EqualTo("A:exit;P:exit;Q:enter;C:enter"));
        }

        [Test]
        public void ChildTransitionWinsOverParentTransitionForSameEvent()
        {
            var log = new List<string>();
            var tree = new Tree(log);
            tree.Machine.AddTransition(tree.P, TestEvent.Swap, tree.Q);
            tree.Machine.AddTransition(tree.A, TestEvent.Swap, tree.B);
            tree.Machine.Start(tree.P);
            log.Clear();

            Assert.That(tree.Machine.Send(TestEvent.Swap), Is.True);
            Assert.That(tree.Machine.CurrentState, Is.SameAs(tree.B));
        }

        [Test]
        public void GuardedTransitionOnParentFiresFromChild()
        {
            var log = new List<string>();
            var tree = new Tree(log);
            bool ready = true;
            tree.Machine.AddTransition(tree.P, tree.Q, () => ready);
            tree.Machine.Start(tree.P);
            log.Clear();

            tree.Machine.Tick(0.1f);

            Assert.That(tree.Machine.CurrentState, Is.SameAs(tree.C));
            Assert.That(string.Join(";", log), Is.EqualTo("A:exit;P:exit;Q:enter;C:enter"));
        }

        [Test]
        public void TickRunsAlongActivePathOutermostFirst()
        {
            var log = new List<string>();
            var tree = new Tree(log);
            tree.Machine.Start(tree.P);
            log.Clear();

            tree.Machine.Tick(0.1f);

            Assert.That(string.Join(";", log), Is.EqualTo("P:tick;A:tick"));
        }

        [Test]
        public void TransitionToParentEntersItsInitialChild()
        {
            var log = new List<string>();
            var tree = new Tree(log);
            tree.Machine.AddTransition(tree.B, TestEvent.Enter, tree.P);
            tree.Machine.Start(tree.P);
            tree.Machine.ForceState(tree.B);
            log.Clear();

            Assert.That(tree.Machine.Send(TestEvent.Enter), Is.True);
            Assert.That(tree.Machine.CurrentState, Is.SameAs(tree.A));
            Assert.That(string.Join(";", log), Is.EqualTo("B:exit;A:enter"));
        }

        [Test]
        public void ForceStateAcrossBranchesExitsAndEntersThroughTheRoot()
        {
            var log = new List<string>();
            var tree = new Tree(log);
            tree.Machine.Start(tree.P);
            log.Clear();

            tree.Machine.ForceState(tree.C);

            Assert.That(tree.Machine.CurrentState, Is.SameAs(tree.C));
            Assert.That(tree.Machine.PreviousState, Is.SameAs(tree.A));
            Assert.That(string.Join(";", log), Is.EqualTo("A:exit;P:exit;Q:enter;C:enter"));
        }

        [Test]
        public void TransitionToActiveParentReentersInitialChild()
        {
            var log = new List<string>();
            var tree = new Tree(log);
            tree.Machine.AddTransition(tree.A, TestEvent.Enter, tree.P);
            tree.Machine.Start(tree.P);
            log.Clear();

            Assert.That(tree.Machine.Send(TestEvent.Enter), Is.True);

            Assert.That(tree.Machine.CurrentState, Is.SameAs(tree.A));
            Assert.That(string.Join(";", log), Is.EqualTo("A:exit;A:enter"));
        }

        [Test]
        public void ForceStateToActiveParentIsNoOp()
        {
            var log = new List<string>();
            var tree = new Tree(log);
            tree.Machine.Start(tree.P);
            log.Clear();

            tree.Machine.ForceState(tree.P);

            Assert.That(tree.Machine.CurrentState, Is.SameAs(tree.A));
            Assert.That(log, Is.Empty);
        }

        [Test]
        public void ChildRegisteredAfterStartIsEnteredByForceState()
        {
            var log = new List<string>();
            var machine = new StateMachine<TestEvent>();
            var parent = new RecordingState("P", log);
            var child = new RecordingState("A", log);
            machine.AddState(parent);
            machine.Start(parent);
            log.Clear();

            machine.AddState(child, parent);
            machine.ForceState(parent);

            Assert.That(machine.CurrentState, Is.SameAs(child));
            Assert.That(string.Join(";", log), Is.EqualTo("A:enter"));
        }

        [Test]
        public void ExplicitInitialChildIsUsed()
        {
            var log = new List<string>();
            var machine = new StateMachine<TestEvent>();
            var parent = new RecordingState("P", log);
            var first = new RecordingState("First", log);
            var second = new RecordingState("Second", log);
            machine.AddState(parent);
            machine.AddState(first, parent);
            machine.AddState(second, parent, isInitialChild: true);

            machine.Start(parent);

            Assert.That(machine.CurrentState, Is.SameAs(second));
        }

        [Test]
        public void DeepNestingEntersTheWholeChain()
        {
            var log = new List<string>();
            var machine = new StateMachine<TestEvent>();
            var root = new RecordingState("Root", log);
            var mid = new RecordingState("Mid", log);
            var leaf = new RecordingState("Leaf", log);
            machine.AddState(root);
            machine.AddState(mid, root);
            machine.AddState(leaf, mid);

            machine.Start(root);

            Assert.That(machine.CurrentState, Is.SameAs(leaf));
            Assert.That(string.Join(";", log), Is.EqualTo("Root:enter;Mid:enter;Leaf:enter"));

            log.Clear();
            Assert.That(machine.Send(TestEvent.Leave), Is.False);
            Assert.That(log, Is.Empty);
        }

        [Test]
        public void AddingChildBeforeParentThrows()
        {
            var log = new List<string>();
            var machine = new StateMachine<TestEvent>();
            var parent = new RecordingState("P", log);
            var child = new RecordingState("A", log);

            Assert.Throws<InvalidOperationException>(() => machine.AddState(child, parent));
        }
    }
}
