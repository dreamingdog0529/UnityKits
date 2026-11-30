using System;
using SignalRouter.AdapterSdk;
using SignalRouter.Contracts;
using SignalRouter.Kernel;
using SignalRouter.Replay;

namespace SignalRouter.ReferenceAdapter
{
    public sealed class ReferenceReplayEnvironmentFactory : IReplayEnvironmentFactory
    {
        public IReplayEnvironment Create(RecordingOpened opened, IEvidenceCoordinator evidence)
        {
            if (opened == null)
            {
                throw new ArgumentNullException(nameof(opened));
            }

            if (evidence == null)
            {
                throw new ArgumentNullException(nameof(evidence));
            }

            return new ReferenceReplayEnvironment(
                ReferenceAdapterHost.Create(decorateExecutor: null, evidence)
            );
        }

        private sealed class ReferenceReplayEnvironment : IReplayEnvironment
        {
            private readonly ReferenceAdapterHost _host;

            internal ReferenceReplayEnvironment(ReferenceAdapterHost host)
            {
                this._host = host;
            }

            public KernelRuntime Runtime => _host.Runtime;

            public bool Advance()
            {
                // フレームフェーズ制のワールドが正直に支えられる一番細かい粒度は、フレーム
                // まるごと1つです。効果が適用されるのはフレームのフックのところだけで、
                // pump のターンの間で起きることはありません。アイドルの契約も守られます。残りの仕事を
                // 見なかったフレームは false を返すので、ドライバーの猶予ウィンドウがカウントダウンを
                // 数えられるようになります。ステップ上限まで空回りすることはありません。
                _host.PumpHost.DriveFrames(1);
                return _host.PumpHost.LastFrameHadWork;
            }

            public void AdvanceAdmissionOnly()
            {
                // 素の1ターンだけの pump です。admission はカーネルの仕事なので、フレームの
                // フックは走らず、効果が始まることもありません。単調時計は動きません
                // （カーネルの要件は非減少であることだけです）。論理時計はホストの今の
                // 読み取り値をそのまま出し直します。
                _host.Runtime.Pump(
                    new PumpBudget(1, long.MaxValue, _host.PumpHost.LogicalNow, FramePhase.Update)
                );
            }

            public void Dispose() => _host.TearDown();
        }
    }
}
