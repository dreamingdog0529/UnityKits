using R3;

namespace UnityKits.Foundation.Time
{
    public interface ITimeChannelState
    {
        TimeChannel? Parent { get; }

        ReadOnlyReactiveProperty<float> Scale { get; }

        ReadOnlyReactiveProperty<float> EffectiveScale { get; }

        ReadOnlyReactiveProperty<bool> IsPaused { get; }

        ReadOnlyReactiveProperty<float> DeltaTime { get; }

        ReadOnlyReactiveProperty<float> ElapsedTime { get; }

        void SetScale(float scale);

        void SetPaused(bool paused);
    }

    // Unity の Time.timeScale には触れず、Time.unscaledDeltaTime を入力としてチャンネルごとの倍率と停止を適用する
    public interface ITimeService
    {
        ReadOnlyReactiveProperty<bool> IsGloballyPaused { get; }

        ITimeChannelState GetChannel(TimeChannel channel);

        ITimeChannelState CreateChannel(TimeChannel channel, TimeChannel parent);

        float GetDeltaTime(TimeChannel channel);

        void PauseAll();

        void ResumeAll();

        void Tick(float unscaledDeltaTime);

        void StepFrame(float deltaTime);
    }
}
