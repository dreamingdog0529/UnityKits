using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace UnityKits.Navigation.Tests.EditMode
{
    public sealed class FakeSceneState
    {
        public int Value { get; set; }
    }

    public sealed class FakeSceneHandler : SceneHandler<FakeSceneState>
    {
        public List<SceneEnterContext> EnterContexts { get; } = new();

        public List<FakeSceneState?> RestoredStates { get; } = new();

        public List<SceneExitContext> ExitContexts { get; } = new();

        public int CaptureCount { get; private set; }

        public FakeSceneState? StateToCapture { get; set; }

        public BackHandling BackInputToReturn { get; set; } = BackHandling.Propagate;

        public Exception? EnterException { get; set; }

        public Exception? ExitException { get; set; }

        public Func<UniTask>? EnterHook { get; set; }

        public Func<UniTask>? ExitHook { get; set; }

        public Func<UniTask<BackHandling>>? BackInputHook { get; set; }

        protected override async UniTask OnEnterAsync(SceneEnterContext context, FakeSceneState? restoredState, CancellationToken cancellationToken)
        {
            EnterContexts.Add(context);
            RestoredStates.Add(restoredState);
            if (EnterHook is not null)
                await EnterHook();
            if (EnterException is not null)
                throw EnterException;
        }

        protected override FakeSceneState? CaptureState()
        {
            CaptureCount++;
            return StateToCapture;
        }

        public override async UniTask OnExitAsync(SceneExitContext context, CancellationToken cancellationToken)
        {
            ExitContexts.Add(context);
            if (ExitHook is not null)
                await ExitHook();
            if (ExitException is not null)
                throw ExitException;
        }

        public override UniTask<BackHandling> OnBackAsync(CancellationToken cancellationToken) => BackInputHook is not null ? BackInputHook() : UniTask.FromResult(BackInputToReturn);
    }
}
