using System.Collections.Generic;

namespace SceneScope.TestFixtures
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
        public string ParamValue { get; }

        public TestLifecycleEvent(string sceneName, TestLifecycleEventKind kind, string paramValue)
        {
            SceneName = sceneName;
            Kind = kind;
            ParamValue = paramValue;
        }
    }

    /// <summary>
    /// 静的な記録の受け皿で、PlayMode テストが <see cref="TestEntryPoint"/> の開始と破棄を
    /// 確認できるようにします。呼ばれるのは Unity のメインスレッドだけなので、ロックは
    /// 要りません。テスト同士で混ざらないよう、各テストの最初に <see cref="Clear"/> を
    /// 呼んでください。
    /// </summary>
    public static class TestLifecycleRecorder
    {
        static readonly List<TestLifecycleEvent> _events = new();

        public static IReadOnlyList<TestLifecycleEvent> Events => _events;

        public static void RecordStart(string sceneName, TestParam param) =>
            _events.Add(
                new TestLifecycleEvent(sceneName, TestLifecycleEventKind.Started, param?.Value)
            );

        public static void RecordDispose(string sceneName) =>
            _events.Add(new TestLifecycleEvent(sceneName, TestLifecycleEventKind.Disposed, null));

        public static void Clear() => _events.Clear();
    }
}
