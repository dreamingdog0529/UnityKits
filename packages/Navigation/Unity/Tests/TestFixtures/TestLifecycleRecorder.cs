using System.Collections.Generic;

namespace UnityKits.Navigation.TestFixtures
{
    public enum TestLifecycleEventKind
    {
        Started,
        Disposed,
    }

    public readonly struct TestLifecycleEvent
    {
        public string SceneName { get; }
        public TestLifecycleEventKind Kind { get; }
        public string? ParamValue { get; }

        public TestLifecycleEvent(string sceneName, TestLifecycleEventKind kind, string? paramValue)
        {
            SceneName = sceneName;
            Kind = kind;
            ParamValue = paramValue;
        }
    }

    // 呼ばれるのはUnityのメインスレッドだけなので、ロックは要らない
    public static class TestLifecycleRecorder
    {
        private static readonly List<TestLifecycleEvent> _events = new();

        public static IReadOnlyList<TestLifecycleEvent> Events => _events;

        public static void RecordStart(string sceneName, TestParam? param) =>
            _events.Add(new TestLifecycleEvent(sceneName, TestLifecycleEventKind.Started, param?.Value));

        public static void RecordDispose(string sceneName) =>
            _events.Add(new TestLifecycleEvent(sceneName, TestLifecycleEventKind.Disposed, null));

        public static void Clear() => _events.Clear();
    }
}
