using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityKits.Foundation.StateMachines;

namespace UnityKits.Foundation.StateMachines.Tests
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

        private static (StateMachine<TestEvent> Machine, RecordingState A, RecordingState B) CreateFlat(List<string> log)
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
            var lambda = new LambdaState<TestEvent>(onEnter: () => log.Add("enter"), onTick: _ => log.Add("tick"), onExit: () => log.Add("exit"));
            var other = new RecordingState("B", log);
            machine.AddState(lambda);
            machine.AddState(other);

            machine.Start(lambda);
            machine.Tick(0.1f);
            machine.ForceState(other);

            Assert.That(string.Join(";", log), Is.EqualTo("enter;tick;exit;B:enter"));
        }
    }
}
