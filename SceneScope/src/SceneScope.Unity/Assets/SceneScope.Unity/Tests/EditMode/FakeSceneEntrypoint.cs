using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace SceneScope.Tests.EditMode
{
    public struct FakeSceneState
    {
        public int Value;
    }

    public sealed class FakeSceneEntrypoint : SceneEntrypoint<string, FakeSceneState>
    {
        public List<SceneEnterContext<string, FakeSceneState>> EnterContexts { get; } = new();
        public List<SceneExitContext> ExitContexts { get; } = new();

        public int CaptureCount { get; private set; }

        public FakeSceneState StateToCapture { get; set; }

        public BackInputResult BackInputToReturn { get; set; } = BackInputResult.GoBack;

        public Exception EnterException { get; set; }

        public Exception ExitException { get; set; }

        public Func<UniTask> EnterHook { get; set; }

        public Func<UniTask> ExitHook { get; set; }

        public Func<UniTask<BackInputResult>> BackInputHook { get; set; }

        public override async UniTask EnterAsync(SceneEnterContext<string, FakeSceneState> context, CancellationToken cancellationToken)
        {
            EnterContexts.Add(context);
            if (EnterHook is not null)
                await EnterHook();
            if (EnterException is not null)
                throw EnterException;
        }

        public override FakeSceneState CaptureState()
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
