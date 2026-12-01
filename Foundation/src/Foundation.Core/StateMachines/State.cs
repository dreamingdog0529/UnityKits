using System;
using System.Collections.Generic;

namespace Foundation.StateMachines
{
    /// <summary>
    /// ステートマシンの状態。子ステートを持たせると階層になる。
    /// 子の登録と初期子の指定は <see cref="StateMachine{TEvent}.AddState"/> で行う。
    /// </summary>
    /// <typeparam name="TEvent">遷移の引き金になるイベントの型。</typeparam>
    public abstract class State<TEvent>
        where TEvent : struct, Enum
    {
        private readonly List<State<TEvent>> _children = new List<State<TEvent>>();

        /// <summary>親ステート。ルートのステートでは null。</summary>
        public State<TEvent>? Parent { get; internal set; }

        /// <summary>子ステートの一覧。登録した順。</summary>
        public IReadOnlyList<State<TEvent>> Children => _children;

        /// <summary>このステートへ入ったときに最初に有効になる子。子が無ければ null。</summary>
        public State<TEvent>? InitialChild { get; internal set; }

        internal List<State<TEvent>> ChildList => _children;

        /// <summary>このステートへ遷移してよいか。false を返すと遷移は起きない。</summary>
        public virtual bool CanEnter()
        {
            return true;
        }

        /// <summary>このステートが有効になったとき。</summary>
        public virtual void OnEnter() { }

        /// <summary>有効な間、毎回の <see cref="StateMachine{TEvent}.Tick"/> で呼ばれる。</summary>
        public virtual void OnTick(float deltaTime) { }

        /// <summary>このステートが無効になったとき。</summary>
        public virtual void OnExit() { }
    }
}
