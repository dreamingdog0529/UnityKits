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

    public sealed class FakeSceneEntrypoint : SceneEntrypoint<FakeSceneState>
    {
        public List<SceneEnterContext> EnterContexts { get; } = new();

        public List<FakeSceneState?> RestoredStates { get; } = new();

        public List<SceneExitContext> ExitContexts { get; } = new();

        public int CaptureCount { get; private set; }

        public FakeSceneState? StateToCapture { get; set; }

        public BackInputResult BackInputToReturn { get; set; } = BackInputResult.GoBack;

        public Exception? EnterException { get; set; }

        public Exception? ExitException { get; set; }

        public Func<UniTask>? EnterHook { get; set; }

        public Func<UniTask>? ExitHook { get; set; }

        public Func<UniTask<BackInputResult>>? BackInputHook { get; set; }

        protected override async UniTask EnterAsync(SceneEnterContext context, FakeSceneState? restoredState, CancellationToken cancellationToken)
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

        public override async UniTask ExitAsync(SceneExitContext context, CancellationToken cancellationToken)
        {
            ExitContexts.Add(context);
            if (ExitHook is not null)
                await ExitHook();
            if (ExitException is not null)
                throw ExitException;
        }

        public override UniTask<BackInputResult> HandleBackInputAsync(CancellationToken cancellationToken) => BackInputHook is not null ? BackInputHook() : UniTask.FromResult(BackInputToReturn);
    }
}
