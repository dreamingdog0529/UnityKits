using System;
using System.Collections.Generic;

namespace UnityKits.Foundation.StateMachines
{
    public abstract class State<TEvent>
        where TEvent : struct, Enum
    {
        private readonly List<State<TEvent>> _children = new List<State<TEvent>>();

        public State<TEvent>? Parent { get; internal set; }

        public IReadOnlyList<State<TEvent>> Children => _children;

        public State<TEvent>? InitialChild { get; internal set; }

        internal List<State<TEvent>> ChildList => _children;

        public virtual bool CanEnter()
        {
            return true;
        }

        public virtual void OnEnter() { }

        public virtual void OnTick(float deltaTime) { }

        public virtual void OnExit() { }
    }
}
