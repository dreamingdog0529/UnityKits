using System;
using System.Collections.Generic;

namespace Foundation.StateMachines
{
    /// <summary>
    /// 階層つきのステートマシン。
    /// 遷移は 2 種類ある。イベントで発火する遷移（<see cref="Send"/>）と、
    /// 条件を毎回評価する遷移（<see cref="Tick"/>）。
    /// どちらの遷移も、有効な末端のステートから祖先へ向けて探すので、
    /// 子が扱わないイベントや条件は親が引き受けられる。
    /// 遷移すると、現在の末端から共通の祖先までの間だけを抜け、
    /// 遷移先とその初期子の連なりへ入る。
    /// </summary>
    /// <typeparam name="TEvent">遷移の引き金になるイベントの型。</typeparam>
    public sealed class StateMachine<TEvent>
        where TEvent : struct, Enum
    {
        private readonly HashSet<State<TEvent>> _states = new HashSet<State<TEvent>>();

        private readonly Dictionary<
            (State<TEvent>, TEvent),
            List<EventTransition>
        > _eventTransitions = new Dictionary<(State<TEvent>, TEvent), List<EventTransition>>();

        private readonly Dictionary<State<TEvent>, List<GuardedTransition>> _guardedTransitions =
            new Dictionary<State<TEvent>, List<GuardedTransition>>();

        private readonly List<State<TEvent>> _activePath = new List<State<TEvent>>();
        private bool _isStarted;

        public bool IsStarted => _isStarted;

        /// <summary>現在有効な末端のステート。</summary>
        public State<TEvent> CurrentState
        {
            get
            {
                EnsureStarted();
                return _activePath[_activePath.Count - 1];
            }
        }

        /// <summary>直前の末端のステート。まだ遷移していなければ null。</summary>
        public State<TEvent>? PreviousState { get; private set; }

        /// <summary>有効なステートの連なり（ルートから末端まで）。</summary>
        public IReadOnlyList<State<TEvent>> ActivePath => _activePath;

        /// <summary>
        /// ステートを登録する。親を指定すると子ステートになる（親は先に登録しておく）。
        /// 最初に登録した子が初期子になり、<paramref name="isInitialChild"/> を付けた子が優先される。
        /// </summary>
        public void AddState(
            State<TEvent> state,
            State<TEvent>? parent = null,
            bool isInitialChild = false
        )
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

        /// <summary>
        /// イベントで発火する遷移を登録する。<paramref name="guard"/> が false を返す間は発火しない。
        /// </summary>
        public void AddTransition(
            State<TEvent> from,
            TEvent evt,
            State<TEvent> to,
            Func<bool>? guard = null
        )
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

        /// <summary>
        /// <see cref="Tick"/> のたびに <paramref name="condition"/> を評価し、
        /// true なら発火する遷移を登録する。
        /// </summary>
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

        /// <summary>
        /// 初期ステートとその初期子の連なりを有効にして開始する。開始は 1 回だけ。
        /// </summary>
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

        /// <summary>
        /// イベントを送る。有効な末端から祖先へ向けて、そのイベントの遷移を探す。
        /// 遷移先の <see cref="State{TEvent}.CanEnter"/> が false の遷移は飛ばす。
        /// 遷移が起きたら true、どこも扱わなければ false。
        /// </summary>
        public bool Send(TEvent evt)
        {
            EnsureStarted();

            for (int i = _activePath.Count - 1; i >= 0; i--)
            {
                State<TEvent> source = _activePath[i];
                if (
                    !_eventTransitions.TryGetValue(
                        (source, evt),
                        out List<EventTransition> transitions
                    )
                )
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

        /// <summary>
        /// 条件つき遷移を末端から祖先へ評価し、最初に発火した 1 件だけを実行する。
        /// 遷移が無ければ、有効な連なりの各ステートを外側から順に
        /// <see cref="State{TEvent}.OnTick"/> する。
        /// </summary>
        public void Tick(float deltaTime)
        {
            EnsureStarted();

            for (int i = _activePath.Count - 1; i >= 0; i--)
            {
                State<TEvent> source = _activePath[i];
                if (
                    !_guardedTransitions.TryGetValue(
                        source,
                        out List<GuardedTransition> transitions
                    )
                )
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

        /// <summary>
        /// 条件やイベントを介さず、ただちに遷移する。
        /// 解決した末端が現在の末端と同じなら何もしない。
        /// </summary>
        public void ForceState(State<TEvent> state)
        {
            Throw.IfArgumentNull(state);
            EnsureStarted();
            EnsureRegistered(state);

            List<State<TEvent>> newPath = BuildPath(state);
            if (ReferenceEquals(newPath[newPath.Count - 1], CurrentState))
            {
                return;
            }

            ChangeState(state, newPath);
        }

        private void ChangeState(State<TEvent> target)
        {
            ChangeState(target, BuildPath(target));
        }

        private void ChangeState(State<TEvent> target, List<State<TEvent>> newPath)
        {
            State<TEvent> currentLeaf = CurrentState;
            PreviousState = currentLeaf;

            // 自分自身への遷移は、末端だけを抜けて入り直す。
            if (ReferenceEquals(target, currentLeaf))
            {
                currentLeaf.OnExit();
                currentLeaf.OnEnter();
                return;
            }

            int commonLength = 0;
            while (
                commonLength < _activePath.Count
                && commonLength < newPath.Count
                && ReferenceEquals(_activePath[commonLength], newPath[commonLength])
            )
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
                throw new InvalidOperationException(
                    "The state is not registered with this machine."
                );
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
