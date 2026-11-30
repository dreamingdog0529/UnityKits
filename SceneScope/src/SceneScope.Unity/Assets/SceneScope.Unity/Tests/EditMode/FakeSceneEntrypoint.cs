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

    /// <summary>
    /// EditMode の Navigator テスト用の、<see cref="SceneEntrypoint{TParam, TState}"/> の
    /// 偽物です。出入りの呼び出し（入場コンテキスト、離脱コンテキスト、状態の保存）を全部
    /// 記録するので、テストで Navigator が何を届けたかを確認できます。戻る入力への答えを
    /// 変えたり、入場・離脱の失敗を仕込んだりもできます。パラメータは <see cref="string"/>
    /// なので、このテストではシーンを <c>PushAsync&lt;string&gt;</c> で Push します。
    /// </summary>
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

        public override async UniTask EnterAsync(
            SceneEnterContext<string, FakeSceneState> context,
            CancellationToken cancellationToken
        )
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

        public override async UniTask ExitAsync(
            SceneExitContext context,
            CancellationToken cancellationToken
        )
        {
            ExitContexts.Add(context);
            if (ExitHook is not null)
                await ExitHook();
            if (ExitException is not null)
                throw ExitException;
        }

        public override UniTask<BackInputResult> HandleBackInputAsync(
            CancellationToken cancellationToken
        ) => BackInputHook is not null ? BackInputHook() : UniTask.FromResult(BackInputToReturn);
    }
}
