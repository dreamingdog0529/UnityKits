using System;

namespace UnityKits.Foundation.StateMachines
{
    public abstract class State<TEvent>
        where TEvent : struct, Enum
    {
        public virtual bool CanEnter()
        {
            return true;
        }

        public virtual void OnEnter() { }

        public virtual void OnTick(float deltaTime) { }

        public virtual void OnExit() { }
    }
}
