using System.Collections.Generic;

namespace SceneScope.TestFixtures
{
    public enum TestSceneEventKind
    {
        Entered,
        Exited,
        Captured,
    }

    /// <summary>
    /// 記録された <see cref="TestSceneEntrypoint"/> の出入り呼び出し1件分です。シーンへの
    /// 参照は <c>ToString()</c> の形（例：<c>Builtin(TestSceneA)</c>）で記録します。
    /// </summary>
    public readonly struct TestSceneEvent
    {
        public string SceneName { get; }
        public TestSceneEventKind Kind { get; }
        public SceneTransitionMode Mode { get; }
        public string FromScene { get; }
        public string ToScene { get; }
        public string ParamValue { get; }
        public int? RestoredValue { get; }
        public int? CapturedValue { get; }

        public TestSceneEvent(
            string sceneName,
            TestSceneEventKind kind,
            SceneTransitionMode mode,
            string fromScene,
            string toScene,
            string paramValue,
            int? restoredValue,
            int? capturedValue
        )
        {
            SceneName = sceneName;
            Kind = kind;
            Mode = mode;
            FromScene = fromScene;
            ToScene = toScene;
            ParamValue = paramValue;
            RestoredValue = restoredValue;
            CapturedValue = capturedValue;
        }
    }

    /// <summary>
    /// <see cref="TestSceneEntrypoint"/> の出入り呼び出しを受ける静的な記録の受け皿です。
    /// テストが調整に使うつまみも持っていて、次の <c>CaptureState</c> が返す値と、次の
    /// 戻る入力への問い合わせが答える結果です。テスト同士で混ざらないよう、各テストの
    /// 最初に <see cref="Clear"/> を呼んでください。
    /// </summary>
    public static class TestSceneLifecycleRecorder
    {
        static readonly List<TestSceneEvent> _events = new();

        public static IReadOnlyList<TestSceneEvent> Events => _events;

        public static int NextCaptureValue { get; set; }

        public static BackInputResult BackInputResultToReturn { get; set; } =
            BackInputResult.GoBack;

        public static void RecordEnter(
            string sceneName,
            SceneEnterContext<TestParam, TestSceneState> context
        ) =>
            _events.Add(
                new TestSceneEvent(
                    sceneName,
                    TestSceneEventKind.Entered,
                    context.Mode,
                    context.From?.ToString(),
                    null,
                    context.Param?.Value,
                    context.RestoredState?.Value,
                    null
                )
            );

        public static void RecordExit(string sceneName, SceneExitContext context) =>
            _events.Add(
                new TestSceneEvent(
                    sceneName,
                    TestSceneEventKind.Exited,
                    context.Mode,
                    null,
                    context.To?.ToString(),
                    null,
                    null,
                    null
                )
            );

        public static void RecordCapture(string sceneName, TestSceneState state) =>
            _events.Add(
                new TestSceneEvent(
                    sceneName,
                    TestSceneEventKind.Captured,
                    default,
                    null,
                    null,
                    null,
                    null,
                    state.Value
                )
            );

        public static void Clear()
        {
            _events.Clear();
            NextCaptureValue = 0;
            BackInputResultToReturn = BackInputResult.GoBack;
        }
    }
}
