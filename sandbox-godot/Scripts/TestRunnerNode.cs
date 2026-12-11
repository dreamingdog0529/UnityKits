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
using UnityKits.Localization;
using UnityKits.Localization.Godot;
using UnityKits.Logging;
using UnityKits.Navigation;
using UnityKits.Navigation.Godot;
using UnityKits.Pathfinding;
using UnityKits.Pathfinding.Godot;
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
                (PathfindingGodotNavigationCase.CaseName, () => new PathfindingGodotNavigationCase(this)),
                (LocalizationGodotCase.CaseName, () => new LocalizationGodotCase(this)),
                (AudioGodotCase.CaseName, () => new AudioGodotCase(this)),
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

        private sealed class PathfindingGodotNavigationCase : ISandboxTestCase
        {
            public const string CaseName = "Pathfinding.Godot_NavigationServerPathAndAvoidance";

            private readonly Node _runnerRoot;
            private readonly List<Rid> _regionRids = [];
            private readonly List<NavigationMesh> _navMeshes = [];
            private readonly List<PathWaypoint> _waypointBuffer = [];
            private Node? _caseRoot;
            private Node? _reparentTarget;
            private GodotPathfindingWorld? _world;
            private IDisposable? _driverAttachment;
            private GodotPathfindingObstacleNode? _obstacleNode;
            private PathRequestHandle _requestHandle;
            private PathRequestHandle _cancelledHandle;
            private Task<PathQueryResult>? _asyncQuery;
            private AvoidanceAgentHandle _agentA;
            private AvoidanceAgentHandle _agentB;
            private AvoidanceAgentHandle _agentDisabled;
            private uint _lastObservedVolumeVersion;
            private uint _versionBeforeObstacleMove;
            private int _pathCompletedCount;
            private int _pathInvalidatedCount;
            private int _phase;
            private int _waitFrames;

            public PathfindingGodotNavigationCase(Node runnerRoot)
            {
                _runnerRoot = runnerRoot;
            }

            public string Name => CaseName;

            public void Start()
            {
                VerifyMathConversions();

                _caseRoot = new Node { Name = "PathfindingGodotCaseRoot" };
                _reparentTarget = new Node { Name = "PathfindingGodotReparentTarget" };
                _runnerRoot.AddChild(_caseRoot);
                _runnerRoot.AddChild(_reparentTarget);

                _world = GodotPathfindingWorld.CreateOwnedMap();
                _world.PathCompleted += OnPathCompleted;
                _world.PathInvalidated += OnPathInvalidated;
                _world.VolumeUpdated += OnVolumeUpdated;

                RegisterNavigationRegions(_world.NavigationMap);

                _driverAttachment = _world.AttachToNode(_caseRoot);

                var duplicateRejected = false;
                try
                {
                    using var _ = _world.AttachToNode(_caseRoot);
                }
                catch (InvalidOperationException)
                {
                    duplicateRejected = true;
                }
                AssertTrue(duplicateRejected, "Duplicate AttachToNode on the same world must throw.");

                _phase = 0;
                _waitFrames = 0;
            }

            public bool Step(float delta)
            {
                var world = _world ?? throw new InvalidOperationException("World is not initialized.");

                // Phase 0: NavigationServer3D の非同期マップ・全リージョン同期完了を待機
                if (_phase == 0)
                {
                    _waitFrames++;
                    var probe = NavigationServer3D.MapGetClosestPoint(world.NavigationMap, new Vector3(1f, 0f, 1f));
                    var allRegionsReady = _regionRids.Count == 3;
                    for (var i = 0; i < _regionRids.Count; i++)
                    {
                        if (NavigationServer3D.RegionGetIterationId(_regionRids[i]) == 0u)
                        {
                            allRegionsReady = false;
                            break;
                        }
                    }

                    var area1Probe = NavigationServer3D.MapGetPath(
                        world.NavigationMap,
                        new Vector3(1f, 0f, -8f),
                        new Vector3(3f, 0f, -8f),
                        optimize: false,
                        navigationLayers: 1u << 1
                    );
                    if (
                        world.MapIterationId == 0u
                        || !allRegionsReady
                        || probe.DistanceTo(new Vector3(1f, 0f, 1f)) > 0.5f
                        || area1Probe.Length < 2
                    )
                    {
                        AssertTrue(
                            _waitFrames < 30,
                            $"NavigationServer3D map did not synchronize in time (frames={_waitFrames}, mapIter={world.MapIterationId}, allRegionsReady={allRegionsReady}, probe={probe}, area1Len={area1Probe.Length})."
                        );
                        return false;
                    }

                    VerifyDetourAndLayerPathfinding(world);
                    StartAsyncAndObstacleChecks(world);
                    _phase = 1;
                    return false;
                }

                // Phase 1: GodotPathfindingHostNode._Process による自動 Tick で非同期クエリ完了を確認
                if (_phase == 1)
                {
                    if (_asyncQuery is null || !_asyncQuery.IsCompleted)
                    {
                        return false;
                    }

                    AssertTrue(_asyncQuery.IsCompletedSuccessfully, "FindPathAsync must complete successfully.");
                    var asyncResult = _asyncQuery.Result;
                    AssertTrue(
                        asyncResult.Status == PathStatus.Complete && asyncResult.Count >= 3,
                        $"Expected async Complete detour path (>=3 waypoints), got {asyncResult.Status} ({asyncResult.Count})."
                    );

                    AssertTrue(
                        _pathCompletedCount >= 1,
                        $"PathCompleted event must fire on RequestPath completion (got {_pathCompletedCount})."
                    );
                    AssertTrue(
                        world.TryGetResult(_requestHandle, out var handleResult)
                            && handleResult.Status == PathStatus.Complete
                            && handleResult.Count >= 3,
                        "TryGetResult must return the completed RequestPath detour."
                    );
                    AssertTrue(
                        !world.TryGetResult(_cancelledHandle, out _),
                        "Cancelled request must not appear in completed results."
                    );

                    // Reparent 耐性と障害物ノードの移動同期によるダーティ通知を確認
                    var driverNode = _caseRoot!.GetNode<GodotPathfindingHostNode>("UnityKits_PathfindingDriver");
                    driverNode.Reparent(_reparentTarget!);
                    AssertTrue(driverNode.HasWorld, "GodotPathfindingHostNode must keep world across Reparent.");

                    _versionBeforeObstacleMove = world.WorldVersion;
                    _obstacleNode!.Position = new Vector3(4f, 0f, 7f);
                    _phase = 2;
                    _waitFrames = 0;
                    return false;
                }

                // Phase 2: 障害物移動同期 + 自動 Tick による WorldVersion 更新・PathInvalidated 発火、および回避検証
                if (_phase == 2)
                {
                    _waitFrames++;
                    if (_lastObservedVolumeVersion <= _versionBeforeObstacleMove && _waitFrames < 10)
                    {
                        return false;
                    }

                    AssertTrue(
                        world.WorldVersion > _versionBeforeObstacleMove
                            && _lastObservedVolumeVersion == world.WorldVersion,
                        $"Expected WorldVersion > {_versionBeforeObstacleMove} after obstacle update, got {world.WorldVersion} (event={_lastObservedVolumeVersion})."
                    );
                    AssertTrue(
                        _pathInvalidatedCount >= 1,
                        $"Expected PathInvalidated after obstacle update, got {_pathInvalidatedCount}."
                    );

                    world.ReleaseHandle(_requestHandle);
                    AssertTrue(
                        !world.TryGetResult(_requestHandle, out _),
                        "Released handle must no longer return a result."
                    );

                    VerifyAvoidanceAgents(world);
                    _phase = 3;
                    _waitFrames = 0;
                    return false;
                }

                // Phase 3: RVO2 コールバックによる実際の回避偏向・減速および無効エージェント直進を確認
                _waitFrames++;
                var hasSafeA = world.Avoidance.TryGetSafeVelocity(_agentA, out var safeA);
                var hasSafeB = world.Avoidance.TryGetSafeVelocity(_agentB, out var safeB);
                var hasSafeDisabled = world.Avoidance.TryGetSafeVelocity(_agentDisabled, out var safeDisabled);
                AssertTrue(
                    hasSafeA && hasSafeB && hasSafeDisabled,
                    "TryGetSafeVelocity must succeed for all active avoidance agents."
                );

                // 正面衝突配置 (+4,0,0) vs (-4,0,0) で RVO2 が実際に横偏向または減速を算出するまで待機
                var rvoDeflected =
                    MathF.Abs(safeA.Z) > 0.01f || safeA.X < 3.9f || MathF.Abs(safeB.Z) > 0.01f || safeB.X > -3.9f;
                if (!rvoDeflected && _waitFrames < 30)
                {
                    return false;
                }

                AssertTrue(
                    rvoDeflected,
                    $"RVO2 avoidance callback did not deflect or decelerate head-on agents within {_waitFrames} frames (safeA={safeA}, safeB={safeB})."
                );
                AssertTrue(
                    safeA.Length <= 4.01f && float.IsFinite(safeA.X) && float.IsFinite(safeA.Z),
                    $"Agent A safe velocity out of bounds: {safeA}."
                );
                AssertTrue(
                    safeB.Length <= 4.01f && float.IsFinite(safeB.X) && float.IsFinite(safeB.Z),
                    $"Agent B safe velocity out of bounds: {safeB}."
                );
                AssertTrue(
                    MathF.Abs(safeDisabled.X - 4f) < 0.01f && MathF.Abs(safeDisabled.Z) < 0.01f,
                    $"AvoidanceQuality.Disabled agent must keep clamped preferred velocity (4,0,0), got {safeDisabled}."
                );
                AssertTrue(world.Avoidance.RemoveAgent(_agentA), "RemoveAgent A must succeed.");
                AssertTrue(world.Avoidance.RemoveAgent(_agentB), "RemoveAgent B must succeed.");
                AssertTrue(world.Avoidance.RemoveAgent(_agentDisabled), "RemoveAgent Disabled must succeed.");
                AssertTrue(world.Avoidance.ActiveAgentCount == 0, "ActiveAgentCount must return to 0.");

                // ゼロスケールを含む極端なスケール変更でも例外・NaN なく同期できること
                _obstacleNode!.Scale = new Vector3(2f, 1.5f, 0.5f);
                _obstacleNode.SyncNow();
                _obstacleNode.Scale = Vector3.Zero;
                _obstacleNode.SyncNow();
                _obstacleNode.Unbind();
                AssertTrue(!_obstacleNode.IsBound, "ObstacleNode must report unbound after Unbind.");

                VerifyEdgeCasesAndDisposal(world);

                return true;
            }

            public void Dispose()
            {
                if (_world is not null)
                {
                    _world.PathCompleted -= OnPathCompleted;
                    _world.PathInvalidated -= OnPathInvalidated;
                    _world.VolumeUpdated -= OnVolumeUpdated;
                }

                if (_obstacleNode is not null && GodotObject.IsInstanceValid(_obstacleNode))
                {
                    _obstacleNode.Unbind();
                }

                _driverAttachment?.Dispose();
                _driverAttachment = null;

                for (var i = 0; i < _regionRids.Count; i++)
                {
                    var rid = _regionRids[i];
                    if (rid.IsValid)
                    {
                        NavigationServer3D.RegionSetMap(rid, default);
                        NavigationServer3D.FreeRid(rid);
                    }
                }

                _regionRids.Clear();
                for (var i = 0; i < _navMeshes.Count; i++)
                {
                    _navMeshes[i].Dispose();
                }

                _navMeshes.Clear();

                _world?.Dispose();
                _world = null;

                FreeNodeSafe(_obstacleNode);
                _obstacleNode = null;
                FreeNodeSafe(_caseRoot);
                _caseRoot = null;
                FreeNodeSafe(_reparentTarget);
                _reparentTarget = null;
            }

            private void OnPathCompleted(PathCompletedEventArgs args) => _pathCompletedCount++;

            private void OnPathInvalidated(PathInvalidatedEventArgs args) => _pathInvalidatedCount++;

            private void OnVolumeUpdated(uint version) => _lastObservedVolumeVersion = version;

            private void RegisterNavigationRegions(Rid mapRid)
            {
                // リージョン 1: コの字型（U 字型）通路（中央 x in (2,6), z in [0,6) は通過不可の穴）
                var uMesh = new NavigationMesh();
                uMesh.Vertices =
                [
                    // 左縦通路: x in [0,2], z in [0,8]
                    new Vector3(0f, 0f, 0f),
                    new Vector3(2f, 0f, 0f),
                    new Vector3(2f, 0f, 6f),
                    new Vector3(0f, 0f, 6f),
                    new Vector3(0f, 0f, 8f),
                    new Vector3(2f, 0f, 8f),
                    // 奥横通路: x in [2,6], z in [6,8]
                    new Vector3(6f, 0f, 6f),
                    new Vector3(6f, 0f, 8f),
                    // 右縦通路: x in [6,8], z in [0,8]
                    new Vector3(8f, 0f, 6f),
                    new Vector3(8f, 0f, 8f),
                    new Vector3(6f, 0f, 0f),
                    new Vector3(8f, 0f, 0f),
                ];
                uMesh.AddPolygon([0, 3, 2, 1]); // 左下
                uMesh.AddPolygon([3, 4, 5, 2]); // 左上コーナー
                uMesh.AddPolygon([2, 5, 7, 6]); // 奥横橋
                uMesh.AddPolygon([6, 7, 9, 8]); // 右上コーナー
                uMesh.AddPolygon([10, 6, 8, 11]); // 右下
                _navMeshes.Add(uMesh);

                var mainRegion = NavigationServer3D.RegionCreate();
                NavigationServer3D.RegionSetMap(mainRegion, mapRid);
                NavigationServer3D.RegionSetNavigationLayers(mainRegion, 1u);
                NavigationServer3D.RegionSetNavigationMesh(mainRegion, uMesh);
                _regionRids.Add(mainRegion);

                // リージョン 2: 分断アイランド（リージョン 1 と非接続）
                var islandMesh = new NavigationMesh();
                islandMesh.Vertices =
                [
                    new Vector3(20f, 0f, 0f),
                    new Vector3(24f, 0f, 0f),
                    new Vector3(24f, 0f, 4f),
                    new Vector3(20f, 0f, 4f),
                ];
                islandMesh.AddPolygon([0, 3, 2, 1]);
                _navMeshes.Add(islandMesh);

                var islandRegion = NavigationServer3D.RegionCreate();
                NavigationServer3D.RegionSetMap(islandRegion, mapRid);
                NavigationServer3D.RegionSetNavigationLayers(islandRegion, 1u);
                NavigationServer3D.RegionSetNavigationMesh(islandRegion, islandMesh);
                _regionRids.Add(islandRegion);

                // リージョン 3: Area 1 (bit 1 = 0b10) 専用フロア
                var area1Mesh = new NavigationMesh();
                area1Mesh.Vertices =
                [
                    new Vector3(0f, 0f, -10f),
                    new Vector3(4f, 0f, -10f),
                    new Vector3(4f, 0f, -6f),
                    new Vector3(0f, 0f, -6f),
                ];
                area1Mesh.AddPolygon([0, 3, 2, 1]);
                _navMeshes.Add(area1Mesh);

                var area1Region = NavigationServer3D.RegionCreate();
                NavigationServer3D.RegionSetMap(area1Region, mapRid);
                NavigationServer3D.RegionSetNavigationLayers(area1Region, 1u << 1);
                NavigationServer3D.RegionSetNavigationMesh(area1Region, area1Mesh);
                _regionRids.Add(area1Region);
            }

            private void VerifyDetourAndLayerPathfinding(GodotPathfindingWorld world)
            {
                var start = new Vector3(1f, 0f, 1f);
                var goal = new Vector3(7f, 0f, 1f);
                var groundProfile = AgentProfile.Ground();

                var detourStatus = world.Query(start, goal, in groundProfile).FindImmediate(_waypointBuffer);
                AssertTrue(
                    detourStatus == PathStatus.Complete,
                    $"Expected Complete for U-shaped detour, got {detourStatus}."
                );
                AssertTrue(
                    _waypointBuffer.Count >= 3,
                    $"Expected detour with >= 3 waypoints, got {_waypointBuffer.Count}."
                );

                var pathLength = 0f;
                var maxZ = float.NegativeInfinity;
                for (var i = 0; i < _waypointBuffer.Count; i++)
                {
                    var pos = _waypointBuffer[i].ToGodotPosition();
                    if (pos.Z > maxZ)
                    {
                        maxZ = pos.Z;
                    }

                    var normal = _waypointBuffer[i].ToGodotSurfaceNormal();
                    AssertTrue(normal.Y > 0.5f, $"Expected upward waypoint surface normal, got {normal}.");

                    if (i > 0)
                    {
                        pathLength += _waypointBuffer[i - 1].ToGodotPosition().DistanceTo(pos);
                    }
                }

                var straightDistance = start.DistanceTo(goal);
                AssertTrue(
                    pathLength > straightDistance + 4f && maxZ >= 5.5f,
                    $"Detour path must go around the central gap (len={pathLength:F2}, straight={straightDistance:F2}, maxZ={maxZ:F2})."
                );

                // 分断アイランドへの探索は Partial になること
                var partialStatus = world
                    .Query(start, new Vector3(22f, 0f, 2f), in groundProfile)
                    .FindImmediate(_waypointBuffer);
                AssertTrue(
                    partialStatus == PathStatus.Partial && _waypointBuffer.Count >= 1,
                    $"Expected Partial path to disconnected island, got {partialStatus} ({_waypointBuffer.Count})."
                );
                var lastPoint = _waypointBuffer[_waypointBuffer.Count - 1].ToGodotPosition();
                AssertTrue(lastPoint.X <= 8.5f, $"Partial path must stop on start island (lastPoint={lastPoint}).");

                // AreaMask -> navigation_layers フィルタリング
                var area1OnlyProfile = AgentProfile.Ground(areaMask: 1u << 1);
                var area1Status = world
                    .Query(new Vector3(1f, 0f, -8f), new Vector3(3f, 0f, -8f), in area1OnlyProfile)
                    .FindImmediate(_waypointBuffer);
                AssertTrue(
                    area1Status == PathStatus.Complete && _waypointBuffer.Count >= 2,
                    $"Expected Complete on Area 1 layer, got {area1Status}."
                );

                // 不許可レイヤー上（Area 1）のゴールへ Area 0 のみ許可で探索した場合は Complete にならず Partial であること
                var area0OnlyProfile = AgentProfile.Ground(areaMask: 1u << 0);
                var disallowedGoalStatus = world
                    .Query(start, new Vector3(2f, 0f, -8f), in area0OnlyProfile)
                    .FindImmediate(_waypointBuffer);
                AssertTrue(
                    disallowedGoalStatus == PathStatus.Partial,
                    $"Goal on disallowed layer must return Partial (not Complete), got {disallowedGoalStatus}."
                );

                var noneAllowedProfile = AgentProfile.Ground(areaMask: 0u);
                var blockedStatus = world.Query(start, goal, in noneAllowedProfile).FindImmediate(_waypointBuffer);
                AssertTrue(
                    blockedStatus == PathStatus.Unreachable,
                    $"Expected Unreachable when AreaMask == 0, got {blockedStatus}."
                );
            }

            private void StartAsyncAndObstacleChecks(GodotPathfindingWorld world)
            {
                var start = new Vector3(1f, 0f, 1f);
                var goal = new Vector3(7f, 0f, 1f);
                var profile = AgentProfile.Ground();

                _requestHandle = world.RequestPath(start.ToNavVec3(), goal.ToNavVec3(), in profile);
                _cancelledHandle = world.RequestPath(start.ToNavVec3(), goal.ToNavVec3(), in profile);
                AssertTrue(world.CancelRequest(_cancelledHandle), "CancelRequest must return true for pending handle.");

                _asyncQuery = world.Query(start, goal, in profile).FindAsync().AsTask();
                AssertTrue(!_asyncQuery.IsCompleted, "FindPathAsync must wait for Tick.");

                _obstacleNode = new GodotPathfindingObstacleNode
                {
                    Name = "DynamicBoxObstacle",
                    Shape = ObstacleShape.Box,
                    HalfExtents = new Vector3(0.5f, 1f, 0.5f),
                    Position = new Vector3(4f, 0f, 6.5f),
                };
                _caseRoot!.AddChild(_obstacleNode);
                _obstacleNode.Bind(world);
                AssertTrue(_obstacleNode.IsBound, "ObstacleNode must report bound after Bind.");
            }

            private void VerifyAvoidanceAgents(GodotPathfindingWorld world)
            {
                var descA = AvoidanceAgentDescriptor
                    .Create(new NavVec3(2f, 0f, 7f), new NavVec3(6f, 0f, 0f))
                    .WithMaxSpeed(4f);
                var descB = AvoidanceAgentDescriptor
                    .Create(new NavVec3(4.5f, 0f, 7f), new NavVec3(-6f, 0f, 0f))
                    .WithMaxSpeed(4f);
                var descDisabled = new AvoidanceAgentDescriptor(
                    new NavVec3(2f, 0f, 7f),
                    NavVec3.Zero,
                    new NavVec3(6f, 0f, 0f),
                    radius: 0.5f,
                    height: 1.8f,
                    maxSpeed: 4f,
                    timeHorizon: 1.5f,
                    neighborDistance: 10f,
                    maxNeighbors: 10,
                    priority: 50,
                    layerMask: AvoidanceAgentDescriptor.AllLayersMask,
                    areaMask: AgentProfile.AllAreasMask,
                    mode: LocomotionMode.Ground,
                    surfaceNormal: NavVec3.Up,
                    quality: AvoidanceQuality.Disabled
                );

                _agentA = world.Avoidance.AddAgent(in descA);
                _agentB = world.Avoidance.AddAgent(in descB);
                _agentDisabled = world.Avoidance.AddAgent(in descDisabled);
                AssertTrue(world.Avoidance.ActiveAgentCount == 3, "ActiveAgentCount must be 3.");

                AssertTrue(
                    world.Avoidance.UpdateAgentState(
                        _agentA,
                        new NavVec3(2.2f, 0f, 7f),
                        new NavVec3(2f, 0f, 0f),
                        new NavVec3(6f, 0f, 0f)
                    ),
                    "UpdateAgentState must succeed for valid handle."
                );

                // MaxSpeed 縮小時の即時クランプ・FocusPosition・無効ハンドル確認
                var slowerDescA = descA.WithMaxSpeed(2.5f);
                AssertTrue(
                    world.Avoidance.UpdateAgentDescriptor(_agentA, in slowerDescA),
                    "UpdateAgentDescriptor must succeed."
                );
                AssertTrue(
                    world.Avoidance.TryGetSafeVelocity(_agentA, out var clampedA) && clampedA.Length <= 2.51f,
                    $"UpdateAgentDescriptor must re-clamp safe velocity to 2.5 (got {clampedA.Length:F2})."
                );
                AssertTrue(
                    world.Avoidance.UpdateAgentDescriptor(_agentA, in descA),
                    "Restoring agent A descriptor must succeed."
                );
                world.Avoidance.FocusPosition = new NavVec3(3f, 0f, 7f);
                AssertTrue(world.Avoidance.HasFocusPosition, "FocusPosition setter must enable HasFocusPosition.");
                world.Avoidance.Step(0f);
                world.Avoidance.Step(float.NaN);
                AssertTrue(
                    !world.Avoidance.RemoveAgent(AvoidanceAgentHandle.Invalid)
                        && !world.Avoidance.TryGetSafeVelocity(AvoidanceAgentHandle.Invalid, out _),
                    "Invalid avoidance handle must return false."
                );
            }

            private void VerifyEdgeCasesAndDisposal(GodotPathfindingWorld world)
            {
                var profile = AgentProfile.Ground();

                // NaN / Infinity 座標入力は Unreachable
                var nanStatus = world.FindPathImmediate(
                    new NavVec3(float.NaN, 0f, 0f),
                    new NavVec3(7f, 0f, 1f),
                    in profile,
                    _waypointBuffer
                );
                AssertTrue(nanStatus == PathStatus.Unreachable, $"NaN start must return Unreachable, got {nanStatus}.");

                var infStatus = world.FindPathImmediate(
                    new NavVec3(1f, 0f, 1f),
                    new NavVec3(float.PositiveInfinity, 0f, 1f),
                    in profile,
                    _waypointBuffer
                );
                AssertTrue(
                    infStatus == PathStatus.Unreachable,
                    $"Infinity goal must return Unreachable, got {infStatus}."
                );

                // 事前キャンセル済みおよび待機中 CancellationToken は Task.IsCanceled
                using var preCancelledCts = new CancellationTokenSource();
                preCancelledCts.Cancel();
                var preCancelledTask = world
                    .FindPathAsync(new NavVec3(1f, 0f, 1f), new NavVec3(7f, 0f, 1f), in profile, preCancelledCts.Token)
                    .AsTask();
                AssertTrue(preCancelledTask.IsCanceled, "Pre-cancelled FindPathAsync must return a canceled task.");

                using var liveCts = new CancellationTokenSource();
                var pendingTask = world
                    .FindPathAsync(new NavVec3(1f, 0f, 1f), new NavVec3(7f, 0f, 1f), in profile, liveCts.Token)
                    .AsTask();
                liveCts.Cancel();
                AssertTrue(pendingTask.IsCanceled, "Cancelling pending FindPathAsync token must cancel the task.");

                // 完了済みハンドルへの CancelRequest が true を返し結果を破棄すること
                var completedHandle = world.RequestPath(new NavVec3(1f, 0f, 1f), new NavVec3(7f, 0f, 1f), in profile);
                world.Tick();
                AssertTrue(world.TryGetResult(completedHandle, out _), "Tick must complete requested handle.");
                AssertTrue(
                    world.CancelRequest(completedHandle),
                    "CancelRequest on completed handle must return true and remove it."
                );
                AssertTrue(
                    !world.TryGetResult(completedHandle, out _),
                    "Completed handle must be removed after CancelRequest."
                );

                // MaxQueriesPerFrame バジェット分割と AreaVolume CRUD / MarkRegionDirty 検証
                var budgetSettings = new PathfindingSettings { MaxQueriesPerFrame = 1 };
                using (
                    var budgetedWorld = GodotPathfindingWorld.FromNavigationMap(
                        world.NavigationMap,
                        budgetSettings,
                        ownsMap: false
                    )
                )
                {
                    var req1 = budgetedWorld.RequestPath(new NavVec3(1f, 0f, 1f), new NavVec3(7f, 0f, 1f), in profile);
                    var req2 = budgetedWorld.RequestPath(new NavVec3(1f, 0f, 1f), new NavVec3(7f, 0f, 1f), in profile);
                    budgetedWorld.Tick();
                    AssertTrue(
                        budgetedWorld.TryGetResult(req1, out _)
                            && !budgetedWorld.TryGetResult(req2, out _)
                            && budgetedWorld.PendingRequestCount == 1,
                        $"MaxQueriesPerFrame=1 must process only 1 request per Tick (pending={budgetedWorld.PendingRequestCount})."
                    );
                    budgetedWorld.Tick();
                    AssertTrue(
                        budgetedWorld.TryGetResult(req2, out _) && budgetedWorld.PendingRequestCount == 0,
                        "Second Tick must complete remaining request."
                    );

                    var areaDesc = AreaVolumeDescriptor.Box(
                        new NavVec3(4f, 0f, 7f),
                        new NavVec3(1f, 1f, 1f),
                        areaId: 1
                    );
                    var areaHandle = budgetedWorld.AddAreaVolume(in areaDesc);
                    AssertTrue(
                        areaHandle.IsValid && budgetedWorld.ActiveChunkCount == 1,
                        "AddAreaVolume must register area."
                    );
                    budgetedWorld.UpdateAreaVolume(areaHandle, in areaDesc);
                    budgetedWorld.MarkRegionDirty(new Aabb(Vector3.Zero, Vector3.One));
                    var vBefore = budgetedWorld.WorldVersion;
                    budgetedWorld.Tick();
                    AssertTrue(
                        budgetedWorld.WorldVersion > vBefore,
                        "Tick must increment WorldVersion after AreaVolume/MarkRegionDirty."
                    );
                    budgetedWorld.RemoveAreaVolume(areaHandle);
                    AssertTrue(budgetedWorld.ActiveChunkCount == 0, "RemoveAreaVolume must clear active area count.");
                }

                // AttachToNode(..., disposeWorldOnDetach: true) による自動破棄検証
                var ownedTemp = GodotPathfindingWorld.FromNavigationMap(world.NavigationMap, ownsMap: false);
                using (var tempAttachment = ownedTemp.AttachToNode(_caseRoot!, disposeWorldOnDetach: true))
                {
                    AssertTrue(!ownedTemp.IsDisposed, "World must remain alive while attached.");
                }
                AssertTrue(
                    ownedTemp.IsDisposed,
                    "Disposing attachment with disposeWorldOnDetach=true must dispose world."
                );

                // 非所有ラッパー Dispose が共有マップを破壊しないこと + Dispose 後 ObjectDisposedException + 多重 Dispose 冪等性
                var borrowed = GodotPathfindingWorld.FromNavigationMap(world.NavigationMap, ownsMap: false);
                borrowed.Dispose();
                borrowed.Dispose();

                var disposedThrew = false;
                try
                {
                    borrowed.TryGetResult(PathRequestHandle.Invalid, out _);
                }
                catch (ObjectDisposedException)
                {
                    disposedThrew = true;
                }
                AssertTrue(disposedThrew, "TryGetResult after Dispose must throw ObjectDisposedException.");

                var cancelAfterDisposeThrew = false;
                try
                {
                    borrowed.CancelRequest(PathRequestHandle.Invalid);
                }
                catch (ObjectDisposedException)
                {
                    cancelAfterDisposeThrew = true;
                }
                AssertTrue(cancelAfterDisposeThrew, "CancelRequest after Dispose must throw ObjectDisposedException.");

                var afterBorrowedStatus = world
                    .Query(new Vector3(1f, 0f, 1f), new Vector3(7f, 0f, 1f), in profile)
                    .FindImmediate(_waypointBuffer);
                AssertTrue(
                    afterBorrowedStatus == PathStatus.Complete,
                    $"Disposing non-owning wrapper must not free shared map (got {afterBorrowedStatus})."
                );
            }

            private static void VerifyMathConversions()
            {
                var v = new NavVec3(1.5f, -2.25f, 3.75f);
                AssertTrue(v.ToGodotVector3().ToNavVec3().Equals(v), "NavVec3 <-> Vector3 roundtrip failed.");

                var iv = new NavInt3(-4, 7, 12);
                AssertTrue(iv.ToGodotVector3I().ToNavInt3().Equals(iv), "NavInt3 <-> Vector3I roundtrip failed.");

                var q = NavQuat.NormalizeSafe(new NavQuat(0.1f, 0.2f, 0.3f, 0.9f));
                var qBack = q.ToGodotQuaternion().ToNavQuat();
                AssertTrue(
                    MathF.Abs(q.X - qBack.X) < 1e-5f
                        && MathF.Abs(q.Y - qBack.Y) < 1e-5f
                        && MathF.Abs(q.Z - qBack.Z) < 1e-5f
                        && MathF.Abs(q.W - qBack.W) < 1e-5f,
                    "NavQuat <-> Quaternion roundtrip failed."
                );

                var bounds = new NavBounds(new NavVec3(2f, 3f, 4f), new NavVec3(6f, 4f, 2f));
                var boundsBack = bounds.ToGodotAabb().ToNavBounds();
                AssertTrue(
                    MathF.Abs(bounds.Center.X - boundsBack.Center.X) < 1e-5f
                        && MathF.Abs(bounds.Size.Z - boundsBack.Size.Z) < 1e-5f,
                    "NavBounds <-> Aabb roundtrip failed."
                );

                var negativeAabb = new Aabb(new Vector3(5f, 5f, 5f), new Vector3(-2f, -4f, -6f));
                var normalizedBounds = negativeAabb.ToNavBounds();
                AssertTrue(
                    MathF.Abs(normalizedBounds.Center.X - 4f) < 1e-5f
                        && MathF.Abs(normalizedBounds.Size.Z - 6f) < 1e-5f,
                    "Negative-size Aabb.ToNavBounds must normalize via Abs()."
                );
            }

            private static void FreeNodeSafe(Node? node)
            {
                if (node is not null && GodotObject.IsInstanceValid(node) && !node.IsQueuedForDeletion())
                {
                    node.GetParent()?.RemoveChild(node);
                    node.QueueFree();
                }
            }
        }

        private sealed class LocalizationGodotCase : ISandboxTestCase
        {
            public const string CaseName = "Localization.Godot_JsonLoaderControlBindingAndFontRegistry";

            private readonly Node _host;
            private Node? _caseRoot;
            private string? _userOverrideUri;
            private string? _userOverrideOsDir;
            private LocalizationService? _service;
            private TextTableScope? _commonScope;
            private TextTableScope? _subScope;
            private GodotFontRegistry? _fontRegistry;
            private SystemFont? _jaFont;
            private SystemFont? _enFont;
            private readonly List<IDisposable> _bindings = [];

            public LocalizationGodotCase(Node host)
            {
                _host = host;
            }

            public string Name => CaseName;

            public void Start()
            {
                _caseRoot = new Node { Name = "UnityKits_LocalizationGodotCaseRoot" };
                _host.AddChild(_caseRoot);

                VerifyLoaderPathValidation();

                // user:// 一時オーバーライドディレクトリを作成
                var folderName = $"_unitykits_loc_test_{Guid.NewGuid():N}";
                _userOverrideUri = $"user://{folderName}";
                _userOverrideOsDir = ProjectSettings.GlobalizePath(_userOverrideUri);
                Directory.CreateDirectory(_userOverrideOsDir);

                var overrideFilePath = Path.Combine(_userOverrideOsDir, "Common.ja.json");
                File.WriteAllText(
                    overrideFilePath,
                    """
                    {
                      "TableId": "Common",
                      "LocaleCode": "ja",
                      "Entries": [
                        { "Key": "greeting", "Text": "ようこそ、{name}さん！（上書き）" },
                        { "Key": "items", "Text": "{count, plural, =0 {アイテムなし} other {#個のアイテム}}" },
                        { "Key": "play_button", "Text": "あそぶ" },
                        { "Key": "placeholder", "Text": "名前を入力（上書き）" }
                      ]
                    }
                    """
                );

                // 1. res:// 単体ロード検証（Entries配列 / Entriesオブジェクト / ネストパス + フラットJSON）
                VerifyResOnlyLoading();

                // 2. user:// 優先 → res:// フォールバック、ICU、Control バインド、フォント切替検証
                var options = new LocalizationOptions
                {
                    DefaultLocale = "en",
                    FallbackLocale = "en",
                    MissingKeyBehavior = MissingKeyBehavior.FallbackToSource,
                };
                options.SupportedLocales.Add(new LocaleOption("en", "English"));
                options.SupportedLocales.Add(new LocaleOption("ja", "Japanese"));
                options.SupportedLocales.Add(new LocaleOption("ja-JP", "Japanese (JP)"));
                options.SupportedLocales.Add(new LocaleOption("fr", "French"));
                options.LocaleFontIds["en"] = "font_en";
                options.LocaleFontIds["ja"] = "font_ja";

                _service = LocalizationService
                    .Create(options)
                    .WithGodotJsonFiles(_userOverrideUri, "res://Localization")
                    .Build();

                _commonScope = _service.LoadTableAsync("Common").AsTask().GetAwaiter().GetResult();
                _subScope = _service.LoadTableAsync("Sub").AsTask().GetAwaiter().GetResult();

                // TranslationServer へ余計な翻訳が登録されていないこと
                AssertTrue(
                    TranslationServer.GetLoadedLocales().Length == 0
                        || TranslationServer.Translate("play_button") == "play_button",
                    "TranslationServer must not be populated by UnityKits.Localization.Godot."
                );

                // Control 作成とバインド
                var titleLabel = new Label { Name = "TitleLabel" };
                var pluralLabel = new Label { Name = "PluralLabel" };
                var playButton = new Button { Name = "PlayButton" };
                var richText = new RichTextLabel { Name = "RichText" };
                var lineEdit = new LineEdit { Name = "LineEdit" };
                var textEdit = new TextEdit { Name = "TextEdit" };
                var linkButton = new LinkButton { Name = "LinkButton" };
                var customLabel = new Label { Name = "CustomLabel" };
                var ephemeralLabel = new Label { Name = "EphemeralLabel" };

                _caseRoot.AddChild(titleLabel);
                _caseRoot.AddChild(pluralLabel);
                _caseRoot.AddChild(playButton);
                _caseRoot.AddChild(richText);
                _caseRoot.AddChild(lineEdit);
                _caseRoot.AddChild(textEdit);
                _caseRoot.AddChild(linkButton);
                _caseRoot.AddChild(customLabel);
                _caseRoot.AddChild(ephemeralLabel);

                var itemCount = 1;
                var greetingKey = new TextKey("Common", "greeting");
                var itemsKey = new TextKey("Common", "items");
                var playKey = new TextKey("Common", "play_button");
                var fallbackKey = new TextKey("Common", "fallback_only");
                var placeholderKey = new TextKey("Common", "placeholder");
                var subTitleKey = new TextKey("Sub", "title");

                _bindings.Add(titleLabel.BindLocalizedText(_service, greetingKey, TextArgs.From(("name", "Alice"))));
                _bindings.Add(
                    pluralLabel.BindLocalizedText(_service, itemsKey, () => TextArgs.From(("count", itemCount)))
                );
                _bindings.Add(playButton.BindLocalizedText(_service, playKey));
                _bindings.Add(richText.BindLocalizedText(_service, fallbackKey));
                _bindings.Add(lineEdit.BindLocalizedPlaceholderText(_service, placeholderKey));
                _bindings.Add(textEdit.BindLocalizedText(_service, subTitleKey));
                _bindings.Add(linkButton.BindLocalizedText(_service, playKey));
                var customBinding = customLabel.BindLocalizedText(_service, playKey, static (c, text) =>
                    c.Text = $"[{text}]"
                );
                _bindings.Add(customBinding);
                _bindings.Add(ephemeralLabel.BindLocalizedText(_service, playKey));

                // AutoTranslateMode == Disabled 検証
                AssertTrue(
                    titleLabel.AutoTranslateMode == Node.AutoTranslateModeEnum.Disabled
                        && playButton.AutoTranslateMode == Node.AutoTranslateModeEnum.Disabled
                        && richText.AutoTranslateMode == Node.AutoTranslateModeEnum.Disabled
                        && lineEdit.AutoTranslateMode == Node.AutoTranslateModeEnum.Disabled
                        && textEdit.AutoTranslateMode == Node.AutoTranslateModeEnum.Disabled
                        && linkButton.AutoTranslateMode == Node.AutoTranslateModeEnum.Disabled
                        && customLabel.AutoTranslateMode == Node.AutoTranslateModeEnum.Disabled,
                    "Bound controls must have AutoTranslateMode set to Disabled."
                );

                // 初期ロケール (en) のテキスト反映と ICU 複数形 (one) 検証
                AssertTrue(titleLabel.Text == "Hello, Alice!", $"Unexpected en greeting: '{titleLabel.Text}'.");
                AssertTrue(pluralLabel.Text == "1 item", $"Unexpected en singular plural: '{pluralLabel.Text}'.");
                AssertTrue(playButton.Text == "Play", $"Unexpected en button: '{playButton.Text}'.");
                AssertTrue(richText.Text == "Source Only Text", $"Unexpected en fallback key: '{richText.Text}'.");
                AssertTrue(
                    lineEdit.PlaceholderText == "Enter name...",
                    $"Unexpected en placeholder: '{lineEdit.PlaceholderText}'."
                );
                AssertTrue(textEdit.Text == "Hello", $"Unexpected en Sub.title: '{textEdit.Text}'.");
                AssertTrue(linkButton.Text == "Play", $"Unexpected en linkButton: '{linkButton.Text}'.");
                AssertTrue(customLabel.Text == "[Play]", $"Unexpected custom setter text: '{customLabel.Text}'.");

                // 言語別フォントバインド検証
                _enFont = new SystemFont { FontNames = ["Sans-Serif"] };
                _jaFont = new SystemFont { FontNames = ["Noto Sans JP"] };
                _fontRegistry = new GodotFontRegistry().Register("font_en", _enFont).Register("font_ja", _jaFont);

                var fontBinding = titleLabel.BindLocalizedFont(_service, _fontRegistry);
                _bindings.Add(fontBinding);
                AssertTrue(
                    titleLabel.HasThemeFontOverride("font")
                        && ReferenceEquals(titleLabel.GetThemeFont("font"), _enFont),
                    "English font override was not applied."
                );

                // TreeExiting 自動解除と明示 Dispose 解除を準備
                _caseRoot.RemoveChild(ephemeralLabel);
                ephemeralLabel.Free();
                customBinding.Dispose();
                customBinding.Dispose(); // 冪等性

                // ja-JP へ切替: ja への親フォールバック + user:// オーバーライド優先 + fallback_only のソースフォールバック
                itemCount = 3;
                _service.SetLocaleAsync(LocaleCode.Parse("ja-JP")).AsTask().GetAwaiter().GetResult();

                AssertTrue(
                    titleLabel.Text == "ようこそ、Aliceさん！（上書き）",
                    $"Expected user:// override for ja-JP->ja, got '{titleLabel.Text}'."
                );
                AssertTrue(pluralLabel.Text == "3個のアイテム", $"Unexpected ja plural: '{pluralLabel.Text}'.");
                AssertTrue(playButton.Text == "あそぶ", $"Unexpected ja button override: '{playButton.Text}'.");
                AssertTrue(
                    richText.Text == "Source Only Text",
                    $"Expected fallback to source for missing ja key, got '{richText.Text}'."
                );
                AssertTrue(
                    lineEdit.PlaceholderText == "名前を入力（上書き）",
                    $"Unexpected ja placeholder: '{lineEdit.PlaceholderText}'."
                );
                AssertTrue(
                    customLabel.Text == "[Play]",
                    $"Disposed custom binding must not update on locale change, got '{customLabel.Text}'."
                );
                AssertTrue(
                    titleLabel.HasThemeFontOverride("font")
                        && ReferenceEquals(titleLabel.GetThemeFont("font"), _jaFont),
                    "Japanese font override was not applied via ja-JP -> ja fallback."
                );

                // fr へ切替: Sub/fr.json ネストパス読み込み + フォールバックロケール (en) のフォント適用検証
                _service.SetLocaleAsync(LocaleCode.Parse("fr")).AsTask().GetAwaiter().GetResult();
                AssertTrue(textEdit.Text == "Bonjour", $"Expected Sub/fr.json 'Bonjour', got '{textEdit.Text}'.");
                AssertTrue(
                    titleLabel.HasThemeFontOverride("font")
                        && ReferenceEquals(titleLabel.GetThemeFont("font"), _enFont),
                    "Fallback locale (en) font override should apply when fr has no dedicated font."
                );

                // フォントバインド明示 Dispose で RemoveThemeFontOverride されること
                fontBinding.Dispose();
                AssertTrue(
                    !titleLabel.HasThemeFontOverride("font"),
                    "Disposing font binding must remove theme font override."
                );

                VerifyLocaleFontRemovalAndEdgeCases();
            }

            private void VerifyLocaleFontRemovalAndEdgeCases()
            {
                // 1) フォント未定義ロケール切替時に RemoveThemeFontOverride が呼ばれることを検証
                var noFallbackFontOptions = new LocalizationOptions { DefaultLocale = "ja", FallbackLocale = "de" };
                noFallbackFontOptions.LocaleFontIds["ja"] = "font_ja";
                using var fontOnlyService = LocalizationService.Create(noFallbackFontOptions).Build();
                using var localRegistry = new GodotFontRegistry().Register("font_ja", _jaFont!);

                var fontLabel = new Label();
                _caseRoot!.AddChild(fontLabel);
                using (fontLabel.BindLocalizedFont(fontOnlyService, localRegistry))
                {
                    AssertTrue(fontLabel.HasThemeFontOverride("font"), "Initial ja font override must be applied.");
                    fontOnlyService.SetLocaleAsync(LocaleCode.Parse("de")).AsTask().GetAwaiter().GetResult();
                    AssertTrue(
                        !fontLabel.HasThemeFontOverride("font"),
                        "Switching to a locale without any font mapping must remove theme font override."
                    );
                }

                // 2) 翻訳 JSON の空文字/空白スキップとフラット JSON の "entries" 文字列キー検証
                var edgeSubDir = Path.Combine(_userOverrideOsDir!, "edge");
                Directory.CreateDirectory(edgeSubDir);
                File.WriteAllText(
                    Path.Combine(edgeSubDir, "Edge.json"),
                    "{\"entries\":\"Source Entries\",\"title\":\"Source Title\"}"
                );
                File.WriteAllText(
                    Path.Combine(edgeSubDir, "Edge.ja.json"),
                    "{\"TableId\":\"Edge\",\"LocaleCode\":\"ja\",\"Entries\":[{\"Key\":\"title\",\"Text\":\"   \"}]}"
                );

                var edgeOptions = new LocalizationOptions
                {
                    DefaultLocale = "ja",
                    FallbackLocale = "en",
                    MissingKeyBehavior = MissingKeyBehavior.FallbackToSource,
                };
                using var edgeService = LocalizationService
                    .Create(edgeOptions)
                    .WithGodotJsonFiles($"{_userOverrideUri}/edge")
                    .Build();
                using var edgeScope = edgeService.LoadTableAsync("Edge").AsTask().GetAwaiter().GetResult();
                AssertTrue(
                    edgeService.Get(new TextKey("Edge", "entries")) == "Source Entries",
                    "Flat JSON with string 'entries' key must parse without JsonException."
                );
                AssertTrue(
                    edgeService.Get(new TextKey("Edge", "title")) == "Source Title",
                    "Whitespace-only translation entry must be skipped and fall back to source."
                );

                // 3) 初回バインド例外時に購読がリークしないこと
                var setterCalls = 0;
                var threw = false;
                try
                {
                    fontLabel.BindLocalizedText(edgeService, new TextKey("Edge", "title"), (_, _) =>
                    {
                        setterCalls++;
                        throw new InvalidOperationException("Initial setter failure");
                    });
                }
                catch (InvalidOperationException)
                {
                    threw = true;
                }

                AssertTrue(threw, "Initial bind exception must propagate.");
                edgeService.SetLocaleAsync(LocaleCode.Parse("en")).AsTask().GetAwaiter().GetResult();
                AssertTrue(
                    setterCalls == 1,
                    $"Failed initial binding must not remain subscribed, expected 1 call, got {setterCalls}."
                );
            }

            public bool Step(float delta)
            {
                return true;
            }

            public void Dispose()
            {
                for (var i = 0; i < _bindings.Count; i++)
                {
                    _bindings[i].Dispose();
                }

                _bindings.Clear();
                _commonScope?.Dispose();
                _commonScope = null;
                _subScope?.Dispose();
                _subScope = null;
                _service?.Dispose();
                _service = null;

                _fontRegistry?.Dispose();
                _fontRegistry = null;

                if (_caseRoot is not null && GodotObject.IsInstanceValid(_caseRoot))
                {
                    _caseRoot.GetParent()?.RemoveChild(_caseRoot);
                    _caseRoot.Free();
                }

                _caseRoot = null;

                _jaFont?.Dispose();
                _jaFont = null;
                _enFont?.Dispose();
                _enFont = null;

                if (!string.IsNullOrEmpty(_userOverrideOsDir) && Directory.Exists(_userOverrideOsDir))
                {
                    Directory.Delete(_userOverrideOsDir, recursive: true);
                }

                AssertTrue(
                    string.IsNullOrEmpty(_userOverrideOsDir) || !Directory.Exists(_userOverrideOsDir),
                    "Temporary user:// localization override directory must be cleaned up on Dispose."
                );
            }

            private static void VerifyResOnlyLoading()
            {
                var options = new LocalizationOptions
                {
                    DefaultLocale = "ja",
                    FallbackLocale = "en",
                    MissingKeyBehavior = MissingKeyBehavior.FallbackToSource,
                };
                options.SupportedLocales.Add(new LocaleOption("en", "English"));
                options.SupportedLocales.Add(new LocaleOption("ja", "Japanese"));

                using var resService = LocalizationService
                    .Create(options)
                    .WithGodotJsonFiles("res://Localization")
                    .Build();
                using var scope = resService.LoadTableAsync("Common").AsTask().GetAwaiter().GetResult();

                AssertTrue(
                    resService.Get(new TextKey("Common", "play_button")) == "プレイ",
                    "res:// Common.ja.json (Entries object format) failed to load."
                );
                AssertTrue(
                    resService.Format(new TextKey("Common", "items"), ("count", 0)) == "アイテムなし",
                    "res:// Common.ja.json ICU =0 plural failed."
                );
                AssertTrue(
                    resService.Get(new TextKey("Common", "fallback_only")) == "Source Only Text",
                    "res:// Common.json (Entries array format) fallback failed."
                );
            }

            private static void VerifyLoaderPathValidation()
            {
                AssertThrows<ArgumentException>(
                    () => _ = new GodotJsonTextTableLoader("res://Localization/../Secrets"),
                    "Path traversal '..' in res:// basePath must be rejected."
                );
                AssertThrows<ArgumentException>(
                    () => _ = new GodotJsonTextTableLoader("user://../Escape"),
                    "Path traversal '..' in user:// basePath must be rejected."
                );
                AssertThrows<ArgumentException>(
                    () => _ = new GodotJsonTextTableLoader("http://example.com/loc"),
                    "Non-Godot scheme 'http://' must be rejected."
                );
                AssertThrows<ArgumentException>(
                    () => _ = new GodotJsonTextTableLoader("/etc/passwd"),
                    "OS absolute path must be rejected."
                );
                AssertThrows<ArgumentException>(
                    () => _ = new GodotJsonTextTableLoader("Localization"),
                    "Scheme-less relative path must be rejected."
                );

                var loader = new GodotJsonTextTableLoader("res://Localization");
                AssertThrows<ArgumentException>(
                    () => _ = loader.LoadSourceTableAsync("../Secrets").AsTask().GetAwaiter().GetResult(),
                    "Path traversal '..' in tableId must be rejected."
                );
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
    }
}
