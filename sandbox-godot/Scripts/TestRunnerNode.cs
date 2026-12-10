using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using MemoryPack;
using UnityKits.Foundation.Disposables;
using UnityKits.Lifecycle;
using UnityKits.Logging;
using UnityKits.Navigation;
using UnityKits.Navigation.Godot;
using UnityKits.Pathfinding;
using UnityKits.Pooling;
using UnityKits.SaveData.Persistence;
using UnityKits.SaveData.Schema;
using UnityKits.SaveData.Sessions;
using UnityKits.Time;
using UnityKits.Tween;

namespace UnityKits.SandboxGodot
{
    [MemoryPackable(GenerateType.VersionTolerant)]
    public sealed partial record SandboxPlayerProfile(
        [property: MemoryPackOrder(0)] string Name,
        [property: MemoryPackOrder(1)] int Level,
        [property: MemoryPackOrder(2)] float PlayTimeSeconds
    )
    {
        public static SandboxPlayerProfile CreateDefault() => new("Hero", 1, 0f);
    }

    [MemoryPackable(GenerateType.VersionTolerant)]
    public sealed partial record SandboxInventoryItem(
        [property: MemoryPackOrder(0), PlayerDataKey] string Id,
        [property: MemoryPackOrder(1)] int Quantity
    );

    [PlayerDataSession]
    [PlayerDataSingle(typeof(SandboxPlayerProfile), "Profile", Default = nameof(SandboxPlayerProfile.CreateDefault))]
    [PlayerDataCollection(typeof(SandboxInventoryItem), "Inventory")]
    public sealed partial class SandboxSaveSession : SaveSession { }

    [TimeChannels]
    public sealed partial class SandboxTimeChannels
    {
        public sealed partial class GameplayChannel
        {
            public sealed partial class WorldChannel { }

            public sealed partial class UiChannel { }
        }
    }

    public sealed partial class TestRunnerNode : Node
    {
        private const int MaxFramesPerCase = 120;
        private const float FallbackDeltaSeconds = 1f / 60f;
        private const float MinStepDeltaSeconds = 0.002f;
        private const float MaxTweenStepDeltaSeconds = 0.015f;
        private const float MaxAvoidanceStepDeltaSeconds = 0.02f;
        private static readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = true };

        private readonly List<Func<ISandboxTestCase>> _caseFactories = [];
        private readonly List<TestCaseResult> _results = [];
        private readonly List<string> _filters = [];
        private string? _resultsPath;
        private int _currentIndex;
        private int _currentCaseFrames;
        private ISandboxTestCase? _activeCase;
        private bool _completed;
        private Stopwatch _caseStopwatch = new();
        private Stopwatch _totalStopwatch = new();

        public override void _Ready()
        {
            if (!TryParseArguments(OS.GetCmdlineUserArgs(), out var argError))
            {
                GD.PrintErr($"[ERROR] {argError}");
                _completed = true;
                GetTree().Quit(1);
                return;
            }

            (string Name, Func<ISandboxTestCase> Factory)[] allCases =
            [
                (CoreTimeAndPoolCase.CaseName, () => new CoreTimeAndPoolCase()),
                (CoreGodotBridgeCase.CaseName, () => new CoreGodotBridgeCase(this)),
                (TweenFrameProgressionCase.CaseName, () => new TweenFrameProgressionCase()),
                (TweenGodotBindingsCase.CaseName, () => new TweenGodotBindingsCase(this)),
                (SaveDataGodotPersistenceCase.CaseName, () => new SaveDataGodotPersistenceCase()),
                (NavigationGodotTransitionCase.CaseName, () => new NavigationGodotTransitionCase(this)),
                (PathfindingFrameQueryCase.CaseName, () => new PathfindingFrameQueryCase()),
                (CrossKitFrameIntegrationCase.CaseName, () => new CrossKitFrameIntegrationCase()),
            ];

            foreach (var entry in allCases)
            {
                if (MatchesFilters(entry.Name))
                {
                    _caseFactories.Add(entry.Factory);
                }
            }

            _totalStopwatch = Stopwatch.StartNew();

            if (_caseFactories.Count == 0)
            {
                FinishRun();
            }
        }

        public override void _ExitTree()
        {
            DisposeActiveCaseSafe();
        }

        public override void _Process(double delta)
        {
            if (_completed)
            {
                return;
            }

            var rawDelta = (float)delta;
            var effectiveDelta = rawDelta > 0f && float.IsFinite(rawDelta) ? rawDelta : FallbackDeltaSeconds;

            if (_currentIndex >= _caseFactories.Count)
            {
                FinishRun();
                return;
            }

            var caseFinished = false;
            var caseName = string.Empty;

            try
            {
                if (_activeCase is null)
                {
                    _caseStopwatch = Stopwatch.StartNew();
                    _activeCase = _caseFactories[_currentIndex]();
                    caseName = _activeCase.Name;
                    _activeCase.Start();
                    _currentCaseFrames = 0;
                }
                else
                {
                    caseName = _activeCase.Name;
                }

                _currentCaseFrames++;
                var done = _activeCase.Step(effectiveDelta);
                if (!done)
                {
                    if (_currentCaseFrames >= MaxFramesPerCase)
                    {
                        throw new TimeoutException(
                            $"Test case '{caseName}' exceeded {MaxFramesPerCase} frames without completing."
                        );
                    }

                    return;
                }

                _caseStopwatch.Stop();
                _results.Add(
                    new TestCaseResult(
                        caseName,
                        true,
                        _currentCaseFrames,
                        _caseStopwatch.Elapsed.TotalMilliseconds,
                        null
                    )
                );
                GD.Print($"[PASS] {caseName} ({_currentCaseFrames} frames)");
                caseFinished = true;
            }
            catch (Exception ex)
            {
                _caseStopwatch.Stop();
                var reportedName = string.IsNullOrEmpty(caseName) ? $"Case#{_currentIndex}" : caseName;
                _results.Add(
                    new TestCaseResult(
                        reportedName,
                        false,
                        _currentCaseFrames,
                        _caseStopwatch.Elapsed.TotalMilliseconds,
                        ex.Message
                    )
                );
                GD.PrintErr($"[FAIL] {reportedName}: {ex.Message}");
                caseFinished = true;
            }
            finally
            {
                if (caseFinished)
                {
                    DisposeActiveCaseSafe();
                    _currentIndex++;
                    _currentCaseFrames = 0;
                }
            }

            if (_currentIndex >= _caseFactories.Count)
            {
                FinishRun();
            }
        }

        private void DisposeActiveCaseSafe()
        {
            if (_activeCase is null)
            {
                return;
            }

            var instance = _activeCase;
            _activeCase = null;
            try
            {
                instance.Dispose();
            }
            catch (Exception ex)
            {
                GD.PrintErr($"[WARN] Dispose failed for {instance.Name}: {ex.Message}");
            }
        }

        private bool TryParseArguments(string[] args, out string error)
        {
            error = string.Empty;
            for (var i = 0; i < args.Length; i++)
            {
                var arg = args[i];
                if (arg == "--results")
                {
                    if (i + 1 >= args.Length || string.IsNullOrEmpty(args[i + 1]))
                    {
                        error = "Missing value for --results.";
                        return false;
                    }

                    _resultsPath = args[++i];
                }
                else if (arg.StartsWith("--results=", StringComparison.Ordinal))
                {
                    var val = arg["--results=".Length..];
                    if (string.IsNullOrEmpty(val))
                    {
                        error = "Missing value for --results=.";
                        return false;
                    }

                    _resultsPath = val;
                }
                else if (arg == "--filter")
                {
                    if (i + 1 >= args.Length || string.IsNullOrEmpty(args[i + 1]))
                    {
                        error = "Missing value for --filter.";
                        return false;
                    }

                    _filters.Add(args[++i]);
                }
                else if (arg.StartsWith("--filter=", StringComparison.Ordinal))
                {
                    var val = arg["--filter=".Length..];
                    if (string.IsNullOrEmpty(val))
                    {
                        error = "Missing value for --filter=.";
                        return false;
                    }

                    _filters.Add(val);
                }
                else
                {
                    error = $"Unknown argument: {arg}";
                    return false;
                }
            }

            return true;
        }

        private bool MatchesFilters(string name)
        {
            if (_filters.Count == 0)
            {
                return true;
            }

            foreach (var filter in _filters)
            {
                if (name.Contains(filter, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private void FinishRun()
        {
            if (_completed)
            {
                return;
            }

            _completed = true;
            _totalStopwatch.Stop();
            DisposeActiveCaseSafe();

            var passed = 0;
            var failed = 0;
            foreach (var r in _results)
            {
                if (r.Passed)
                {
                    passed++;
                }
                else
                {
                    failed++;
                }
            }

            var report = new TestRunReport(
                _results.Count,
                passed,
                failed,
                _totalStopwatch.Elapsed.TotalMilliseconds,
                _results
            );

            var exitCode = report.Failed == 0 && report.Total > 0 ? 0 : 1;

            try
            {
                if (!string.IsNullOrEmpty(_resultsPath))
                {
                    var dir = Path.GetDirectoryName(_resultsPath);
                    if (!string.IsNullOrEmpty(dir))
                    {
                        Directory.CreateDirectory(dir);
                    }

                    File.WriteAllText(_resultsPath, JsonSerializer.Serialize(report, _jsonOptions));
                }

                GD.Print(
                    $"[SUMMARY] total={report.Total} passed={report.Passed} failed={report.Failed} elapsedMs={report.ElapsedMs:F1}"
                );
            }
            catch (Exception ex)
            {
                GD.PrintErr($"[ERROR] Failed to write results report: {ex.Message}");
                exitCode = 1;
            }
            finally
            {
                GetTree().Quit(exitCode);
            }
        }

        private interface ISandboxTestCase : IDisposable
        {
            string Name { get; }
            void Start();
            bool Step(float delta);
        }

        private sealed record TestCaseResult(string Name, bool Passed, int Frames, double ElapsedMs, string? Error);

        private sealed record TestRunReport(
            int Total,
            int Passed,
            int Failed,
            double ElapsedMs,
            IReadOnlyList<TestCaseResult> Cases
        );

        private static void AssertTrue(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }

        private sealed class PooledItem
        {
            public int Counter { get; set; }
        }

        private sealed class CoreTimeAndPoolCase : ISandboxTestCase
        {
            public const string CaseName = "Core.TimeChannels_FrameDeltaScaleAndPause";
            private const int RequiredFrames = 4;
            private readonly Time<SandboxTimeChannels> _time = new();
            private readonly ObjectPool<PooledItem> _pool = ObjectPool.Create(() => new PooledItem()).Build();
            private readonly DisposableScope _scope = new();
            private int _frames;
            private double _expectedWorldElapsed;

            public string Name => CaseName;

            public void Start()
            {
                AssertTrue(_time.AllChannels.Count == 3, "Generated TimeChannels count mismatch.");
                _time.Channels.Gameplay.Scale = 0.5f;
                _time.Channels.Gameplay.Ui.Pause();

                var handle = _pool.Rent();
                handle.Value.Counter = 42;
                _scope.Add(handle);
            }

            public bool Step(float delta)
            {
                var stepDelta = Math.Clamp(delta, MinStepDeltaSeconds, MaxAvoidanceStepDeltaSeconds);
                _time.Tick(stepDelta);
                _expectedWorldElapsed += stepDelta * 0.5f;
                _frames++;

                AssertTrue(
                    MathF.Abs(_time.Channels.Gameplay.World.DeltaTime - (stepDelta * 0.5f)) < 1e-4f,
                    "World channel scaled delta mismatch."
                );
                AssertTrue(_time.Channels.Gameplay.Ui.DeltaTime == 0f, "Paused Ui channel delta must be zero.");

                if (_frames < RequiredFrames)
                {
                    return false;
                }

                AssertTrue(
                    _time.Channels.Gameplay.World.ElapsedTime > 0d
                        && Math.Abs(_time.Channels.Gameplay.World.ElapsedTime - _expectedWorldElapsed) < 1e-3d,
                    "World channel elapsed time mismatch."
                );
                AssertTrue(
                    _time.Channels.Gameplay.Ui.ElapsedTime == 0d,
                    "Paused Ui channel elapsed time must remain zero."
                );

                _scope.Dispose();
                AssertTrue(
                    _pool.CountInactive >= 1 && _pool.CountActive == 0,
                    "Pooled handle must return to pool on scope dispose."
                );
                using var reused = _pool.Rent();
                AssertTrue(reused.Value.Counter == 42, "Pooled item instance must be reused with preserved state.");
                return true;
            }

            public void Dispose()
            {
                _scope.Dispose();
                _pool.Dispose();
            }
        }

        private sealed class TweenFrameProgressionCase : ISandboxTestCase
        {
            public const string CaseName = "Tween.TweenRunner_InterpolatesAcrossFramesAndCompletes";
            private const float DurationSeconds = 0.04f;
            private readonly TweenRunner _runner = new();
            private float _value = -1f;
            private bool _completed;
            private bool _sawIntermediate;
            private TweenHandle _handle;

            public string Name => CaseName;

            public void Start()
            {
                _handle = _runner
                    .To(0f, 100f, DurationSeconds, v => _value = v)
                    .SetEase(Ease.OutQuad)
                    .OnComplete(() => _completed = true);

                AssertTrue(_handle.IsActive, "Tween handle must be active on start.");
            }

            public bool Step(float delta)
            {
                var stepDelta = Math.Clamp(delta, MinStepDeltaSeconds, MaxTweenStepDeltaSeconds);
                _runner.Tick(stepDelta);

                if (!_completed && _value > 0f && _value < 100f)
                {
                    _sawIntermediate = true;
                }

                if (!_completed)
                {
                    return false;
                }

                AssertTrue(_sawIntermediate, "Tween must produce intermediate frame value.");
                AssertTrue(MathF.Abs(_value - 100f) < 1e-3f, $"Expected final value 100, got {_value}.");
                AssertTrue(!_handle.IsActive, "Completed tween handle must be inactive.");
                AssertTrue(_runner.ActiveCount == 0, "Runner active count must be zero.");
                AssertTrue(_runner.TotalCompletedCount == 1, "Runner completed count must be one.");
                return true;
            }

            public void Dispose()
            {
                _runner.Dispose();
            }
        }

        private sealed class PathfindingFrameQueryCase : ISandboxTestCase
        {
            public const string CaseName = "Pathfinding.InMemoryWorld_AsyncQueryAndAvoidanceAcrossFrames";
            private readonly InMemoryPathfindingWorld _world = new();
            private readonly List<PathWaypoint> _buffer = [];
            private AreaVolumeHandle _blockedArea;
            private Task<PathQueryResult>? _pendingQuery;
            private AvoidanceAgentHandle _agent;
            private int _step;

            public string Name => CaseName;

            public void Start()
            {
                _blockedArea = _world.AddAreaVolume(
                    AreaVolumeDescriptor.Sphere(new NavVec3(5f, 0f, 0f), 2f, areaId: 3)
                );
                _agent = _world.Avoidance.AddAgent(
                    AvoidanceAgentDescriptor.Create(NavVec3.Zero, new NavVec3(10f, 0f, 0f)).WithMaxSpeed(4f)
                );
            }

            public bool Step(float delta)
            {
                var stepDelta = Math.Clamp(delta, MinStepDeltaSeconds, MaxAvoidanceStepDeltaSeconds);
                _step++;
                if (_step == 1)
                {
                    _world.Tick();
                    var blockedProfile = AgentProfile.Ground().WithAreaAllowed(3, false);
                    var status = _world.FindPathImmediate(
                        NavVec3.Zero,
                        new NavVec3(5f, 0f, 0f),
                        in blockedProfile,
                        _buffer
                    );
                    AssertTrue(status == PathStatus.Unreachable, $"Expected Unreachable while blocked, got {status}.");
                    _world.RemoveAreaVolume(_blockedArea);
                    return false;
                }

                if (_step == 2)
                {
                    _world.Tick();
                    var profile = AgentProfile.Ground().WithAreaAllowed(3, false);
                    _pendingQuery = _world
                        .Query(NavVec3.Zero, new NavVec3(5f, 0f, 0f))
                        .WithProfile(profile)
                        .FindAsync()
                        .AsTask();
                    AssertTrue(!_pendingQuery.IsCompleted, "Async query must wait for next Tick.");
                    return false;
                }

                _world.Tick();
                AssertTrue(
                    _pendingQuery is not null && _pendingQuery.IsCompletedSuccessfully,
                    "Async query must complete on Tick."
                );

                var result = _pendingQuery!.Result;
                AssertTrue(
                    result.Status == PathStatus.Complete && result.Count >= 2,
                    $"Expected Complete path with >= 2 waypoints, got {result.Status} ({result.Count})."
                );

                _world.StepAvoidance(stepDelta);
                AssertTrue(
                    _world.Avoidance.TryGetSafeVelocity(_agent, out var safeVelocity),
                    "Avoidance safe velocity must be available."
                );
                AssertTrue(
                    MathF.Abs(safeVelocity.Length - 4f) < 0.05f,
                    $"Expected avoidance speed ~4.0, got {safeVelocity.Length}."
                );
                return true;
            }

            public void Dispose()
            {
                _world.Dispose();
            }
        }

        private sealed class CrossKitFrameIntegrationCase : ISandboxTestCase
        {
            public const string CaseName = "Integration.CoreTimeDrivesTweenAndPathfinding";
            private readonly Time<SandboxTimeChannels> _time = new();
            private readonly TweenRunner _runner = new();
            private readonly InMemoryPathfindingWorld _world = new();
            private AvoidanceAgentHandle _agent;
            private float _progress;
            private bool _tweenDone;

            public string Name => CaseName;

            public void Start()
            {
                _time.Channels.Gameplay.Scale = 0.5f;
                _runner.To(0f, 1f, 0.03f, v => _progress = v).OnComplete(() => _tweenDone = true);
                _agent = _world.Avoidance.AddAgent(
                    AvoidanceAgentDescriptor.Create(NavVec3.Zero, new NavVec3(8f, 0f, 0f)).WithMaxSpeed(2.5f)
                );
            }

            public bool Step(float delta)
            {
                var clamped = Math.Clamp(delta, MinStepDeltaSeconds, MaxAvoidanceStepDeltaSeconds);
                _time.Tick(clamped);
                var scaledDelta = _time.Channels.Gameplay.DeltaTime;

                _runner.Tick(scaledDelta);
                _world.Tick();
                _world.StepAvoidance(scaledDelta);

                if (!_tweenDone)
                {
                    return false;
                }

                AssertTrue(MathF.Abs(_progress - 1f) < 1e-3f, "Integrated tween did not reach 1.");
                AssertTrue(
                    _world.Avoidance.TryGetSafeVelocity(_agent, out var vel) && vel.Length > 2.4f,
                    "Integrated avoidance velocity check failed."
                );
                return true;
            }

            public void Dispose()
            {
                _runner.Dispose();
                _world.Dispose();
            }
        }

        private sealed class CoreGodotBridgeCase : ISandboxTestCase
        {
            public const string CaseName = "Core.Godot_NodeProcessLifecycleAndBinding";
            private const float MaxDriverDeltaSeconds = 0.01f;
            private const float GameplayScale = 0.5f;
            private const int DriveFrames = 3;

            private readonly Node _host;
            private readonly Time<SandboxTimeChannels> _time = new();
            private readonly AppLifecycle _lifecycle = new();
            private Node? _caseHost;
            private IDisposable? _driverHandle;
            private GodotAppLifecycleBridge? _lifecycleBridge;
            private int _frames;
            private double _elapsedAtDispose;
            private bool _detachedChecked;

            public CoreGodotBridgeCase(Node host)
            {
                _host = host;
            }

            public string Name => CaseName;

            public void Start()
            {
                _caseHost = new Node { Name = "UnityKits_CoreGodotCaseHost" };
                _host.AddChild(_caseHost);

                _time.Channels.Gameplay.Scale = GameplayScale;
                _time.Channels.Gameplay.Ui.Pause();

                _driverHandle = _time.AttachToNode(_caseHost, maxDeltaTime: MaxDriverDeltaSeconds);
                _lifecycleBridge = new GodotAppLifecycleBridge(_lifecycle, _caseHost);

                VerifyLoggingPaths();
                VerifyDuplicateAttachToNodeRejected();
                VerifyStandaloneDriverEdgeCases();
                VerifyBindToNodeLifecycle();
                VerifyLifecycleNotificationsAndDisposal();
            }

            public bool Step(float delta)
            {
                _frames++;

                if (!_detachedChecked)
                {
                    var maxScaledDelta = (MaxDriverDeltaSeconds * GameplayScale) + 1e-5f;
                    AssertTrue(
                        _time.Channels.Gameplay.World.DeltaTime <= maxScaledDelta,
                        $"GodotTimeDriverNode did not clamp delta: {_time.Channels.Gameplay.World.DeltaTime}"
                    );
                    AssertTrue(
                        _time.Channels.Gameplay.Ui.ElapsedTime == 0d,
                        "Paused Ui channel must not advance under GodotTimeDriverNode."
                    );

                    if (_frames < DriveFrames)
                    {
                        return false;
                    }

                    AssertTrue(
                        _time.Channels.Gameplay.World.ElapsedTime > 0d,
                        "GodotTimeDriverNode._Process did not advance Time<TChannels>."
                    );

                    _elapsedAtDispose = _time.Channels.Gameplay.World.ElapsedTime;
                    _driverHandle?.Dispose();
                    // 複数回 Dispose の冪等性
                    _driverHandle?.Dispose();
                    _driverHandle = null;
                    _detachedChecked = true;
                    return false;
                }

                AssertTrue(
                    Math.Abs(_time.Channels.Gameplay.World.ElapsedTime - _elapsedAtDispose) < 1e-9d,
                    "Time<TChannels> continued advancing after GodotTimeDriverNode handle disposal."
                );
                return true;
            }

            public void Dispose()
            {
                _driverHandle?.Dispose();
                _driverHandle = null;
                _lifecycleBridge?.Dispose();
                _lifecycleBridge = null;
                _lifecycle.Dispose();
                if (_caseHost is not null && GodotObject.IsInstanceValid(_caseHost))
                {
                    _caseHost.GetParent()?.RemoveChild(_caseHost);
                    _caseHost.Free();
                }

                _caseHost = null;
            }

            private void VerifyLoggingPaths()
            {
                var logDir = GodotLoggingPaths.DefaultLogDirectory;
                AssertTrue(
                    !string.IsNullOrWhiteSpace(logDir)
                        && Path.GetFileName(logDir) == GodotLoggingPaths.DefaultLogDirectoryName,
                    $"Unexpected GodotLoggingPaths.DefaultLogDirectory: '{logDir}'."
                );
            }

            private void VerifyDuplicateAttachToNodeRejected()
            {
                AssertThrows<InvalidOperationException>(
                    () => _time.AttachToNode(_caseHost!),
                    "Duplicate AttachToNode for the same Time must throw InvalidOperationException."
                );
                AssertThrows<ArgumentOutOfRangeException>(
                    () => new Time<SandboxTimeChannels>().AttachToNode(_caseHost!, maxDeltaTime: -0.1f),
                    "Negative maxDeltaTime must throw ArgumentOutOfRangeException."
                );
                AssertThrows<ArgumentOutOfRangeException>(
                    () => new Time<SandboxTimeChannels>().AttachToNode(_caseHost!, maxDeltaTime: float.NaN),
                    "NaN maxDeltaTime must throw ArgumentOutOfRangeException."
                );
            }

            private void VerifyStandaloneDriverEdgeCases()
            {
                var standaloneTime = new Time<SandboxTimeChannels>();
                var standaloneDriver = new GodotTimeDriverNode { MaxDeltaTime = 0.05f };
                try
                {
                    AssertTrue(!standaloneDriver.IsProcessing(), "Idle GodotTimeDriverNode must disable processing.");
                    using var first = standaloneDriver.Attach(standaloneTime, maxDeltaTime: 0.02f);
                    AssertTrue(standaloneDriver.AttachedCount == 1, "Standalone driver attached count must be 1.");
                    AssertTrue(standaloneDriver.IsProcessing(), "Attached GodotTimeDriverNode must enable processing.");

                    AssertThrows<InvalidOperationException>(
                        () => standaloneDriver.Attach(standaloneTime),
                        "Duplicate Time attach must throw InvalidOperationException."
                    );
                    AssertThrows<ArgumentOutOfRangeException>(
                        () => standaloneDriver.MaxDeltaTime = -1f,
                        "Negative MaxDeltaTime property must throw ArgumentOutOfRangeException."
                    );

                    // 上限超過 delta: MathF.Min(0.05, 0.02) = 0.02 にクランプされること
                    standaloneDriver._Process(0.5d);
                    AssertTrue(
                        MathF.Abs(standaloneTime.Channels.Gameplay.DeltaTime - 0.02f) < 1e-5f,
                        $"Expected clamped delta 0.02, got {standaloneTime.Channels.Gameplay.DeltaTime}."
                    );

                    // 負値・NaN・-Infinity は 0 へ補正、+Infinity は maxDeltaTime へクランプされること
                    standaloneDriver._Process(-1.0d);
                    AssertTrue(standaloneTime.Channels.Gameplay.DeltaTime == 0f, "Negative delta must sanitize to 0.");
                    standaloneDriver._Process(double.NaN);
                    AssertTrue(standaloneTime.Channels.Gameplay.DeltaTime == 0f, "NaN delta must sanitize to 0.");
                    standaloneDriver._Process(double.NegativeInfinity);
                    AssertTrue(
                        standaloneTime.Channels.Gameplay.DeltaTime == 0f,
                        "NegativeInfinity delta must sanitize to 0."
                    );
                    standaloneDriver._Process(double.PositiveInfinity);
                    AssertTrue(
                        MathF.Abs(standaloneTime.Channels.Gameplay.DeltaTime - 0.02f) < 1e-5f,
                        "PositiveInfinity delta must clamp to effective maxDeltaTime."
                    );

                    // ノード側 MaxDeltaTime が個別値より小さい場合はノード側が勝つこと
                    standaloneDriver.MaxDeltaTime = 0.01f;
                    standaloneDriver._Process(0.5d);
                    AssertTrue(
                        MathF.Abs(standaloneTime.Channels.Gameplay.DeltaTime - 0.01f) < 1e-5f,
                        "Node-level MaxDeltaTime must take precedence when smaller."
                    );

                    standaloneDriver.DetachAll();
                    AssertTrue(standaloneDriver.AttachedCount == 0, "DetachAll must clear all entries.");
                    AssertTrue(!standaloneDriver.IsProcessing(), "DetachAll must disable processing.");
                }
                finally
                {
                    standaloneDriver.Free();
                }

                // ホスト破棄（Free）による NotificationPredelete 自動解除と再アタッチ可能性の検証
                var tempHost = new Node { Name = "UnityKits_TempPredeleteHost" };
                var tempTime = new Time<SandboxTimeChannels>();
                _ = tempTime.AttachToNode(tempHost);
                tempHost.Free();
                using var reattached = tempTime.AttachToNode(_caseHost!);
                AssertTrue(reattached is not null, "Time must be re-attachable after previous host Free().");
            }

            private void VerifyBindToNodeLifecycle()
            {
                // ツリー離脱時自動破棄
                var scopeDisposed = false;
                var boundScope = new DisposableScope();
                boundScope.Add(() => scopeDisposed = true);
                var ephemeral = new Node { Name = "UnityKits_EphemeralBoundNode" };
                _caseHost!.AddChild(ephemeral);
                boundScope.BindToNode(ephemeral);
                AssertTrue(!scopeDisposed, "Bound scope must remain alive while node is in tree.");
                _caseHost.RemoveChild(ephemeral);
                ephemeral.Free();
                AssertTrue(scopeDisposed, "Bound scope must be disposed on Node TreeExiting.");

                // 既に破棄済みノードへの BindToNode は即時破棄されること
                var disposedImmediately = false;
                var alreadyDisposedScope = new DisposableScope();
                alreadyDisposedScope.Add(() => disposedImmediately = true);
                alreadyDisposedScope.BindToNode(ephemeral);
                AssertTrue(disposedImmediately, "BindToNode on freed node must dispose immediately.");
            }

            private void VerifyLifecycleNotificationsAndDisposal()
            {
                var lowMemoryCount = 0;
                _lifecycle.LowMemory += () => lowMemoryCount++;

                var bridgeNode = _caseHost!.GetNodeOrNull("UnityKits_AppLifecycleBridge");
                AssertTrue(bridgeNode is not null, "GodotAppLifecycleBridge internal node was not attached to host.");

                bridgeNode!.Notification((int)MainLoop.NotificationApplicationFocusOut);
                AssertTrue(!_lifecycle.IsFocused && !_lifecycle.IsActive, "FocusOut notification was not relayed.");
                bridgeNode.Notification((int)MainLoop.NotificationApplicationFocusIn);
                AssertTrue(_lifecycle.IsFocused && _lifecycle.IsActive, "FocusIn notification was not relayed.");
                bridgeNode.Notification((int)MainLoop.NotificationApplicationPaused);
                AssertTrue(_lifecycle.IsPaused && !_lifecycle.IsActive, "Paused notification was not relayed.");
                bridgeNode.Notification((int)MainLoop.NotificationApplicationResumed);
                AssertTrue(!_lifecycle.IsPaused && _lifecycle.IsActive, "Resumed notification was not relayed.");
                bridgeNode.Notification((int)MainLoop.NotificationOsMemoryWarning);
                AssertTrue(lowMemoryCount == 1, "OsMemoryWarning notification was not relayed to LowMemory.");
                bridgeNode.Notification((int)Node.NotificationWMCloseRequest);
                AssertTrue(
                    _lifecycle.IsQuitting && _lifecycle.QuittingToken.IsCancellationRequested,
                    "WMCloseRequest notification did not trigger Quitting."
                );

                // Dispose 後は子ノード除去かつ通知停止、複数回 Dispose も冪等
                _lifecycleBridge!.Dispose();
                _lifecycleBridge.Dispose();
                _lifecycleBridge = null;
                AssertTrue(
                    _caseHost.GetNodeOrNull("UnityKits_AppLifecycleBridge") is null,
                    "GodotAppLifecycleBridge node was not removed on Dispose."
                );

                // MainLoop.NotificationCrash 経路の検証
                using var crashLifecycle = new AppLifecycle();
                using var crashBridge = new GodotAppLifecycleBridge(crashLifecycle, _caseHost);
                var crashNode = _caseHost.GetNodeOrNull("UnityKits_AppLifecycleBridge");
                AssertTrue(crashNode is not null, "Crash test bridge node missing.");
                crashNode!.Notification((int)MainLoop.NotificationCrash);
                AssertTrue(crashLifecycle.IsQuitting, "NotificationCrash did not trigger Quitting.");
            }

            private static void AssertThrows<TException>(Action action, string message)
                where TException : Exception
            {
                try
                {
                    action();
                }
                catch (TException)
                {
                    return;
                }

                throw new InvalidOperationException(message);
            }
        }

        private sealed class TweenGodotBindingsCase : ISandboxTestCase
        {
            public const string CaseName = "Tween.Godot_NodeBindingsDriverAndLifetime";

            private readonly Node _caseHost;
            private TweenRunner? _runner;
            private IDisposable? _driverHandle;
            private Node2D? _node2D;
            private Node3D? _node3D;
            private Control? _control;
            private Node2D? _extraNode2D;
            private Node3D? _extraNode3D;
            private Control? _extraControl;
            private Node2D? _replacedNode2D;
            private Node2D? _freedNode2D;
            private Node2D? _delayedFreedNode2D;
            private TweenHandle _replacedFirst;
            private TweenHandle _replacedSecond;
            private TweenHandle _freedHandle;
            private TweenHandle _delayedFreedHandle;
            private bool _queuedFreedChecked;
            private bool _sawIntermediate;
            private int _frames;

            public TweenGodotBindingsCase(Node caseHost)
            {
                _caseHost = caseHost;
            }

            public string Name => CaseName;

            public void Start()
            {
                _runner = new TweenRunner();
                _driverHandle = _runner.AttachToNode(_caseHost);

                var driverNode = _caseHost.GetNodeOrNull<GodotTweenDriverNode>("UnityKits_TweenDriver");
                AssertTrue(driverNode is not null, "GodotTweenDriverNode was not attached to host.");
                AssertTrue(
                    !driverNode!.IsProcessing() && !driverNode.IsPhysicsProcessing(),
                    "GodotTweenDriverNode should remain idle when ActiveCount == 0."
                );

                // 二重アタッチは禁止されるべき
                AssertThrows<InvalidOperationException>(
                    () => _runner.AttachToNode(_caseHost),
                    "Duplicate TweenRunner.AttachToNode did not throw."
                );

                _node2D = new Node2D
                {
                    Position = new Vector2(0f, 0f),
                    Rotation = 0f,
                    Scale = Vector2.One,
                    Skew = 0f,
                    Modulate = new Color(1f, 1f, 1f, 1f),
                    SelfModulate = new Color(1f, 1f, 1f, 1f),
                };
                _caseHost.AddChild(_node2D);

                _node3D = new Node3D
                {
                    Position = Vector3.Zero,
                    RotationDegrees = Vector3.Zero,
                    Scale = Vector3.One,
                };
                _caseHost.AddChild(_node3D);

                _control = new Control
                {
                    Position = Vector2.Zero,
                    Size = new Vector2(40f, 20f),
                    CustomMinimumSize = new Vector2(10f, 10f),
                    PivotOffset = Vector2.Zero,
                    Modulate = new Color(1f, 1f, 1f, 1f),
                    SelfModulate = new Color(1f, 1f, 1f, 1f),
                };
                _caseHost.AddChild(_control);

                _extraNode2D = new Node2D { Position = Vector2.Zero, Scale = Vector2.One };
                _caseHost.AddChild(_extraNode2D);

                _extraNode3D = new Node3D { Position = Vector3.Zero, Scale = Vector3.One };
                _caseHost.AddChild(_extraNode3D);

                _extraControl = new Control { Position = Vector2.Zero, Size = new Vector2(10f, 10f) };
                _caseHost.AddChild(_extraControl);

                _replacedNode2D = new Node2D { Position = Vector2.Zero };
                _caseHost.AddChild(_replacedNode2D);

                _freedNode2D = new Node2D { Position = Vector2.Zero };
                _caseHost.AddChild(_freedNode2D);

                _delayedFreedNode2D = new Node2D { Position = Vector2.Zero };
                _caseHost.AddChild(_delayedFreedNode2D);

                const float duration = 0.08f;

                _node2D.TweenPosition(new Vector2(100f, 50f), duration, _runner).SetEase(Ease.OutQuad);
                _node2D.TweenRotation(1.5f, duration, _runner);
                _node2D.TweenScale(new Vector2(2f, 3f), duration, _runner);
                _node2D.TweenSkew(0.4f, duration, _runner);
                _node2D.TweenModulate(new Color(0.2f, 0.4f, 0.6f, 0.5f), duration, _runner);
                _node2D.TweenSelfModulate(new Color(0.8f, 0.3f, 0.2f, 0.6f), duration, _runner);

                _extraNode2D.TweenGlobalPosition(new Vector2(60f, 70f), duration, _runner);
                _extraNode2D.TweenRotationDegrees(90f, duration, _runner);
                _extraNode2D.TweenScaleX(2.5f, duration, _runner);
                _extraNode2D.TweenScaleY(1.5f, duration, _runner);

                _node3D.TweenPosition(new Vector3(10f, 20f, 30f), duration, _runner);
                _node3D.TweenQuaternion(Quaternion.FromEuler(new Vector3(0f, Mathf.Pi * 0.5f, 0f)), duration, _runner);
                _node3D.TweenScaleZ(4f, duration, _runner);

                _extraNode3D.TweenGlobalPosition(new Vector3(5f, 6f, 7f), duration, _runner);
                _extraNode3D.TweenRotationDegrees(new Vector3(10f, 20f, 30f), duration, _runner);
                _extraNode3D.TweenScaleX(2f, duration, _runner);
                _extraNode3D.TweenScaleY(3f, duration, _runner);

                _control.TweenPosition(new Vector2(25f, 35f), duration, _runner);
                _control.TweenSize(new Vector2(120f, 80f), duration, _runner);
                _control.TweenCustomMinimumSize(new Vector2(50f, 30f), duration, _runner);
                _control.TweenPivotOffset(new Vector2(12f, 16f), duration, _runner);
                _control.TweenModulateAlpha(0.25f, duration, _runner);

                _extraControl.TweenSizeX(75f, duration, _runner);
                _extraControl.TweenSizeY(45f, duration, _runner);
                _extraControl.TweenRotationDegrees(45f, duration, _runner);
                _extraControl.TweenSelfModulateAlpha(0.35f, duration, _runner);

                // Tween開始でドライバが自動的にアクティブ化することを確認
                AssertTrue(
                    driverNode.IsProcessing() && driverNode.IsPhysicsProcessing(),
                    "GodotTweenDriverNode should wake up when tween starts."
                );

                _replacedFirst = _replacedNode2D
                    .TweenPosition(new Vector2(10f, 0f), duration, _runner)
                    .ReplacePrevious();
                _replacedSecond = _replacedNode2D
                    .TweenPosition(new Vector2(200f, 0f), duration, _runner)
                    .ReplacePrevious();

                _freedHandle = _freedNode2D.TweenPositionX(500f, 1f, _runner);
                _delayedFreedHandle = _delayedFreedNode2D.TweenPositionY(300f, 1f, _runner).SetDelay(5f);

                AssertTrue(!_replacedFirst.IsActive, "ReplacePrevious did not cancel prior Node2D tween.");
                AssertTrue(_replacedSecond.IsActive, "Replacement Node2D tween should remain active.");
            }

            public bool Step(float delta)
            {
                _frames++;

                if (!_queuedFreedChecked)
                {
                    _queuedFreedChecked = true;
                    _freedNode2D!.QueueFree();
                    _delayedFreedNode2D!.QueueFree();
                }

                // GodotTweenDriverNode._Process が自動駆動し全アクティブTweenが完了するのを待機
                if (_runner!.ActiveCount > 0)
                {
                    if (_node2D!.Position.X is > 0.01f and < 99.99f)
                    {
                        _sawIntermediate = true;
                    }

                    return false;
                }

                AssertTrue(_frames >= 2, "GodotTweenDriverNode should progress across multiple frames.");
                AssertTrue(_sawIntermediate, "Expected intermediate Node2D.Position.X before completion.");
                AssertTrue(!_freedHandle.IsActive, "Tween targeting QueueFree'd Node2D was not auto-canceled.");
                AssertTrue(
                    !_delayedFreedHandle.IsActive,
                    "Delayed tween targeting QueueFree'd Node2D was not auto-canceled."
                );

                var driverNode = _caseHost.GetNodeOrNull<GodotTweenDriverNode>("UnityKits_TweenDriver");
                AssertTrue(
                    driverNode is not null && !driverNode.IsProcessing() && !driverNode.IsPhysicsProcessing(),
                    "GodotTweenDriverNode should return to idle when ActiveCount reaches 0."
                );

                AssertNear(_node2D!.Position.X, 100f, 0.01f, "Node2D.Position.X mismatch.");
                AssertNear(_node2D.Position.Y, 50f, 0.01f, "Node2D.Position.Y mismatch.");
                AssertNear(_node2D.Rotation, 1.5f, 0.01f, "Node2D.Rotation mismatch.");
                AssertNear(_node2D.Scale.X, 2f, 0.01f, "Node2D.Scale.X mismatch.");
                AssertNear(_node2D.Scale.Y, 3f, 0.01f, "Node2D.Scale.Y mismatch.");
                AssertNear(_node2D.Skew, 0.4f, 0.01f, "Node2D.Skew mismatch.");
                AssertNear(_node2D.Modulate.R, 0.2f, 0.01f, "Node2D.Modulate.R mismatch.");
                AssertNear(_node2D.Modulate.A, 0.5f, 0.01f, "Node2D.Modulate.A mismatch.");
                AssertNear(_node2D.SelfModulate.R, 0.8f, 0.01f, "Node2D.SelfModulate.R mismatch.");
                AssertNear(_node2D.SelfModulate.A, 0.6f, 0.01f, "Node2D.SelfModulate.A mismatch.");

                AssertNear(_extraNode2D!.GlobalPosition.X, 60f, 0.01f, "Node2D.GlobalPosition.X mismatch.");
                AssertNear(_extraNode2D.RotationDegrees, 90f, 0.01f, "Node2D.RotationDegrees mismatch.");
                AssertNear(_extraNode2D.Scale.X, 2.5f, 0.01f, "Node2D.ScaleX mismatch.");
                AssertNear(_extraNode2D.Scale.Y, 1.5f, 0.01f, "Node2D.ScaleY mismatch.");

                AssertNear(_node3D!.Position.X, 10f, 0.01f, "Node3D.Position.X mismatch.");
                AssertNear(_node3D.Position.Y, 20f, 0.01f, "Node3D.Position.Y mismatch.");
                AssertNear(_node3D.Position.Z, 30f, 0.01f, "Node3D.Position.Z mismatch.");
                var expectedQuat = Quaternion.FromEuler(new Vector3(0f, Mathf.Pi * 0.5f, 0f)).Normalized();
                AssertNear(
                    Mathf.Abs(_node3D.Quaternion.Dot(expectedQuat)),
                    1f,
                    0.01f,
                    "Node3D.Quaternion rotation mismatch."
                );
                AssertNear(_node3D.Scale.Z, 4f, 0.01f, "Node3D.Scale.Z mismatch.");

                AssertNear(_extraNode3D!.GlobalPosition.Z, 7f, 0.01f, "Node3D.GlobalPosition.Z mismatch.");
                AssertNear(_extraNode3D.RotationDegrees.Y, 20f, 0.01f, "Node3D.RotationDegrees.Y mismatch.");
                AssertNear(_extraNode3D.Scale.X, 2f, 0.01f, "Node3D.ScaleX mismatch.");
                AssertNear(_extraNode3D.Scale.Y, 3f, 0.01f, "Node3D.ScaleY mismatch.");

                AssertNear(_control!.Position.X, 25f, 0.01f, "Control.Position.X mismatch.");
                AssertNear(_control.Size.X, 120f, 0.01f, "Control.Size.X mismatch.");
                AssertNear(_control.Size.Y, 80f, 0.01f, "Control.Size.Y mismatch.");
                AssertNear(_control.CustomMinimumSize.X, 50f, 0.01f, "Control.CustomMinimumSize.X mismatch.");
                AssertNear(_control.PivotOffset.X, 12f, 0.01f, "Control.PivotOffset.X mismatch.");
                AssertNear(_control.Modulate.A, 0.25f, 0.01f, "Control.Modulate.A mismatch.");

                AssertNear(_extraControl!.Size.X, 75f, 0.01f, "Control.SizeX mismatch.");
                AssertNear(_extraControl.Size.Y, 45f, 0.01f, "Control.SizeY mismatch.");
                AssertNear(_extraControl.RotationDegrees, 45f, 0.01f, "Control.RotationDegrees mismatch.");
                AssertNear(_extraControl.SelfModulate.A, 0.35f, 0.01f, "Control.SelfModulate.A mismatch.");

                AssertNear(_replacedNode2D!.Position.X, 200f, 0.01f, "Replaced Node2D.Position.X mismatch.");

                // 破棄済みノードへの新規Tween開始は ObjectDisposedException
                AssertThrows<ObjectDisposedException>(
                    () => _freedNode2D!.TweenPosition(Vector2.One, 0.1f, _runner),
                    "Starting tween on QueueFree'd Node2D did not throw ObjectDisposedException."
                );

                // 決定論的テスト: Quaternion + Ease.OutBack オーバーシュート非クランプ検証
                RunIsolatedDriverChecks();

                // 破棄・クリーンアップの冪等性検証
                _driverHandle!.Dispose();
                _driverHandle.Dispose();
                _driverHandle = null;
                AssertTrue(
                    _caseHost.GetNodeOrNull("UnityKits_TweenDriver") is null,
                    "GodotTweenDriverNode was not removed on Dispose."
                );

                return true;
            }

            private void RunIsolatedDriverChecks()
            {
                // 1. Quaternion + Ease.OutBack オーバーシュート、Yoyo / Incremental、0秒完了、Complete()
                using (var isoRunner = new TweenRunner())
                using (var isoDriver = new GodotTweenDriverNode())
                {
                    isoDriver.Attach(isoRunner);

                    AssertThrows<ArgumentOutOfRangeException>(
                        () => isoDriver.MaxDeltaTime = 0f,
                        "MaxDeltaTime = 0 should throw."
                    );
                    AssertThrows<ArgumentOutOfRangeException>(
                        () => isoDriver.MaxDeltaTime = float.NaN,
                        "MaxDeltaTime = NaN should throw."
                    );

                    var qNode = new Node3D { Quaternion = Quaternion.Identity };
                    var loopNode = new Node2D { Position = Vector2.Zero };
                    var incNode = new Node2D { Position = Vector2.Zero };
                    _caseHost.AddChild(qNode);
                    _caseHost.AddChild(loopNode);
                    _caseHost.AddChild(incNode);
                    try
                    {
                        qNode
                            .TweenQuaternion(
                                Quaternion.FromEuler(new Vector3(0f, Mathf.Pi * 0.5f, 0f)),
                                1.0f,
                                isoRunner
                            )
                            .SetEase(Ease.OutBack);
                        // t=0.6f 付近で Ease.OutBack は 1.0 を超え、Y軸回転角が 90度 (Pi/2) を超える
                        isoDriver._Process(0.2);
                        isoDriver._Process(0.2);
                        isoDriver._Process(0.2);
                        var eulerY = qNode.Quaternion.GetEuler().Y;
                        AssertTrue(
                            eulerY > Mathf.Pi * 0.5f + 0.01f,
                            $"Quaternion Ease.OutBack overshoot was clamped: eulerY={eulerY}"
                        );

                        loopNode.TweenPositionX(100f, 0.1f, isoRunner).SetLoops(2, LoopType.Yoyo);
                        incNode.TweenPositionX(10f, 0.1f, isoRunner).SetLoops(3, LoopType.Incremental);
                        isoDriver._Process(0.05);
                        isoDriver._Process(0.05);
                        isoDriver._Process(0.1);
                        isoDriver._Process(0.1);
                        AssertNear(loopNode.Position.X, 0f, 0.01f, "Yoyo loop final value mismatch.");
                        AssertNear(incNode.Position.X, 30f, 0.01f, "Incremental loop final value mismatch.");

                        // duration == 0f 即時完了と Complete()
                        var zeroNode = new Node2D { Position = Vector2.Zero };
                        var completeNode = new Node2D { Position = Vector2.Zero };
                        _caseHost.AddChild(zeroNode);
                        _caseHost.AddChild(completeNode);
                        try
                        {
                            zeroNode.TweenPositionX(80f, 0f, isoRunner);
                            isoDriver._Process(0.016);
                            AssertNear(zeroNode.Position.X, 80f, 0.01f, "Zero-duration tween failed.");

                            var h = completeNode.TweenPositionX(90f, 1.0f, isoRunner);
                            h.Complete();
                            AssertNear(completeNode.Position.X, 90f, 0.01f, "TweenHandle.Complete failed.");
                        }
                        finally
                        {
                            zeroNode.QueueFree();
                            completeNode.QueueFree();
                        }

                        // 異常 delta 入力（負値・NaN・Infinity）耐性 & MaxDeltaTime クランプ
                        var clampNode = new Node2D { Position = Vector2.Zero };
                        _caseHost.AddChild(clampNode);
                        try
                        {
                            clampNode.TweenPositionX(100f, 1.0f, isoRunner);
                            isoDriver._Process(-1.0);
                            isoDriver._Process(double.NaN);
                            isoDriver._Process(double.PositiveInfinity);
                            AssertNear(clampNode.Position.X, 0f, 0.001f, "Invalid delta should be treated as 0.");

                            isoDriver._Process(10.0);
                            AssertNear(clampNode.Position.X, 25f, 0.01f, "MaxDeltaTime clamp failed.");
                        }
                        finally
                        {
                            clampNode.QueueFree();
                        }

                        // Engine.TimeScale != 1.0 時の Unscaled 補間
                        var unscaledNode = new Node2D { Position = Vector2.Zero };
                        _caseHost.AddChild(unscaledNode);
                        var prevTimeScale = Engine.TimeScale;
                        try
                        {
                            Engine.TimeScale = 0.5;
                            unscaledNode.TweenPositionX(100f, 1.0f, isoRunner).SetTimeMode(TweenTimeMode.Unscaled);
                            // Engine.TimeScale = 0.5 の下で scaled delta=0.05 -> unscaled delta=0.1
                            isoDriver._Process(0.05);
                            AssertNear(unscaledNode.Position.X, 10f, 0.01f, "Unscaled delta under TimeScale failed.");
                        }
                        finally
                        {
                            Engine.TimeScale = prevTimeScale;
                            unscaledNode.QueueFree();
                        }
                    }
                    finally
                    {
                        isoRunner.CancelAll();
                        qNode.QueueFree();
                        loopNode.QueueFree();
                        incNode.QueueFree();
                    }
                }

                // 2. 未接続 _Process 安全性 & _PhysicsProcess 経路
                using (var unattachedDriver = new GodotTweenDriverNode())
                {
                    unattachedDriver._Process(0.016);
                    unattachedDriver._PhysicsProcess(0.016);
                }

                var physicsNode = new Node2D { Position = Vector2.Zero };
                _caseHost.AddChild(physicsNode);
                try
                {
                    using var physRunner = new TweenRunner();
                    using var physDriver = new GodotTweenDriverNode();
                    physDriver.Attach(physRunner);
                    physicsNode.TweenPositionX(40f, 0.1f, physRunner).SetUpdateTiming(TweenUpdateTiming.FixedUpdate);
                    physDriver._PhysicsProcess(0.05);
                    AssertNear(physicsNode.Position.X, 20f, 0.01f, "FixedUpdate _PhysicsProcess progression failed.");
                    physRunner.CancelAll();
                }
                finally
                {
                    physicsNode.QueueFree();
                }

                // 3. 再配置耐性・ホスト Free() 後再アタッチ・runner.Dispose() 先行解放
                using (var lifecycleRunner = new TweenRunner())
                {
                    var hostA = new Node();
                    var hostB = new Node();
                    _caseHost.AddChild(hostA);
                    _caseHost.AddChild(hostB);
                    using (var handleA = lifecycleRunner.AttachToNode(hostA))
                    {
                        // RemoveChild -> AddChild 再配置でも駆動が維持されること
                        _caseHost.RemoveChild(hostA);
                        _caseHost.AddChild(hostA);
                        var reparentNode = new Node2D { Position = Vector2.Zero };
                        hostA.AddChild(reparentNode);
                        reparentNode.TweenPositionX(50f, 0.1f, lifecycleRunner);
                        var driverA = hostA.GetNode<GodotTweenDriverNode>("UnityKits_TweenDriver");
                        driverA._Process(0.1);
                        AssertNear(reparentNode.Position.X, 50f, 0.01f, "Driver broke after host reparenting.");
                    }

                    // ホスト Free() による自動解除後に同一 runner を別ホストへ再アタッチできること
                    var handleB = lifecycleRunner.AttachToNode(hostB);
                    _caseHost.RemoveChild(hostB);
                    hostB.Free();
                    var hostC = new Node();
                    _caseHost.AddChild(hostC);
                    using (lifecycleRunner.AttachToNode(hostC))
                    {
                        AssertTrue(
                            hostC.GetNodeOrNull("UnityKits_TweenDriver") is not null,
                            "Reattach after host Free failed."
                        );
                    }

                    handleB.Dispose();
                    hostA.QueueFree();
                    hostC.QueueFree();
                }

                // runner.Dispose() 先行時にドライバノードが自動除去されること
                var hostD = new Node();
                _caseHost.AddChild(hostD);
                var disposedRunner = new TweenRunner();
                var staleHandle = disposedRunner.AttachToNode(hostD);
                var driverD = hostD.GetNode<GodotTweenDriverNode>("UnityKits_TweenDriver");
                disposedRunner.Dispose();
                driverD._Process(0.016);
                AssertTrue(
                    !GodotObject.IsInstanceValid(driverD) || driverD.IsQueuedForDeletion(),
                    "Driver node should be QueueFree'd when runner.IsDisposed is detected."
                );
                staleHandle.Dispose();
                hostD.QueueFree();
            }

            public void Dispose()
            {
                _driverHandle?.Dispose();
                _driverHandle = null;

                _runner?.Dispose();
                _runner = null;

                FreeNodeIfValid(_node2D);
                FreeNodeIfValid(_node3D);
                FreeNodeIfValid(_control);
                FreeNodeIfValid(_extraNode2D);
                FreeNodeIfValid(_extraNode3D);
                FreeNodeIfValid(_extraControl);
                FreeNodeIfValid(_replacedNode2D);
                FreeNodeIfValid(_freedNode2D);
                FreeNodeIfValid(_delayedFreedNode2D);
                _node2D = null;
                _node3D = null;
                _control = null;
                _extraNode2D = null;
                _extraNode3D = null;
                _extraControl = null;
                _replacedNode2D = null;
                _freedNode2D = null;
                _delayedFreedNode2D = null;
            }

            private static void FreeNodeIfValid(Node? node)
            {
                if (node is not null && GodotObject.IsInstanceValid(node) && !node.IsQueuedForDeletion())
                {
                    node.GetParent()?.RemoveChild(node);
                    node.QueueFree();
                }
            }

            private static void AssertNear(float actual, float expected, float tolerance, string message)
            {
                if (MathF.Abs(actual - expected) > tolerance)
                {
                    throw new InvalidOperationException($"{message} expected={expected}, actual={actual}");
                }
            }

            private static void AssertThrows<TException>(Action action, string message)
                where TException : Exception
            {
                try
                {
                    action();
                }
                catch (TException)
                {
                    return;
                }

                throw new InvalidOperationException(message);
            }
        }

        private sealed class SaveDataGodotPersistenceCase : ISandboxTestCase
        {
            public const string CaseName = "SaveData.Godot.UserPathAndRoundtrip";

            private readonly string _testRootFolder = $"__sandbox_savedata_{Guid.NewGuid():N}";
            private readonly CancellationTokenSource _cts = new();
            private string? _resolvedTestRoot;
            private string? _externalSymlinkTarget;
            private Task? _runTask;

            public string Name => CaseName;

            public void Start()
            {
                _resolvedTestRoot = GodotSavePaths.Resolve($"user://{_testRootFolder}");
                _runTask = RunAsync(_cts.Token);
            }

            public bool Step(float delta)
            {
                if (_runTask is null)
                {
                    throw new InvalidOperationException("SaveDataGodotPersistenceCase has not started.");
                }

                if (!_runTask.IsCompleted)
                {
                    return false;
                }

                _runTask.GetAwaiter().GetResult();
                return true;
            }

            private async Task RunAsync(CancellationToken ct)
            {
                VerifyPathResolutionAndGuards();
                VerifySymlinkEscapeGuard();
                await VerifyDirectBundleRoundtripAsync(ct);
                await VerifySessionRoundtripAsync(ct);
                await VerifySlotIsolationAsync(ct);
                await VerifyCompressedEncryptedRoundtripAsync(ct);
                await VerifyCancellationPropagationAsync();
            }

            private void VerifyPathResolutionAndGuards()
            {
                var userRoot = GodotSavePaths.UserDataDirectory;
                var osUserDir = Path.GetFullPath(OS.GetUserDataDir())
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                AssertTrue(!string.IsNullOrWhiteSpace(userRoot), "UserDataDirectory must be non-empty.");
                AssertTrue(Path.IsPathRooted(userRoot), $"UserDataDirectory must be rooted: {userRoot}");
                AssertTrue(
                    string.Equals(userRoot, osUserDir, StringComparison.Ordinal),
                    $"UserDataDirectory mismatch with OS.GetUserDataDir(): {userRoot} vs {osUserDir}"
                );

                var fromUri = GodotSavePaths.Resolve(GodotSavePaths.DefaultUserPath);
                var fromTrailingSlash = GodotSavePaths.Resolve("user://PlayerData/");
                var fromRelative = GodotSavePaths.Resolve(GodotSavePaths.DefaultRelativePath);
                var expectedDefault = Path.Combine(userRoot, GodotSavePaths.DefaultRelativePath);
                AssertTrue(
                    string.Equals(fromUri, expectedDefault, StringComparison.Ordinal),
                    $"Default user:// resolution mismatch: {fromUri} vs {expectedDefault}"
                );
                AssertTrue(
                    string.Equals(fromTrailingSlash, expectedDefault, StringComparison.Ordinal),
                    $"Trailing slash resolution mismatch: {fromTrailingSlash} vs {expectedDefault}"
                );
                AssertTrue(
                    string.Equals(fromRelative, expectedDefault, StringComparison.Ordinal),
                    $"Relative resolution mismatch: {fromRelative} vs {expectedDefault}"
                );

                var defaultBackend = new GodotSaveBackend();
                AssertTrue(
                    defaultBackend.UserPath == GodotSavePaths.DefaultUserPath
                        && string.Equals(defaultBackend.RootDirectory, expectedDefault, StringComparison.Ordinal),
                    "Parameterless GodotSaveBackend() defaults mismatch."
                );

                var normalizedUri = GodotSavePaths.ToUserUri("saves\\nested/./profile/../slot");
                AssertTrue(
                    normalizedUri == "user://saves/nested/slot",
                    $"ToUserUri normalization mismatch: {normalizedUri}"
                );

                string[] invalidPaths =
                [
                    string.Empty,
                    "   ",
                    "user://",
                    "USER://PlayerData",
                    "user:///abs",
                    "user://.",
                    "user://a/..",
                    "user://../escape",
                    "../escape",
                    "user://a\\..\\..\\escape",
                    "res://PlayerData",
                    "file:///tmp/save",
                    "/tmp/escape",
                    "C:/escape",
                    "C:relative",
                    @"\\server\share",
                    @"user://\\server\share",
                    "user://a/../C:",
                    "user://a/../C:/escape",
                    "user://foo:bar",
                    "user://CON",
                    "user://con.txt",
                    "user://a/.. ",
                    "user://a/foo.",
                    "user://a\0b",
                    "user://a\nb",
                    "user://a/   /b",
                ];

                foreach (var invalid in invalidPaths)
                {
                    AssertThrows<ArgumentException>(
                        () => _ = GodotSavePaths.Resolve(invalid),
                        $"Expected ArgumentException for invalid path: '{invalid}'"
                    );
                    AssertThrows<ArgumentException>(
                        () => _ = GodotSavePaths.ToUserUri(invalid),
                        $"Expected ArgumentException in ToUserUri for invalid path: '{invalid}'"
                    );
                }

                AssertThrows<ArgumentOutOfRangeException>(
                    () => _ = GodotSaveBackend.Create($"user://{_testRootFolder}/neg").WithSlot(-1),
                    "Negative slot must throw ArgumentOutOfRangeException."
                );
            }

            private void VerifySymlinkEscapeGuard()
            {
                if (_resolvedTestRoot is null)
                {
                    throw new InvalidOperationException("Test root not initialized.");
                }

                Directory.CreateDirectory(_resolvedTestRoot);
                _externalSymlinkTarget = Path.Combine(
                    Path.GetTempPath(),
                    $"unitykits_savedata_escape_{Guid.NewGuid():N}"
                );
                var existingExternalSub = Path.Combine(_externalSymlinkTarget, "existing_sub");
                Directory.CreateDirectory(existingExternalSub);
                var linkPath = Path.Combine(_resolvedTestRoot, "escape_link");
                var danglingLinkPath = Path.Combine(_resolvedTestRoot, "dangling_link");
                var danglingTarget = Path.Combine(Path.GetTempPath(), $"unitykits_savedata_missing_{Guid.NewGuid():N}");

                try
                {
                    Directory.CreateSymbolicLink(linkPath, _externalSymlinkTarget);
                    Directory.CreateSymbolicLink(danglingLinkPath, danglingTarget);
                }
                catch (IOException)
                {
                    return;
                }
                catch (UnauthorizedAccessException)
                {
                    return;
                }

                AssertThrows<ArgumentException>(
                    () => _ = GodotSavePaths.Resolve($"user://{_testRootFolder}/escape_link/sub"),
                    "Symbolic link escaping user:// must throw ArgumentException."
                );
                AssertThrows<ArgumentException>(
                    () => _ = GodotSavePaths.Resolve($"user://{_testRootFolder}/escape_link/existing_sub"),
                    "Existing subdirectory under escaping symbolic link must throw ArgumentException."
                );
                AssertThrows<ArgumentException>(
                    () => _ = GodotSavePaths.Resolve($"user://{_testRootFolder}/dangling_link"),
                    "Dangling symbolic link escaping user:// must throw ArgumentException."
                );
            }

            private async Task VerifyDirectBundleRoundtripAsync(CancellationToken ct)
            {
                var userPath = $"user://{_testRootFolder}/bundle";
                var writer = GodotSaveBackend.Create(userPath);
                AssertTrue(writer.UserPath == userPath, $"Unexpected UserPath: {writer.UserPath}");
                AssertTrue(writer.Slot is null, "Slot should be null for default backend.");

                var initial = await writer.ReadAsync(ct);
                AssertTrue(initial is null, "Fresh user:// path should return null bundle.");

                var payload = new byte[] { 1, 2, 3, 42, 255 };
                await writer.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["raw"] = payload }), ct);
                AssertTrue(Directory.Exists(writer.RootDirectory), "RootDirectory should exist after WriteAsync.");

                var reader = new GodotSaveBackend($"{_testRootFolder}/bundle");
                AssertTrue(
                    string.Equals(reader.RootDirectory, writer.RootDirectory, StringComparison.Ordinal),
                    "Relative and user:// paths should resolve to the same RootDirectory."
                );

                var loaded = await reader.ReadAsync(ct);
                AssertTrue(loaded is not null, "Bundle should be read back from user://.");
                AssertTrue(loaded!.FormatVersion == 1, $"Unexpected FormatVersion: {loaded.FormatVersion}");
                AssertTrue(loaded.Documents.TryGetValue("raw", out var loadedBytes), "Document 'raw' missing.");
                AssertTrue(
                    loadedBytes!.AsSpan().SequenceEqual(payload),
                    "Readback payload bytes did not match written payload."
                );
            }

            private async Task VerifySessionRoundtripAsync(CancellationToken ct)
            {
                var userPath = $"user://{_testRootFolder}/session";
                var backend = GodotSaveBackend.Create(userPath);

                await using (var session = new SandboxSaveSession(backend))
                {
                    var initialLoad = await session.LoadAsync(ct);
                    AssertTrue(!initialLoad.Found, "Fresh session LoadAsync should report Found=false.");
                    AssertTrue(session.Profile.Value.Name == "Hero", "Default profile Name mismatch.");
                    session.Profile.Replace(new SandboxPlayerProfile("Kuwana", 12, 345.5f));
                    session.Inventory.Upsert(new SandboxInventoryItem("potion", 5));
                    session.Inventory.Upsert(new SandboxInventoryItem("sword", 1));
                    AssertTrue(session.IsDirty, "Session should be dirty before CommitAsync.");
                    await session.CommitAsync(ct);
                    AssertTrue(!session.IsDirty, "Session should be clean after CommitAsync.");
                }

                await using var reloaded = await SandboxSaveSession.OpenAsync(GodotSaveBackend.Create(userPath), ct);
                AssertTrue(reloaded.IsLoaded, "Reloaded session should report IsLoaded.");
                AssertTrue(
                    reloaded.LastLoadedFormatVersion == SaveSession.CurrentFormatVersion,
                    $"Unexpected LastLoadedFormatVersion: {reloaded.LastLoadedFormatVersion}"
                );
                AssertTrue(reloaded.Profile.Value.Name == "Kuwana", "Reloaded profile Name mismatch.");
                AssertTrue(reloaded.Profile.Value.Level == 12, "Reloaded profile Level mismatch.");
                AssertTrue(
                    MathF.Abs(reloaded.Profile.Value.PlayTimeSeconds - 345.5f) < 0.001f,
                    "Reloaded profile PlayTimeSeconds mismatch."
                );
                AssertTrue(reloaded.Inventory.Count == 2, "Reloaded inventory count mismatch.");
                AssertTrue(reloaded.Inventory["potion"].Quantity == 5, "Reloaded potion quantity mismatch.");
                AssertTrue(reloaded.Inventory["sword"].Quantity == 1, "Reloaded sword quantity mismatch.");
            }

            private async Task VerifySlotIsolationAsync(CancellationToken ct)
            {
                var baseBackend = GodotSaveBackend.Create($"user://{_testRootFolder}/slots");
                var slot0 = baseBackend.WithSlot(0);
                var slot1 = baseBackend.WithSlot(1);
                AssertTrue(slot0.Slot == 0, "Slot 0 property mismatch.");
                AssertTrue(slot1.Slot == 1, "Slot 1 property mismatch.");
                AssertTrue(
                    string.Equals(slot0.RootDirectory, baseBackend.RootDirectory, StringComparison.Ordinal),
                    "WithSlot should preserve parent RootDirectory."
                );

                await using (var s0 = await SandboxSaveSession.OpenAsync(slot0, ct))
                {
                    s0.Profile.Replace(new SandboxPlayerProfile("SlotZero", 7, 10f));
                    await s0.CommitAsync(ct);
                }

                await using (var s1 = await SandboxSaveSession.OpenAsync(slot1, ct))
                {
                    s1.Profile.Replace(new SandboxPlayerProfile("SlotOne", 99, 200f));
                    await s1.CommitAsync(ct);
                }

                await using var r0 = await SandboxSaveSession.OpenAsync(baseBackend.WithSlot(0), ct);
                await using var r1 = await SandboxSaveSession.OpenAsync(baseBackend.WithSlot(1), ct);
                AssertTrue(r0.Profile.Value.Name == "SlotZero" && r0.Profile.Value.Level == 7, "Slot 0 mismatch.");
                AssertTrue(r1.Profile.Value.Name == "SlotOne" && r1.Profile.Value.Level == 99, "Slot 1 mismatch.");
            }

            private async Task VerifyCompressedEncryptedRoundtripAsync(CancellationToken ct)
            {
                var userPath = $"user://{_testRootFolder}/secure";
                var key = new byte[32];
                for (var i = 0; i < key.Length; i++)
                {
                    key[i] = (byte)(i + 1);
                }

                using (var writeBackend = GodotSaveBackend.Create(userPath).WithCompression().WithEncryption(key))
                {
                    await using var writer = await SandboxSaveSession.OpenAsync(writeBackend, ct);
                    writer.Profile.Replace(new SandboxPlayerProfile("EncryptedHero", 50, 999.25f));
                    await writer.CommitAsync(ct);
                }

                using (var readBackend = GodotSaveBackend.Create(userPath).WithCompression().WithEncryption(key))
                {
                    await using var reader = await SandboxSaveSession.OpenAsync(readBackend, ct);
                    AssertTrue(reader.IsLoaded, "Encrypted session should load.");
                    AssertTrue(
                        reader.Profile.Value.Name == "EncryptedHero" && reader.Profile.Value.Level == 50,
                        "Encrypted session roundtrip mismatch."
                    );
                }
            }

            private async Task VerifyCancellationPropagationAsync()
            {
                var backend = GodotSaveBackend.Create($"user://{_testRootFolder}/cancel");
                using var canceled = new CancellationTokenSource();
                canceled.Cancel();

                var readCanceled = false;
                try
                {
                    _ = await backend.ReadAsync(canceled.Token);
                }
                catch (OperationCanceledException)
                {
                    readCanceled = true;
                }

                AssertTrue(readCanceled, "ReadAsync with canceled token must throw OperationCanceledException.");

                var writeCanceled = false;
                try
                {
                    await backend.WriteAsync(
                        new SaveBundle(1, new Dictionary<string, byte[]> { ["k"] = [1] }),
                        canceled.Token
                    );
                }
                catch (OperationCanceledException)
                {
                    writeCanceled = true;
                }

                AssertTrue(writeCanceled, "WriteAsync with canceled token must throw OperationCanceledException.");
            }

            public void Dispose()
            {
                _cts.Cancel();

                if (_runTask is { IsCompleted: false } pending)
                {
                    try
                    {
                        pending.Wait(TimeSpan.FromSeconds(2));
                    }
                    catch (Exception)
                    {
                        // キャンセル・中断時の例外を観測済みにして未観測タスク例外を防ぐ
                    }
                }
                else if (_runTask is { IsFaulted: true } faulted)
                {
                    _ = faulted.Exception;
                }

                _cts.Dispose();
                DeleteDirectorySafe(_resolvedTestRoot);
                DeleteDirectorySafe(_externalSymlinkTarget);
            }

            private static void DeleteDirectorySafe(string? path)
            {
                if (string.IsNullOrEmpty(path) || !Directory.Exists(path))
                {
                    return;
                }

                try
                {
                    Directory.Delete(path, recursive: true);
                }
                catch (IOException ex)
                {
                    GD.PrintErr($"[WARN] Failed to cleanup '{path}': {ex.Message}");
                }
                catch (UnauthorizedAccessException ex)
                {
                    GD.PrintErr($"[WARN] Failed to cleanup '{path}': {ex.Message}");
                }
            }

            private static void AssertThrows<TException>(Action action, string message)
                where TException : Exception
            {
                try
                {
                    action();
                }
                catch (TException)
                {
                    return;
                }

                throw new InvalidOperationException(message);
            }
        }

        private sealed class NavigationGodotTransitionCase : ISandboxTestCase
        {
            public const string CaseName = "Navigation.Godot_ScreenAndPackedSceneTransitions";

            private sealed class NavHomeRoute : ScreenRoute { }

            private sealed class NavOverlayRoute : ScreenRoute { }

            private sealed class NavSubPageRoute : ScreenRoute { }

            private sealed class NavConfirmRoute : ScreenRoute<string> { }

            private sealed class NavDetailTabRoute : ScreenRoute { }

            private sealed class NavDetailSubRoute : ScreenRoute { }

            private sealed class NavTitleState
            {
                public int VisitCount { get; init; }
            }

            private sealed class NavControlScreen<TRoute> : Screen<TRoute>
                where TRoute : ScreenRoute
            {
                public NavControlScreen(LowerScreenPolicy policy)
                {
                    Policy = policy;
                }

                public LowerScreenPolicy Policy { get; }

                public override LowerScreenPolicy LowerScreenPolicy => Policy;

                public bool Entered { get; private set; }

                public bool Exited { get; private set; }

                public override ValueTask OnEnterAsync(
                    TRoute route,
                    ScreenEnterContext context,
                    CancellationToken cancellationToken
                )
                {
                    Entered = true;
                    return default;
                }

                public override ValueTask OnExitAsync(CancellationToken cancellationToken)
                {
                    Exited = true;
                    return default;
                }
            }

            private sealed class NavConfirmScreen : Screen<NavConfirmRoute, string>
            {
                public override ValueTask OnEnterAsync(
                    NavConfirmRoute route,
                    ScreenEnterContext context,
                    CancellationToken cancellationToken
                )
                {
                    Complete("confirmed");
                    return default;
                }
            }

            private sealed class NavTitleSceneHandler : SceneHandler<NavTitleState>
            {
                public int EnterCount { get; private set; }

                public int RestoredVisitCount { get; private set; }

                protected override ValueTask OnEnterAsync(
                    SceneEnterContext context,
                    NavTitleState? restoredState,
                    CancellationToken cancellationToken
                )
                {
                    EnterCount++;
                    if (restoredState is not null)
                    {
                        RestoredVisitCount = restoredState.VisitCount;
                    }

                    return default;
                }

                protected override NavTitleState? CaptureState() =>
                    new() { VisitCount = EnterCount + RestoredVisitCount };
            }

            private sealed class NavDetailSceneHandler : SceneHandler
            {
                public string? ReceivedArg { get; private set; }

                public override ValueTask OnEnterAsync(SceneEnterContext context, CancellationToken cancellationToken)
                {
                    if (context.TryGetArgument<string>(out var arg))
                    {
                        ReceivedArg = arg;
                    }

                    return default;
                }
            }

            private readonly Node _host;
            private readonly CancellationTokenSource _cts = new();
            private Control? _caseRoot;
            private Task? _runTask;

            public NavigationGodotTransitionCase(Node host)
            {
                _host = host;
            }

            public string Name => CaseName;

            public void Start()
            {
                _caseRoot = new Control { Name = "UnityKits_NavigationGodotCaseRoot" };
                _host.AddChild(_caseRoot);
                _runTask = RunAllAsync(_cts.Token);
            }

            public bool Step(float delta)
            {
                if (_runTask is null)
                {
                    return false;
                }

                if (!_runTask.IsCompleted)
                {
                    return false;
                }

                _runTask.GetAwaiter().GetResult();
                return true;
            }

            private async Task RunAllAsync(CancellationToken ct)
            {
                await VerifyScreenTransitionsAsync(ct);
                await VerifyPackedSceneTransitionsAsync(ct);
            }

            private async Task VerifyScreenTransitionsAsync(CancellationToken ct)
            {
                var homeNode = new Control { Name = "HomeScreen", Visible = false };
                var homeBlocker = new ColorRect { Name = "HomeBlocker", Visible = false };
                var overlayNode = new Control { Name = "OverlayScreen", Visible = false };
                var subPageNode = new Control { Name = "SubPageScreen", Visible = false };
                var confirmNode = new Control { Name = "ConfirmScreen", Visible = false };

                homeNode.AddChild(homeBlocker);
                _caseRoot!.AddChild(homeNode);
                _caseRoot.AddChild(overlayNode);
                _caseRoot.AddChild(subPageNode);
                _caseRoot.AddChild(confirmNode);

                var homeScreen = new NavControlScreen<NavHomeRoute>(LowerScreenPolicy.KeepVisible);
                var overlayScreen = new NavControlScreen<NavOverlayRoute>(LowerScreenPolicy.KeepVisible);
                var subPageScreen = new NavControlScreen<NavSubPageRoute>(LowerScreenPolicy.Hide);
                var confirmScreen = new NavConfirmScreen();

                await using var navigator = ScreenNavigator
                    .Create()
                    .Add<NavHomeRoute>(() => homeScreen, _ => new CanvasItemScreenPresentation(homeNode, homeBlocker))
                    .Add<NavOverlayRoute>(() => overlayScreen, _ => new CanvasItemScreenPresentation(overlayNode))
                    .Add<NavSubPageRoute>(() => subPageScreen, _ => new CanvasItemScreenPresentation(subPageNode))
                    .Add<NavConfirmRoute>(() => confirmScreen, _ => new CanvasItemScreenPresentation(confirmNode))
                    .Build();

                await navigator.PushAsync(new NavHomeRoute(), ct);
                AssertTrue(
                    homeScreen.Entered && homeNode.Visible && !homeBlocker.Visible,
                    "Home screen must be visible without blocker."
                );

                await navigator.PushAsync(new NavOverlayRoute(), ct);
                AssertTrue(
                    overlayScreen.Entered && homeNode.Visible && homeBlocker.Visible && overlayNode.Visible,
                    "KeepVisible must keep home visible and enable input blocker."
                );

                await navigator.PushAsync(new NavSubPageRoute(), ct);
                AssertTrue(
                    subPageScreen.Entered && !overlayNode.Visible && subPageNode.Visible,
                    "Hide policy must hide overlay node."
                );

                var result = await navigator.CallAsync<string>(new NavConfirmRoute(), ct);
                AssertTrue(result.TryGetValue(out var value) && value == "confirmed", "CallAsync result mismatch.");

                AssertTrue(await navigator.TryGoBackAsync(ct), "First TryGoBackAsync must pop SubPage.");
                AssertTrue(
                    subPageScreen.Exited && !subPageNode.Visible && overlayNode.Visible,
                    "Overlay must become visible again after popping SubPage."
                );

                AssertTrue(await navigator.TryGoBackAsync(ct), "Second TryGoBackAsync must pop Overlay.");
                AssertTrue(
                    overlayScreen.Exited && !overlayNode.Visible && homeNode.Visible && !homeBlocker.Visible,
                    "Home blocker must turn off after popping Overlay."
                );
                AssertTrue(!(await navigator.TryGoBackAsync(ct)), "Root screen cannot go back.");
            }

            private async Task VerifyPackedSceneTransitionsAsync(CancellationToken ct)
            {
                var sceneContainer = new Control { Name = "SceneContainer" };
                _caseRoot!.AddChild(sceneContainer);

                NavSandboxSceneContentNode? activeContent = null;
                var backend = new GodotSceneBackend(sceneContainer, root =>
                {
                    if (root is not NavSandboxSceneContentNode content)
                    {
                        return null;
                    }

                    if (content.Name.ToString().Contains("Title", StringComparison.Ordinal))
                    {
                        content.Handler ??= new NavTitleSceneHandler();
                    }
                    else if (content.Name.ToString().Contains("Detail", StringComparison.Ordinal))
                    {
                        content.Handler ??= new NavDetailSceneHandler();
                        if (content.ScreenNavigator is null)
                        {
                            var tabNode = new Control { Name = "DetailTab", Visible = false };
                            var subNode = new Control { Name = "DetailSub", Visible = false };
                            content.AddChild(tabNode);
                            content.AddChild(subNode);
                            content.ScreenNavigator = ScreenNavigator
                                .Create()
                                .Add<NavDetailTabRoute>(
                                    () => new NavControlScreen<NavDetailTabRoute>(LowerScreenPolicy.KeepVisible),
                                    _ => new CanvasItemScreenPresentation(tabNode)
                                )
                                .Add<NavDetailSubRoute>(
                                    () => new NavControlScreen<NavDetailSubRoute>(LowerScreenPolicy.Hide),
                                    _ => new CanvasItemScreenPresentation(subNode)
                                )
                                .Build();
                        }
                    }

                    activeContent = content;
                    return content;
                });

                using var navigator = new SceneNavigator(backend);
                var maxProgress = 0f;
                navigator.TransitionProgressChanged += v =>
                {
                    if (v > maxProgress)
                    {
                        maxProgress = v;
                    }
                };

                var titleSource = new PackedSceneSource("res://Scenes/NavTitleScene.tscn");
                var detailSource = new PackedSceneSource("res://Scenes/NavDetailScene.tscn");

                await navigator.PushAsync(titleSource, ct);
                AssertTrue(navigator.Count == 1, "Title scene must be pushed.");
                AssertTrue(sceneContainer.GetChildCount() == 1, "Container must hold Title scene node.");
                AssertTrue(MathF.Abs(maxProgress - 1f) < 1e-4f, "Progress must reach 1.0.");

                await navigator.To(detailSource).WithArgument("item-42").PushAsync(ct);
                AssertTrue(navigator.Count == 2, "Detail scene must be pushed.");
                AssertTrue(navigator.Current?.Name == "NavDetailScene", "Current scene name mismatch.");
                var detailHandler = activeContent?.Handler as NavDetailSceneHandler;
                AssertTrue(detailHandler?.ReceivedArg == "item-42", "Detail scene argument mismatch.");

                var detailScreenNav = activeContent?.ScreenNavigator;
                AssertTrue(detailScreenNav is not null, "Detail ScreenNavigator must be resolved.");
                await detailScreenNav!.PushAsync(new NavDetailTabRoute(), ct);
                await detailScreenNav.PushAsync(new NavDetailSubRoute(), ct);
                AssertTrue(detailScreenNav.Count == 2, "Detail screen stack must have 2 entries.");

                AssertTrue(
                    await NavigationBackCoordinator.TryGoBackAsync(detailScreenNav, navigator, ct),
                    "Back coordinator must handle inner screen first."
                );
                AssertTrue(detailScreenNav.Count == 1 && navigator.Count == 2, "Inner screen should pop before scene.");

                AssertTrue(
                    await NavigationBackCoordinator.TryGoBackAsync(detailScreenNav, navigator, ct),
                    "Back coordinator must pop scene when inner screen cannot go back."
                );
                AssertTrue(navigator.Count == 1 && navigator.Current?.Name == "NavTitleScene", "Must return to Title.");
                var restoredTitleHandler = activeContent?.Handler as NavTitleSceneHandler;
                AssertTrue(restoredTitleHandler?.RestoredVisitCount == 1, "Title scene state must be restored.");

                using var canceled = new CancellationTokenSource();
                canceled.Cancel();
                var canceledOk = false;
                try
                {
                    await navigator.PushAsync(detailSource, canceled.Token);
                }
                catch (OperationCanceledException)
                {
                    canceledOk = true;
                }

                AssertTrue(canceledOk && navigator.Count == 1, "Canceled push must throw and keep stack unchanged.");

                var missingOk = false;
                try
                {
                    await navigator.PushAsync(new PackedSceneSource("res://Scenes/DoesNotExist.tscn"), ct);
                }
                catch (SceneLoadException)
                {
                    missingOk = true;
                }

                AssertTrue(missingOk, "Missing PackedScene path must throw SceneLoadException.");

                await VerifyPackedSceneEdgeCasesAndCleanupsAsync(ct);
            }

            private sealed class TrackingAsyncCleanup : IAsyncDisposable
            {
                public bool Disposed { get; private set; }

                public ValueTask DisposeAsync()
                {
                    Disposed = true;
                    return default;
                }
            }

            private sealed class UnsupportedSceneSource : SceneSource
            {
                public override string Name => "Unsupported";
            }

            private async Task VerifyPackedSceneEdgeCasesAndCleanupsAsync(CancellationToken ct)
            {
                // PackedSceneSource 等価性と引数検証
                var pathA = new PackedSceneSource("res://Scenes/NavTitleScene.tscn");
                var pathB = new PackedSceneSource("res://Scenes/NavTitleScene.tscn");
                AssertTrue(
                    pathA.Equals(pathB) && pathA.GetHashCode() == pathB.GetHashCode(),
                    "Path PackedSceneSource equality mismatch."
                );

                var argExOk = false;
                try
                {
                    _ = new PackedSceneSource("   ");
                }
                catch (ArgumentException)
                {
                    argExOk = true;
                }
                AssertTrue(argExOk, "Whitespace path must throw ArgumentException.");

                // contentResolver 未指定（既定の IGodotSceneContent 自動解決）と PackedScene 直接指定 + AsyncCleanups
                var defaultContainer = new Control { Name = "DefaultResolverContainer" };
                _caseRoot!.AddChild(defaultContainer);
                var defaultBackend = new GodotSceneBackend(defaultContainer);

                var packed = ResourceLoader.Load<PackedScene>("res://Scenes/NavTitleScene.tscn");
                AssertTrue(packed is not null, "ResourceLoader must load NavTitleScene.tscn.");
                var instanceSourceA = new PackedSceneSource(packed!);
                var instanceSourceB = new PackedSceneSource(packed!);
                AssertTrue(
                    instanceSourceA.Equals(instanceSourceB)
                        && instanceSourceA.GetHashCode() == instanceSourceB.GetHashCode(),
                    "Instance PackedSceneSource equality mismatch."
                );

                var handle = await defaultBackend.LoadAsync(instanceSourceA, default, null, ct);
                var godotHandle = (GodotSceneHandle)handle;
                AssertTrue(godotHandle.RootNode is Control c && !c.Visible, "Scene must stay hidden until Activate.");
                godotHandle.Activate();
                AssertTrue(((Control)godotHandle.RootNode).Visible, "Activate must make scene visible.");

                var contentNode = (NavSandboxSceneContentNode)godotHandle.RootNode;
                var cleanup = new TrackingAsyncCleanup();
                contentNode.Cleanups.Add(cleanup);
                AssertTrue(godotHandle.AsyncCleanups.Count == 1, "Default resolver must expose AsyncCleanups.");

                // 並行 UnloadAsync と冪等性
                await Task.WhenAll(godotHandle.UnloadAsync().AsTask(), godotHandle.UnloadAsync().AsTask());
                await godotHandle.UnloadAsync();
                AssertTrue(godotHandle.IsUnloaded, "Handle must be marked unloaded.");
                AssertTrue(godotHandle.Handler is null, "Disposed handle must not return cached content.");

                // 非 PackedSceneSource 拒否
                var unsupportedOk = false;
                try
                {
                    await defaultBackend.LoadAsync(new UnsupportedSceneSource(), default, null, ct);
                }
                catch (ArgumentException)
                {
                    unsupportedOk = true;
                }
                AssertTrue(unsupportedOk, "Non-PackedSceneSource must throw ArgumentException.");

                // ツリー外コンテナでのパス指定ロード拒否
                var detachedContainer = new Node { Name = "DetachedContainer" };
                var detachedBackend = new GodotSceneBackend(detachedContainer);
                var detachedOk = false;
                try
                {
                    await detachedBackend.LoadAsync(pathA, default, null, ct);
                }
                catch (InvalidOperationException)
                {
                    detachedOk = true;
                }
                finally
                {
                    detachedContainer.Free();
                }
                AssertTrue(detachedOk, "Detached container must throw InvalidOperationException.");

                // SceneNavigator 経由で AsyncCleanups が DisposeAsync されること
                using var nav = new SceneNavigator(defaultBackend);
                await nav.PushAsync(instanceSourceA, ct);
                var pushedContainerChild = (NavSandboxSceneContentNode)
                    defaultContainer.GetChild(defaultContainer.GetChildCount() - 1);
                pushedContainerChild.Cleanups.Add(cleanup);
                await nav.ResetAsync(new PackedSceneSource("res://Scenes/NavDetailScene.tscn"), ct);
                AssertTrue(cleanup.Disposed, "AsyncCleanups must be disposed on scene exit.");
            }

            public void Dispose()
            {
                _cts.Cancel();

                if (_runTask is { IsCompleted: false } pending)
                {
                    _ = pending.ContinueWith(
                        static t => _ = t.Exception,
                        CancellationToken.None,
                        TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                        TaskScheduler.Default
                    );
                }
                else if (_runTask is { IsFaulted: true } faulted)
                {
                    _ = faulted.Exception;
                }

                _cts.Dispose();

                if (_caseRoot is not null && GodotObject.IsInstanceValid(_caseRoot) && !_caseRoot.IsQueuedForDeletion())
                {
                    _caseRoot.GetParent()?.RemoveChild(_caseRoot);
                    _caseRoot.QueueFree();
                }

                _caseRoot = null;
            }
        }
    }
}
