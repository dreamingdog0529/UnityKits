using System;
using System.Collections.Generic;

namespace UnityKits.Foundation.StateMachines
{
    // ライフサイクルコールバックの中から Send / Tick / ForceState を呼び返すことは想定しない
    public sealed class StateMachine<TEvent>
        where TEvent : struct, Enum
    {
        private readonly HashSet<State<TEvent>> _states = new HashSet<State<TEvent>>();

        private readonly Dictionary<(State<TEvent>, TEvent), List<EventTransition>> _eventTransitions = new Dictionary<(State<TEvent>, TEvent), List<EventTransition>>();

        private readonly Dictionary<State<TEvent>, List<GuardedTransition>> _guardedTransitions = new Dictionary<State<TEvent>, List<GuardedTransition>>();

        private State<TEvent>? _currentState;

        public bool IsStarted => _currentState != null;

        public State<TEvent> CurrentState
        {
            get
            {
                EnsureStarted();
                return _currentState!;
            }
        }

        public State<TEvent>? PreviousState { get; private set; }

        public void AddState(State<TEvent> state)
        {
            Throw.IfArgumentNull(state);

            if (!_states.Add(state))
            {
                throw new InvalidOperationException("The state is already registered.");
            }
        }

        public void AddTransition(State<TEvent> from, TEvent evt, State<TEvent> to, Func<bool>? guard = null)
        {
            EnsureRegistered(from);
            EnsureRegistered(to);

            (State<TEvent>, TEvent) key = (from, evt);
            if (!_eventTransitions.TryGetValue(key, out List<EventTransition> transitions))
            {
                transitions = new List<EventTransition>();
                _eventTransitions[key] = transitions;
            }

            transitions.Add(new EventTransition(to, guard));
        }

        public void AddTransition(State<TEvent> from, State<TEvent> to, Func<bool> condition)
        {
            Throw.IfArgumentNull(condition);
            EnsureRegistered(from);
            EnsureRegistered(to);

            if (!_guardedTransitions.TryGetValue(from, out List<GuardedTransition> transitions))
            {
                transitions = new List<GuardedTransition>();
                _guardedTransitions[from] = transitions;
            }

            transitions.Add(new GuardedTransition(to, condition));
        }

        public void Start(State<TEvent> initialState)
        {
            Throw.IfArgumentNull(initialState);

            if (IsStarted)
            {
                throw new InvalidOperationException("The state machine has already been started.");
            }

            EnsureRegistered(initialState);

            _currentState = initialState;
            initialState.OnEnter();
        }

        public bool Send(TEvent evt)
        {
            EnsureStarted();

            if (!_eventTransitions.TryGetValue((CurrentState, evt), out List<EventTransition> transitions))
            {
                return false;
            }

            foreach (EventTransition transition in transitions)
            {
                if (transition.Guard != null && !transition.Guard())
                {
                    continue;
                }

                if (!transition.To.CanEnter())
                {
                    continue;
                }

                ChangeState(transition.To);
                return true;
            }

            return false;
        }

        public void Tick(float deltaTime)
        {
            EnsureStarted();

            if (_guardedTransitions.TryGetValue(CurrentState, out List<GuardedTransition> transitions))
            {
                foreach (GuardedTransition transition in transitions)
                {
                    if (!transition.Condition())
                    {
                        continue;
                    }

                    if (!transition.To.CanEnter())
                    {
                        continue;
                    }

                    ChangeState(transition.To);
                    return;
                }
            }

            CurrentState.OnTick(deltaTime);
        }

        public void ForceState(State<TEvent> state)
        {
            Throw.IfArgumentNull(state);
            EnsureStarted();
            EnsureRegistered(state);

            if (ReferenceEquals(state, CurrentState))
            {
                return;
            }

            ChangeState(state);
        }

        private void ChangeState(State<TEvent> target)
        {
            State<TEvent> current = CurrentState;
            PreviousState = current;

            current.OnExit();
            _currentState = target;
            target.OnEnter();
        }

        private void EnsureRegistered(State<TEvent> state)
        {
            Throw.IfArgumentNull(state);

            if (!_states.Contains(state))
            {
                throw new InvalidOperationException("The state is not registered with this machine.");
            }
        }

        private void EnsureStarted()
        {
            if (!IsStarted)
            {
                throw new InvalidOperationException("The state machine has not been started.");
            }
        }

        private readonly struct EventTransition
        {
            public EventTransition(State<TEvent> to, Func<bool>? guard)
            {
                To = to;
                Guard = guard;
            }

            public State<TEvent> To { get; }

            public Func<bool>? Guard { get; }
        }

        private readonly struct GuardedTransition
        {
            public GuardedTransition(State<TEvent> to, Func<bool> condition)
            {
                To = to;
                Condition = condition;
            }

            public State<TEvent> To { get; }

            public Func<bool> Condition { get; }
        }
    }
}
