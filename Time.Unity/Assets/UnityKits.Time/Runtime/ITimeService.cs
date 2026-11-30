using R3;

namespace UnityKits.Time
{

    /// <summary>
    /// 1つのチャンネルの時間の状態。デルタと経過時間は、チャンネルの倍率と停止状態、
    /// 親チャンネルの影響、および全体停止を反映した調整済みの値。
    /// </summary>
    public interface ITimeChannelState
    {
        TimeChannel? Parent { get; }

        ReadOnlyReactiveProperty<float> Scale { get; }

        /// <summary>
        /// 自分から親へたどった倍率の掛け算である実効倍率。
        /// 途中のチャンネルが停止中の場合は0になる。自分の倍率は <see cref="Scale"/> を見る
        /// </summary>
        ReadOnlyReactiveProperty<float> EffectiveScale { get; }

        ReadOnlyReactiveProperty<bool> IsPaused { get; }

        ReadOnlyReactiveProperty<float> DeltaTime { get; }

        ReadOnlyReactiveProperty<float> ElapsedTime { get; }

        void SetScale(float scale);

        /// <summary>子チャンネルも実効的に止まる</summary>
        void SetPaused(bool paused);
    }

    /// <summary>
    /// ゲーム内の時間の流れを、アプリ側が定義したチャンネル（カテゴリ）ごとに管理する
    /// サービス。Unity の Time.timeScale には触れず、Time.unscaledDeltaTime を入力として
    /// チャンネルごとの倍率・停止を適用したデルタを配る。
    /// </summary>
    public interface ITimeService
    {
        ReadOnlyReactiveProperty<bool> IsGloballyPaused { get; }

        ITimeChannelState GetChannel(TimeChannel channel);

        ITimeChannelState CreateChannel(TimeChannel channel, TimeChannel parent);

        float GetDeltaTime(TimeChannel channel);

        /// <summary>各チャンネルの個別状態は保持される</summary>
        void PauseAll();

        void ResumeAll();

        void Tick(float unscaledDeltaTime);

        void StepFrame(float deltaTime);
    }
}
