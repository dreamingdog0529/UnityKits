using System;

namespace Foundation.StateMachines
{
    /// <summary>
    /// デリゲートで挙動を渡すステート。小さな状態をクラスにせず済ませるためのもの。
    /// 渡さなかったコールバックは無効（<see cref="State{TEvent}.CanEnter"/> だけは true 扱い）。
    /// </summary>
    /// <typeparam name="TEvent">遷移の引き金になるイベントの型。</typeparam>
    public sealed class LambdaState<TEvent> : State<TEvent>
        where TEvent : struct, Enum
    {
        private readonly Action? _onEnter;
        private readonly Action<float>? _onTick;
        private readonly Action? _onExit;
        private readonly Func<bool>? _canEnter;

        public LambdaState(
            Action? onEnter = null,
            Action<float>? onTick = null,
            Action? onExit = null,
            Func<bool>? canEnter = null
        )
        {
            _onEnter = onEnter;
            _onTick = onTick;
            _onExit = onExit;
            _canEnter = canEnter;
        }

        public override bool CanEnter()
        {
            return _canEnter?.Invoke() ?? true;
        }

        public override void OnEnter()
        {
            _onEnter?.Invoke();
        }

        public override void OnTick(float deltaTime)
        {
            _onTick?.Invoke(deltaTime);
        }

        public override void OnExit()
        {
            _onExit?.Invoke();
        }
    }
}
