using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;
using UnityKits.Foundation.Disposables;
using UnityKits.Lifecycle;
using UnityKits.Logging;
using UnityKits.Pathfinding;
using UnityKits.Pooling;
using UnityKits.Time;
using UnityKits.Tween;

namespace UnityKits.SandboxGodot
{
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
    }
}
