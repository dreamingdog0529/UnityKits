using System;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Diagnosers;
using BenchmarkDotNet.Jobs;
using UnityEngine;
using UnityEngine.InputSystem;

namespace UnityKits.Input.Benchmarks;

[ShortRunJob]
[MemoryDiagnoser]
[DisassemblyDiagnoser(maxDepth: 3, printSource: true)]
public class InputSingleReadBenchmarks
{
    private const float SampleX = 0.75f;
    private const float SampleY = -0.25f;

    private InputService _service = null!;
    private InputAction _rawMove = null!;
    private InputAction _rawLook = null!;
    private InputAction _rawJump = null!;
    private InputAction _rawGuardedJump = null!;
    private InputValue<Vector2> _move;
    private InputValue<Vector2> _look;
    private InputButton _jump;
    private InputButton _guardedJump;
    private InputButton _defaultButton;
    private InputValue<Vector2> _defaultValue;

    [GlobalSetup]
    public void Setup()
    {
        var asset = new InputActionAsset();
        var player = asset.AddMap("Player");
        var ui = asset.AddMap("UI");

        _rawMove = player.AddAction("Move");
        _rawLook = player.AddAction("Look");
        _rawJump = player.AddAction("Jump");
        _rawGuardedJump = ui.AddAction("Confirm");

        _rawMove.SetBenchmarkState(
            new Vector2(SampleX, SampleY),
            pressed: true,
            pressedThisFrame: false,
            releasedThisFrame: false,
            performedThisFrame: true
        );
        _rawLook.SetBenchmarkState(
            new Vector2(SampleX, SampleY),
            pressed: true,
            pressedThisFrame: false,
            releasedThisFrame: false,
            performedThisFrame: true
        );
        _rawJump.SetBenchmarkState(
            default,
            pressed: true,
            pressedThisFrame: true,
            releasedThisFrame: true,
            performedThisFrame: true
        );
        _rawGuardedJump.SetBenchmarkState(
            default,
            pressed: true,
            pressedThisFrame: true,
            releasedThisFrame: true,
            performedThisFrame: true
        );

        _service = new InputService(asset);
        _move = _service.GetValue<Vector2>(_rawMove);
        _look = _service.GetValue<Vector2>(_rawLook, InputAdjustmentRole.Look);
        _jump = _service.GetButton(_rawJump);
        _guardedJump = _service.GetButton(_rawGuardedJump);
        _defaultButton = default;
        _defaultValue = default;

        _service.SwitchMap(player);
        InputSystem.AdvanceUpdateStep();
        _service.EnableOverlayMap(ui);
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _service.Dispose();
    }

    [Benchmark(Baseline = true)]
    public Vector2 Raw_ReadValue_Vector2() => _rawMove.ReadValue<Vector2>();

    [Benchmark]
    public Vector2 Handle_ReadValue_Vector2() => _move.Read();

    [Benchmark]
    public Vector2 Handle_ReadValue_LookAdjusted_Vector2() => _look.Read();

    [Benchmark]
    public Vector2 Handle_ReadRaw_Look_Vector2() => _look.ReadRaw();

    [Benchmark]
    public Vector2 Handle_Default_ReadValue_Vector2() => _defaultValue.Read();

    [Benchmark]
    public bool Raw_IsPressed() => _rawJump.IsPressed();

    [Benchmark]
    public bool Handle_IsPressed() => _jump.IsPressed;

    [Benchmark]
    public bool Handle_IsActive() => _jump.IsActive;

    [Benchmark]
    public InputHint Handle_GetHint_Cached() => _service.Hints.GetHint(_jump);

    [Benchmark]
    public bool Raw_WasPressedThisFrame() => _rawJump.WasPressedThisFrame();

    [Benchmark]
    public bool Handle_WasPressedThisFrame_Unguarded() => _jump.WasPressedThisFrame;

    [Benchmark]
    public bool Handle_WasPressedThisFrame_SwitchFrameGuarded() => _guardedJump.WasPressedThisFrame;

    [Benchmark]
    public bool Handle_WasReleasedThisFrame_Unguarded() => _jump.WasReleasedThisFrame;

    [Benchmark]
    public bool Handle_WasPerformedThisFrame_Unguarded() => _jump.WasPerformedThisFrame;

    [Benchmark]
    public bool Handle_Default_WasPressedThisFrame() => _defaultButton.WasPressedThisFrame;
}

[ShortRunJob]
[MemoryDiagnoser]
[DisassemblyDiagnoser(maxDepth: 2, printSource: false)]
public class InputBatchPollingBenchmarks
{
    private const int BatchSize = 64;
    private const int RandomSeed = 42;
    private const int PercentScale = 100;

    private InputService _service = null!;
    private InputAction[] _rawButtons = null!;
    private InputAction[] _rawValues = null!;
    private InputButton[] _buttons = null!;
    private InputValue<Vector2>[] _values = null!;

    [Params(10, 50)]
    public int PressedPercent { get; set; }

    [Params(false, true)]
    public bool SwitchFrameGuarded { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        var asset = new InputActionAsset();
        var map = asset.AddMap("Gameplay");
        _rawButtons = new InputAction[BatchSize];
        _rawValues = new InputAction[BatchSize];
        _buttons = new InputButton[BatchSize];
        _values = new InputValue<Vector2>[BatchSize];

        var rng = new Random(RandomSeed);
        for (var i = 0; i < BatchSize; i++)
        {
            var buttonAction = map.AddAction($"Button{i}");
            var pressed = rng.Next(PercentScale) < PressedPercent;
            buttonAction.SetBenchmarkState(default, pressed, pressed, !pressed, pressed);
            _rawButtons[i] = buttonAction;

            var valueAction = map.AddAction($"Axis{i}");
            var vx = (float)(rng.NextDouble() * 2.0 - 1.0);
            var vy = (float)(rng.NextDouble() * 2.0 - 1.0);
            valueAction.SetBenchmarkState(new Vector2(vx, vy), pressed, false, false, pressed);
            _rawValues[i] = valueAction;
        }

        _service = new InputService(asset);
        for (var i = 0; i < BatchSize; i++)
        {
            _buttons[i] = _service.GetButton(_rawButtons[i]);
            _values[i] = _service.GetValue<Vector2>(_rawValues[i]);
        }

        _service.SwitchMap(map);
        if (!SwitchFrameGuarded)
            InputSystem.AdvanceUpdateStep();
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _service.Dispose();
    }

    [Benchmark(OperationsPerInvoke = BatchSize)]
    public float Raw_Batch_ReadValue_Vector2()
    {
        var sum = 0f;
        var actions = _rawValues;
        for (var i = 0; i < actions.Length; i++)
        {
            var v = actions[i].ReadValue<Vector2>();
            sum += v.x + v.y;
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = BatchSize)]
    public float Handle_Batch_ReadValue_Vector2()
    {
        var sum = 0f;
        var values = _values;
        for (var i = 0; i < values.Length; i++)
        {
            var v = values[i].Read();
            sum += v.x + v.y;
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = BatchSize)]
    public int Raw_Batch_WasPressedThisFrame()
    {
        var count = 0;
        var actions = _rawButtons;
        for (var i = 0; i < actions.Length; i++)
        {
            if (actions[i].WasPressedThisFrame())
                count++;
        }

        return count;
    }

    [Benchmark(OperationsPerInvoke = BatchSize)]
    public int Handle_Batch_WasPressedThisFrame()
    {
        var count = 0;
        var buttons = _buttons;
        for (var i = 0; i < buttons.Length; i++)
        {
            if (buttons[i].WasPressedThisFrame)
                count++;
        }

        return count;
    }
}
