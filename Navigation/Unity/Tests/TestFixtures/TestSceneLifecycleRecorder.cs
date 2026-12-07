using System.Collections.Generic;

namespace UnityKits.Navigation.TestFixtures
{
    public enum TestSceneEventKind
    {
        Entered,
        Exited,
        Captured,
    }

    public readonly struct TestSceneEvent
    {
        public string SceneName { get; }
        public TestSceneEventKind Kind { get; }
        public NavigationMode Mode { get; }
        public string? FromScene { get; }
        public string? ToScene { get; }
        public string? ParamValue { get; }
        public int? RestoredValue { get; }
        public int? CapturedValue { get; }

        public TestSceneEvent(
            string sceneName,
            TestSceneEventKind kind,
            NavigationMode mode,
            string? fromScene,
            string? toScene,
            string? paramValue,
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

    public static class TestSceneLifecycleRecorder
    {
        private static readonly List<TestSceneEvent> _events = new();

        public static IReadOnlyList<TestSceneEvent> Events => _events;

        public static int NextCaptureValue { get; set; }

        public static BackHandling BackHandlingToReturn { get; set; } = BackHandling.Propagate;

        public static void RecordEnter(
            string sceneName,
            SceneEnterContext context,
            string? paramValue,
            TestSceneState? restoredState
        ) =>
            _events.Add(
                new TestSceneEvent(
                    sceneName,
                    TestSceneEventKind.Entered,
                    context.Mode,
                    context.From?.ToString(),
                    null,
                    paramValue,
                    restoredState?.Value,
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
                new TestSceneEvent(sceneName, TestSceneEventKind.Captured, default, null, null, null, null, state.Value)
            );

        public static void Clear()
        {
            _events.Clear();
            NextCaptureValue = 0;
            BackHandlingToReturn = BackHandling.Propagate;
        }
    }
}
