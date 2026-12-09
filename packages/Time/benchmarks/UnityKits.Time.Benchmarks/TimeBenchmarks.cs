using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Jobs;

namespace UnityKits.Time.Benchmarks;

[ShortRunJob]
[MemoryDiagnoser]
[DisassemblyDiagnoser(maxDepth: 3, printSource: true)]
public class TimeTickBenchmarks
{
    private const float InitialDeltaTime = 1f / 60f;

    private Time<Channels4> _time4 = null!;
    private Time<Channels16> _time16 = null!;
    private Time<Channels64> _time64 = null!;
    private float _deltaTime;

    [GlobalSetup]
    public void Setup()
    {
        _deltaTime = InitialDeltaTime;
        _time4 = new Time<Channels4>();
        _time16 = new Time<Channels16>();
        _time64 = new Time<Channels64>();

        _time4.Channels.Gameplay.Scale = 0.5f;
        _time16.Channels.Group0.Scale = 0.5f;
        _time64.Channels.Root0.Scale = 0.5f;
    }

    [Benchmark]
    public void Tick_4Channels() => _time4.Tick(_deltaTime);

    [Benchmark]
    public void Tick_16Channels() => _time16.Tick(_deltaTime);

    [Benchmark]
    public void Tick_64Channels() => _time64.Tick(_deltaTime);

    [Benchmark]
    public void StepFrame_4Channels() => _time4.StepFrame(_deltaTime);

    [Benchmark]
    public void StepFrame_16Channels() => _time16.StepFrame(_deltaTime);

    [Benchmark]
    public void StepFrame_64Channels() => _time64.StepFrame(_deltaTime);
}

[ShortRunJob]
[MemoryDiagnoser]
[DisassemblyDiagnoser(maxDepth: 3, printSource: true)]
public class TimeReadBenchmarks
{
    private const int ChannelBatchSize = 64;
    private const float FixedDeltaTime = 1f / 60f;

    private Time<Channels64> _time = null!;
    private TimeChannel[] _channels = null!;

    [GlobalSetup]
    public void Setup()
    {
        _time = new Time<Channels64>();
        _time.Channels.Root0.Scale = 0.5f;
        _time.Tick(FixedDeltaTime);
        _channels = new TimeChannel[_time.AllChannels.Count];
        for (var i = 0; i < _channels.Length; i++)
        {
            _channels[i] = _time.AllChannels[i];
        }
    }

    [Benchmark(OperationsPerInvoke = ChannelBatchSize)]
    public float Read_DeltaTime()
    {
        var sum = 0f;
        var channels = _channels;
        for (var i = 0; i < channels.Length; i++)
        {
            sum += channels[i].DeltaTime;
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = ChannelBatchSize)]
    public double Read_ElapsedTime()
    {
        var sum = 0d;
        var channels = _channels;
        for (var i = 0; i < channels.Length; i++)
        {
            sum += channels[i].ElapsedTime;
        }

        return sum;
    }

    [Benchmark(OperationsPerInvoke = ChannelBatchSize)]
    public float Read_EffectiveScale()
    {
        var sum = 0f;
        var channels = _channels;
        for (var i = 0; i < channels.Length; i++)
        {
            sum += channels[i].EffectiveScale;
        }

        return sum;
    }
}

[ShortRunJob]
[MemoryDiagnoser]
[DisassemblyDiagnoser(maxDepth: 3, printSource: true)]
public class TimePropagationBenchmarks
{
    private const float HalfScale = 0.5f;
    private const float FullScale = 1f;

    private Time<Channels16> _time = null!;
    private bool _toggle;
    private float _sinkFloat;
    private bool _sinkBool;

    [Params(false, true)]
    public bool WithSubscribers { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _time = new Time<Channels16>();
        if (WithSubscribers)
        {
            _time.IsGloballyPausedChanged += value => _sinkBool = value;
            var all = _time.AllChannels;
            for (var i = 0; i < all.Count; i++)
            {
                var channel = all[i];
                channel.EffectiveScaleChanged += value => _sinkFloat = value;
                channel.IsEffectivelyPausedChanged += value => _sinkBool = value;
            }
        }
    }

    [Benchmark]
    public float Propagate_Scale_Subtree()
    {
        _toggle = !_toggle;
        _time.Channels.Group0.Scale = _toggle ? HalfScale : FullScale;
        return _sinkFloat;
    }

    [Benchmark]
    public bool Propagate_IsPaused_Subtree()
    {
        _toggle = !_toggle;
        _time.Channels.Group0.IsPaused = _toggle;
        return _sinkBool;
    }

    [Benchmark]
    public bool Propagate_PauseAll_ResumeAll()
    {
        _time.PauseAll();
        _time.ResumeAll();
        return _sinkBool;
    }
}
