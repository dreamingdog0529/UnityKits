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

        private readonly List<State<TEvent>> _activePath = new List<State<TEvent>>();
        private bool _isStarted;

        public bool IsStarted => _isStarted;

        public State<TEvent> CurrentState
        {
            get
            {
                EnsureStarted();
                return _activePath[_activePath.Count - 1];
            }
        }

        public State<TEvent>? PreviousState { get; private set; }

        public IReadOnlyList<State<TEvent>> ActivePath => _activePath;

        public void AddState(State<TEvent> state, State<TEvent>? parent = null, bool isInitialChild = false)
        {
            Throw.IfArgumentNull(state);

            if (_states.Contains(state))
            {
                throw new InvalidOperationException("The state is already registered.");
            }

            if (parent != null)
            {
                if (!_states.Contains(parent))
                {
                    throw new InvalidOperationException("The parent state is not registered.");
                }

                state.Parent = parent;
                parent.ChildList.Add(state);

                if (isInitialChild || parent.InitialChild == null)
                {
                    parent.InitialChild = state;
                }
            }

            _states.Add(state);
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

            if (_isStarted)
            {
                throw new InvalidOperationException("The state machine has already been started.");
            }

            EnsureRegistered(initialState);

            _isStarted = true;
            _activePath.AddRange(BuildPath(initialState));

            foreach (State<TEvent> state in _activePath)
            {
                state.OnEnter();
            }
        }

        public bool Send(TEvent evt)
        {
            EnsureStarted();

            for (int i = _activePath.Count - 1; i >= 0; i--)
            {
                State<TEvent> source = _activePath[i];
                if (!_eventTransitions.TryGetValue((source, evt), out List<EventTransition> transitions))
                {
                    continue;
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
            }

            return false;
        }

        public void Tick(float deltaTime)
        {
            EnsureStarted();

            for (int i = _activePath.Count - 1; i >= 0; i--)
            {
                State<TEvent> source = _activePath[i];
                if (!_guardedTransitions.TryGetValue(source, out List<GuardedTransition> transitions))
                {
                    continue;
                }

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

            foreach (State<TEvent> state in _activePath)
            {
                state.OnTick(deltaTime);
            }
        }

        public void ForceState(State<TEvent> state)
        {
            Throw.IfArgumentNull(state);
            EnsureStarted();
            EnsureRegistered(state);

            List<State<TEvent>> newPath = BuildPath(state);
            if (PathsEqual(newPath, _activePath))
            {
                return;
            }

            ChangeState(state, newPath);
        }

        private static bool PathsEqual(List<State<TEvent>> left, List<State<TEvent>> right)
        {
            if (left.Count != right.Count)
            {
                return false;
            }

            for (int i = 0; i < left.Count; i++)
            {
                if (!ReferenceEquals(left[i], right[i]))
                {
                    return false;
                }
            }

            return true;
        }

        private void ChangeState(State<TEvent> target)
        {
            ChangeState(target, BuildPath(target));
        }

        private void ChangeState(State<TEvent> target, List<State<TEvent>> newPath)
        {
            State<TEvent> currentLeaf = CurrentState;
            PreviousState = currentLeaf;

            // 自分自身への遷移は、末端だけを抜けて入り直す。ただし解決した経路が
            // 現在と違う場合（開始後に初期子が増えた等）は通常の遷移として扱う。
            if (ReferenceEquals(target, currentLeaf) && PathsEqual(newPath, _activePath))
            {
                currentLeaf.OnExit();
                currentLeaf.OnEnter();
                return;
            }

            // 共通部分は「遷移先そのものまでの経路」とだけ比べる。初期子の連なりまで
            // 含めて比べると、初期子からその親への遷移で、抜け・入りが丸ごと消えてしまう。
            int explicitLength = 0;
            for (State<TEvent>? state = target; state != null; state = state.Parent)
            {
                explicitLength++;
            }

            int commonLength = 0;
            while (commonLength < _activePath.Count && commonLength < explicitLength && ReferenceEquals(_activePath[commonLength], newPath[commonLength]))
            {
                commonLength++;
            }

            for (int i = _activePath.Count - 1; i >= commonLength; i--)
            {
                _activePath[i].OnExit();
            }

            _activePath.Clear();
            _activePath.AddRange(newPath);

            for (int i = commonLength; i < newPath.Count; i++)
            {
                newPath[i].OnEnter();
            }
        }

        private static List<State<TEvent>> BuildPath(State<TEvent> target)
        {
            var path = new List<State<TEvent>>();
            var ancestors = new Stack<State<TEvent>>();

            for (State<TEvent>? state = target; state != null; state = state.Parent)
            {
                ancestors.Push(state);
            }

            while (ancestors.Count > 0)
            {
                path.Add(ancestors.Pop());
            }

            State<TEvent> leaf = target;
            while (leaf.InitialChild != null)
            {
                leaf = leaf.InitialChild;
                path.Add(leaf);
            }

            return path;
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
            if (!_isStarted)
            {
                throw new InvalidOperationException("The state machine has not been started.");
            }
        }

        private readonly record struct EventTransition(State<TEvent> To, Func<bool>? Guard);

        private readonly record struct GuardedTransition(State<TEvent> To, Func<bool> Condition);
    }
}
