using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using Microsoft.Extensions.Logging;
using UnityKits.Audio;
using UnityKits.Audio.Godot;

namespace UnityKits.SandboxGodot
{
    [AudioChannels]
    public sealed partial class SandboxAudioChannels
    {
        public sealed partial class GeneralChannel
        {
            public sealed partial class BgmChannel { }

            public sealed partial class SeChannel { }

            public sealed partial class VoiceChannel { }
        }
    }

    public sealed partial class TestRunnerNode
    {
        private sealed class AudioGodotCase : ISandboxTestCase
        {
            public const string CaseName = "Audio.Godot_PlaybackChannelsSpatialAndStealing";

            private const int SampleRateHz = 8000;
            private const int BytesPerSample16Bit = 2;
            private const int LongToneFrames = SampleRateHz * 2;
            private const int ShortToneFrames = SampleRateHz / 20;
            private const float Tolerance = 0.05f;
            private const float CrossfadeDurationSeconds = 0.03f;
            private const float CrossfadeWaitSeconds = 0.05f;
            private const float OverlappingFadeInSeconds = 0.03f;
            private const float LoopRestartWaitSeconds = 0.08f;
            private const float LoopRestartMaxWaitSeconds = 2.0f;
            private const float NaturalEndWaitSeconds = 0.08f;
            private const float NaturalEndMaxWaitSeconds = 3.0f;
            private const double MicrosecondsPerSecond = 1_000_000d;

            private readonly Node _host;
            private Node? _caseRoot;
            private Audio<SandboxAudioChannels>? _audio;
            private TestAudioStreamLoader? _loader;
            private CapturingLogger? _logger;
            private Node3D? _followTarget;
            private AudioPlaybackHandle _crossfadeHandle;
            private AudioPlaybackHandle _followHandle;
            private AudioPlaybackHandle _loopHandle;
            private AudioPlaybackHandle _fadeInSeHandle;
            private AudioPlaybackHandle _naturalEndVoiceHandle;
            private AudioPlaybackHandle _naturalEndBgmHandle;
            private int _naturalEndVoiceStoppedCount;
            private int _naturalEndBgmStoppedCount;
            private int _phase;
            private float _phaseElapsed;
            private ulong _phaseStartTicksUsec;
            private bool _followTargetMoved;
            private bool _sawLoopPlayingAfterRestart;

            public AudioGodotCase(Node host)
            {
                _host = host;
            }

            public string Name => CaseName;

            public void Start()
            {
                _caseRoot = new Node { Name = "AudioGodotTestRoot" };
                _host.AddChild(_caseRoot);

                VerifyLoaderFailureContracts();
                VerifyWithStreamLoaderAndCustomBus();
                VerifyAsyncLoadInterruptions();
                VerifyVoicePoolStealingAndHandles();
                VerifySpatialSettingsMapping();
                VerifyEarlyHostDestruction();

                _loader = new TestAudioStreamLoader();
                _logger = new CapturingLogger();

                var listener = new Node3D { Name = "TestListener" };
                _caseRoot.AddChild(listener);
                listener.GlobalPosition = Vector3.Zero;

                _audio = GodotAudio
                    .Create<SandboxAudioChannels>(_caseRoot, _loader)
                    .WithPooledSourceCount(4)
                    .WithBus(c => c.General.Bgm, new StringName("Master"))
                    .WithLogger(_logger)
                    .WithListenerNode(listener)
                    .Build();

                // Phase 0: Exclusive 再生、同一アドレス再利用、Overlapping 非上書き、クロスフェード開始、チャネル状態即時伝播
                var bgm = _audio.Channels.General.Bgm;
                var bgmPlayedCount = 0;
                bgm.Played += _ => bgmPlayedCount++;

                var firstHandle = _audio
                    .PlayExclusive(bgm, "bgm/track_a")
                    .WithVolume(0.8f)
                    .WithPitch(1.0f)
                    .Loop()
                    .StartAsync()
                    .AsTask()
                    .GetAwaiter()
                    .GetResult();

                AssertTrue(firstHandle.IsValid && firstHandle.IsAlive, "Exclusive first handle must be alive.");
                AssertTrue(bgm.IsPlaying && bgm.CurrentAddress == "bgm/track_a", "BGM channel must report track_a.");
                AssertTrue(_loader.LoadCount == 1, "Initial exclusive play must load once.");
                AssertTrue(bgmPlayedCount == 1, "Initial exclusive play must raise Played once.");

                var reusedHandle = _audio
                    .PlayExclusive(bgm, "bgm/track_a")
                    .WithVolume(0.6f)
                    .Loop()
                    .StartAsync()
                    .AsTask()
                    .GetAwaiter()
                    .GetResult();

                AssertTrue(reusedHandle == firstHandle, "Same-address exclusive play must reuse handle.");
                AssertTrue(_loader.LoadCount == 1, "Same-address exclusive play must skip reloading.");
                AssertTrue(bgmPlayedCount == 1, "Same-address exclusive reuse must not re-fire Played.");

                // Overlapping 再生が Exclusive の CurrentAddress を上書きしないこと
                var overlayOnBgm = _audio
                    .PlayOverlapping(bgm, "se/overlay_on_bgm")
                    .StartAsync()
                    .AsTask()
                    .GetAwaiter()
                    .GetResult();

                AssertTrue(overlayOnBgm.IsAlive, "Overlapping playback on BGM channel must start.");
                AssertTrue(
                    bgm.CurrentAddress == "bgm/track_a",
                    "Overlapping playback must not overwrite Exclusive CurrentAddress."
                );
                overlayOnBgm.Stop();
                AssertTrue(
                    bgm.CurrentAddress == "bgm/track_a",
                    "Stopping Overlapping voice must not clear Exclusive CurrentAddress."
                );

                var audioHost = _caseRoot.GetNode<Node>("UnityKitsAudio");
                var playerA = audioHost.GetNode<AudioStreamPlayer>("Exclusive_General_Bgm_A");

                // チャネル音量・ミュート・ピッチ・ポーズの即時伝播を検証
                _audio.Channels.General.SetVolume(0.5f);
                bgm.SetPitch(1.25f);
                AssertNear(
                    playerA.VolumeDb,
                    Mathf.LinearToDb(0.5f * 0.6f),
                    Tolerance,
                    "Channel effective volume must propagate immediately to VolumeDb."
                );
                AssertNear(playerA.PitchScale, 1.25f, Tolerance, "Channel pitch must propagate immediately.");

                using (bgm.MuteScope())
                {
                    AssertTrue(playerA.VolumeDb <= -79.9f, "MuteScope must silence VolumeDb immediately.");
                }

                AssertNear(
                    playerA.VolumeDb,
                    Mathf.LinearToDb(0.5f * 0.6f),
                    Tolerance,
                    "Disposing MuteScope must restore VolumeDb immediately."
                );

                using (bgm.PauseScope())
                {
                    AssertTrue(playerA.StreamPaused, "PauseScope must set StreamPaused=true immediately.");
                }

                AssertTrue(!playerA.StreamPaused, "Disposing PauseScope must clear StreamPaused immediately.");

                // クロスフェード開始
                _crossfadeHandle = _audio
                    .PlayExclusive(bgm, "bgm/track_b")
                    .WithVolume(0.8f)
                    .WithFade(fadeInSeconds: CrossfadeDurationSeconds, fadeOutSeconds: CrossfadeDurationSeconds)
                    .Loop()
                    .StartAsync()
                    .AsTask()
                    .GetAwaiter()
                    .GetResult();

                AssertTrue(_crossfadeHandle.IsAlive, "Crossfade incoming handle must be alive.");
                AssertTrue(!firstHandle.IsAlive, "Superseded exclusive handle must no longer be alive.");
                AssertTrue(
                    _loader.ActiveLeaseCount == 2,
                    "Both incoming and outgoing leases must be active during crossfade."
                );

                // 追従 3D 再生を開始 (Voice slot 0)
                _followTarget = new Node3D { Name = "FollowTarget" };
                _caseRoot.AddChild(_followTarget);
                _followTarget.GlobalPosition = new Vector3(1f, 2f, 3f);

                _followHandle = _audio
                    .PlayOverlapping(_audio.Channels.General.Se, "se/engine")
                    .Follow(_followTarget)
                    .Loop()
                    .StartAsync()
                    .AsTask()
                    .GetAwaiter()
                    .GetResult();

                AssertTrue(_followHandle.IsAlive, "3D follow handle must be alive.");
                AssertTrue(
                    _audio.Channels.General.Se.CurrentAddress is null,
                    "Overlapping playback must keep channel CurrentAddress null."
                );

                // 非ネイティブループの短いストリームを .Loop() で再生し、再始動を検証 (Voice slot 1)
                _loopHandle = _audio
                    .PlayOverlapping(_audio.Channels.General.Voice, "voice/short_loop")
                    .Loop()
                    .StartAsync()
                    .AsTask()
                    .GetAwaiter()
                    .GetResult();

                AssertTrue(_loopHandle.IsAlive, "Looping short stream handle must be alive.");

                // Overlapping FadeIn を開始 (Voice slot 2)
                _fadeInSeHandle = _audio
                    .PlayOverlapping(_audio.Channels.General.Se, "se/fadein")
                    .WithVolume(0.7f)
                    .WithFadeIn(OverlappingFadeInSeconds)
                    .Loop()
                    .StartAsync()
                    .AsTask()
                    .GetAwaiter()
                    .GetResult();

                AssertTrue(_fadeInSeHandle.IsAlive, "Overlapping FadeIn handle must be alive.");
                var fadeInPlayer = audioHost.GetNode<AudioStreamPlayer>("Voice2D_2");
                AssertTrue(fadeInPlayer.VolumeDb <= -79.9f, "Overlapping FadeIn must start silent.");

                _phase = 0;
                _phaseElapsed = 0f;
                _phaseStartTicksUsec = Godot.Time.GetTicksUsec();
                _followTargetMoved = false;
            }

            public bool Step(float delta)
            {
                AssertTrue(
                    _audio is not null && _caseRoot is not null && _loader is not null,
                    "Case must be initialized."
                );
                _phaseElapsed += delta;
                var phaseRealElapsed = (float)(
                    (Godot.Time.GetTicksUsec() - _phaseStartTicksUsec) / MicrosecondsPerSecond
                );

                if (_phase == 0)
                {
                    if (!_followTargetMoved && _followTarget is not null)
                    {
                        _followTarget.GlobalPosition = new Vector3(7f, 8f, 9f);
                        _followTargetMoved = true;
                    }

                    if (_phaseElapsed >= CrossfadeWaitSeconds && phaseRealElapsed >= CrossfadeWaitSeconds)
                    {
                        var audioHost = _caseRoot!.GetNode<Node>("UnityKitsAudio");
                        var voice3D0 = audioHost.GetNode<AudioStreamPlayer3D>("Voice3D_0");
                        AssertNear(voice3D0.GlobalPosition.X, 7f, Tolerance, "Followed 3D voice must track X.");
                        AssertNear(voice3D0.GlobalPosition.Y, 8f, Tolerance, "Followed 3D voice must track Y.");
                        AssertNear(voice3D0.GlobalPosition.Z, 9f, Tolerance, "Followed 3D voice must track Z.");

                        // クロスフェード完了後に最終 VolumeDb と旧リース解放を確認
                        AssertTrue(_crossfadeHandle.IsAlive, "Crossfade active handle must remain alive.");
                        var playerB = audioHost.GetNode<AudioStreamPlayer>("Exclusive_General_Bgm_B");
                        AssertNear(
                            playerB.VolumeDb,
                            Mathf.LinearToDb(0.5f * 0.8f),
                            Tolerance,
                            "Crossfade incoming player must reach final target VolumeDb."
                        );
                        AssertTrue(
                            _loader!.ActiveLeaseCount == 4,
                            $"Outgoing crossfade lease must be released after fade completion (active={_loader.ActiveLeaseCount})."
                        );

                        // Overlapping FadeIn 完了後の VolumeDb を確認
                        var fadeInPlayer = audioHost.GetNode<AudioStreamPlayer>("Voice2D_2");
                        AssertNear(
                            fadeInPlayer.VolumeDb,
                            Mathf.LinearToDb(0.5f * 0.7f),
                            Tolerance,
                            "Overlapping FadeIn must reach final target VolumeDb."
                        );

                        // ターゲット破棄後も再生継続すること（寿命分離）
                        _followTarget!.Free();
                        _followTarget = null;
                        _phase = 1;
                        _phaseElapsed = 0f;
                        _phaseStartTicksUsec = Godot.Time.GetTicksUsec();
                        _sawLoopPlayingAfterRestart = false;
                    }

                    return false;
                }

                if (_phase == 1)
                {
                    var audioHost = _caseRoot!.GetNode<Node>("UnityKitsAudio");
                    var voice2D1 = audioHost.GetNode<AudioStreamPlayer>("Voice2D_1");
                    var reachedRestartWindow =
                        _phaseElapsed >= LoopRestartWaitSeconds && phaseRealElapsed >= LoopRestartWaitSeconds;

                    if (reachedRestartWindow && _loopHandle.IsAlive && voice2D1.Playing)
                    {
                        _sawLoopPlayingAfterRestart = true;
                    }

                    if (
                        reachedRestartWindow
                        && (
                            _sawLoopPlayingAfterRestart
                            || (
                                _phaseElapsed >= LoopRestartMaxWaitSeconds
                                && phaseRealElapsed >= LoopRestartMaxWaitSeconds
                            )
                        )
                    )
                    {
                        var voice3D0 = audioHost.GetNode<AudioStreamPlayer3D>("Voice3D_0");

                        AssertTrue(_followHandle.IsAlive, "Followed voice must survive target destruction.");
                        AssertNear(
                            voice3D0.GlobalPosition.X,
                            7f,
                            Tolerance,
                            "Destroyed follow target must retain last known X."
                        );

                        // SetPosition による手動位置更新
                        _followHandle.SetPosition(new Vector3(12f, 13f, 14f));
                        AssertNear(
                            voice3D0.GlobalPosition.X,
                            12f,
                            Tolerance,
                            "SetPosition must update 3D GlobalPosition.X."
                        );
                        AssertNear(
                            voice3D0.GlobalPosition.Y,
                            13f,
                            Tolerance,
                            "SetPosition must update 3D GlobalPosition.Y."
                        );
                        AssertNear(
                            voice3D0.GlobalPosition.Z,
                            14f,
                            Tolerance,
                            "SetPosition must update 3D GlobalPosition.Z."
                        );

                        // GodotAudioHostNode の ProcessPriority が TestRunnerNode より後なため、
                        // 終端フレーム単発の Playing == false に左右されないよう再始動後の再生観測で判定する。
                        AssertTrue(
                            _loopHandle.IsAlive && _sawLoopPlayingAfterRestart,
                            "Looping short voice must be actively playing after restart."
                        );

                        // StopAll で全停止・全リース解放
                        _audio!.StopAll();
                        AssertTrue(!_crossfadeHandle.IsAlive, "StopAll must stop exclusive handle.");
                        AssertTrue(!_followHandle.IsAlive, "StopAll must stop follow handle.");
                        AssertTrue(!_loopHandle.IsAlive, "StopAll must stop loop handle.");
                        AssertTrue(!_fadeInSeHandle.IsAlive, "StopAll must stop overlapping fade-in handle.");
                        AssertTrue(_loader!.ActiveLeaseCount == 0, "StopAll must release all stream leases.");

                        // Phase 2: 非ループ音声の自然終了検証
                        var voice = _audio.Channels.General.Voice;
                        var bgm = _audio.Channels.General.Bgm;
                        _naturalEndVoiceStoppedCount = 0;
                        _naturalEndBgmStoppedCount = 0;
                        voice.Stopped += OnNaturalEndVoiceStopped;
                        bgm.Stopped += OnNaturalEndBgmStopped;

                        _naturalEndVoiceHandle = _audio
                            .PlayOverlapping(voice, "voice/short_oneshot")
                            .StartAsync()
                            .AsTask()
                            .GetAwaiter()
                            .GetResult();

                        _naturalEndBgmHandle = _audio
                            .PlayExclusive(bgm, "bgm/short_oneshot")
                            .StartAsync()
                            .AsTask()
                            .GetAwaiter()
                            .GetResult();

                        AssertTrue(
                            _naturalEndVoiceHandle.IsAlive && voice.IsPlaying,
                            "Non-looping overlapping voice must start playing."
                        );
                        AssertTrue(
                            _naturalEndBgmHandle.IsAlive && bgm.IsPlaying && bgm.CurrentAddress == "bgm/short_oneshot",
                            "Non-looping exclusive voice must start playing."
                        );
                        AssertTrue(_loader.ActiveLeaseCount == 2, "Both non-looping leases must be active.");

                        _phase = 2;
                        _phaseElapsed = 0f;
                        _phaseStartTicksUsec = Godot.Time.GetTicksUsec();
                    }

                    return false;
                }

                if (_phase == 2)
                {
                    // ハンドルの生死は Playing 直読みで、チャネル状態とリースの片付けは後段の _Process で行われる。
                    // 片付け完了まで待たないと終端フレームで偽失敗する。
                    var bothNaturalEnded =
                        !_naturalEndVoiceHandle.IsAlive
                        && !_naturalEndBgmHandle.IsAlive
                        && _loader!.ActiveLeaseCount == 0;
                    var reachedNaturalEndMaxWait =
                        _phaseElapsed >= NaturalEndMaxWaitSeconds && phaseRealElapsed >= NaturalEndMaxWaitSeconds;

                    if (
                        _phaseElapsed >= NaturalEndWaitSeconds
                        && phaseRealElapsed >= NaturalEndWaitSeconds
                        && (bothNaturalEnded || reachedNaturalEndMaxWait)
                    )
                    {
                        var voice = _audio!.Channels.General.Voice;
                        var bgm = _audio.Channels.General.Bgm;
                        voice.Stopped -= OnNaturalEndVoiceStopped;
                        bgm.Stopped -= OnNaturalEndBgmStopped;

                        AssertTrue(
                            !_naturalEndVoiceHandle.IsAlive && !voice.IsPlaying,
                            $"Non-looping overlapping voice must become dead and channel idle after natural end (alive={_naturalEndVoiceHandle.IsAlive}, playing={voice.IsPlaying}, bgmAlive={_naturalEndBgmHandle.IsAlive}, leases={_loader!.ActiveLeaseCount}, elapsed={_phaseElapsed}, real={phaseRealElapsed})."
                        );
                        AssertTrue(
                            _naturalEndVoiceStoppedCount == 0,
                            "Natural end of overlapping voice must not raise Stopped."
                        );

                        AssertTrue(
                            !_naturalEndBgmHandle.IsAlive && !bgm.IsPlaying && bgm.CurrentAddress is null,
                            "Non-looping exclusive voice must become dead and clear channel state after natural end."
                        );
                        AssertTrue(
                            _naturalEndBgmStoppedCount == 0,
                            "Natural end of exclusive voice must not raise Stopped."
                        );

                        AssertTrue(
                            _loader!.ActiveLeaseCount == 0,
                            $"Natural end must release all leases (active={_loader.ActiveLeaseCount})."
                        );

                        return true;
                    }

                    return false;
                }

                return true;
            }

            public void Dispose()
            {
                if (_audio is not null)
                {
                    _audio.Channels.General.Voice.Stopped -= OnNaturalEndVoiceStopped;
                    _audio.Channels.General.Bgm.Stopped -= OnNaturalEndBgmStopped;
                }

                _audio?.Dispose();
                _audio = null;

                if (_followTarget is not null && GodotObject.IsInstanceValid(_followTarget))
                {
                    _followTarget.Free();
                }

                _followTarget = null;

                if (_caseRoot is not null && GodotObject.IsInstanceValid(_caseRoot))
                {
                    _caseRoot.GetParent()?.RemoveChild(_caseRoot);
                    _caseRoot.Free();
                }

                _caseRoot = null;
            }

            private void OnNaturalEndVoiceStopped() => _naturalEndVoiceStoppedCount++;

            private void OnNaturalEndBgmStopped() => _naturalEndBgmStoppedCount++;

            private void VerifyLoaderFailureContracts()
            {
                var root = new Node { Name = "AudioFailureTestRoot" };
                _caseRoot!.AddChild(root);
                try
                {
                    // 既定ローダで存在しないリソースパスを指定すると例外送出
                    using var defaultAudio = GodotAudio.Create<SandboxAudioChannels>(root).Build();
                    AssertThrows<FileNotFoundException>(
                        () =>
                            defaultAudio
                                .PlayOverlapping(defaultAudio.Channels.General.Se, "res://nonexistent_audio_clip.wav")
                                .StartAsync()
                                .AsTask()
                                .GetAwaiter()
                                .GetResult(),
                        "Default GodotResourceAudioStreamLoader must throw FileNotFoundException for missing resource."
                    );

                    // 読み込み失敗時に既存の Exclusive 再生が維持されること
                    var loader = new TestAudioStreamLoader();
                    using var audio = GodotAudio.Create<SandboxAudioChannels>(root, loader).Build();
                    var bgm = audio.Channels.General.Bgm;
                    var existing = audio
                        .PlayExclusive(bgm, "bgm/ok")
                        .Loop()
                        .StartAsync()
                        .AsTask()
                        .GetAwaiter()
                        .GetResult();

                    loader.FailNextAddress = "bgm/broken";
                    AssertThrows<InvalidOperationException>(
                        () =>
                            audio
                                .PlayExclusive(bgm, "bgm/broken")
                                .Loop()
                                .StartAsync()
                                .AsTask()
                                .GetAwaiter()
                                .GetResult(),
                        "Loader exception must propagate rather than returning Invalid."
                    );

                    AssertTrue(existing.IsAlive, "Existing exclusive playback must survive failed switch load.");
                    AssertTrue(
                        bgm.CurrentAddress == "bgm/ok",
                        "Channel address must remain previous track after failed load."
                    );

                    // キャンセル済みトークンで OperationCanceledException 送出（Exclusive 再利用パス含め先頭で弾くこと）
                    using var cts = new CancellationTokenSource();
                    cts.Cancel();
                    AssertThrows<OperationCanceledException>(
                        () =>
                            audio
                                .PlayOverlapping(audio.Channels.General.Se, "se/cancelled")
                                .StartAsync(cts.Token)
                                .AsTask()
                                .GetAwaiter()
                                .GetResult(),
                        "Cancelled token must throw OperationCanceledException for overlapping."
                    );
                    AssertThrows<OperationCanceledException>(
                        () =>
                            audio
                                .PlayExclusive(bgm, "bgm/ok")
                                .Loop()
                                .StartAsync(cts.Token)
                                .AsTask()
                                .GetAwaiter()
                                .GetResult(),
                        "Cancelled token must throw OperationCanceledException before exclusive reuse."
                    );
                }
                finally
                {
                    root.GetParent()?.RemoveChild(root);
                    root.Free();
                }
            }

            private void VerifyWithStreamLoaderAndCustomBus()
            {
                var root = new Node { Name = "AudioBusAndLoaderTestRoot" };
                _caseRoot!.AddChild(root);

                var initialBusCount = AudioServer.BusCount;
                var busNameA = new StringName("UnityKitsTestBusA");
                var busNameB = new StringName("UnityKitsTestBusB");
                AudioServer.AddBus();
                AudioServer.SetBusName(initialBusCount, busNameA);
                AudioServer.AddBus();
                AudioServer.SetBusName(initialBusCount + 1, busNameB);

                try
                {
                    // WithStreamLoader と WithBus 継承の検証
                    var loader = new TestAudioStreamLoader();
                    using (
                        var audio = GodotAudio
                            .Create<SandboxAudioChannels>(root)
                            .WithStreamLoader(loader)
                            .WithBus(c => c.General, busNameA)
                            .Build()
                    )
                    {
                        var bgmHandle = audio
                            .PlayExclusive(audio.Channels.General.Bgm, "bgm/bus_a")
                            .Loop()
                            .StartAsync()
                            .AsTask()
                            .GetAwaiter()
                            .GetResult();
                        var seHandle = audio
                            .PlayOverlapping(audio.Channels.General.Se, "se/bus_a")
                            .Loop()
                            .StartAsync()
                            .AsTask()
                            .GetAwaiter()
                            .GetResult();

                        AssertTrue(bgmHandle.IsAlive && seHandle.IsAlive, "WithStreamLoader playback must start.");
                        AssertTrue(loader.LoadCount == 2, "WithStreamLoader must replace default stream loader.");

                        var audioHost = root.GetNode<Node>("UnityKitsAudio");
                        var bgmPlayer = audioHost.GetNode<AudioStreamPlayer>("Exclusive_General_Bgm_A");
                        var sePlayer = audioHost.GetNode<AudioStreamPlayer>("Voice2D_0");
                        AssertTrue(
                            bgmPlayer.Bus == busNameA,
                            $"BGM player must inherit custom bus A (actual={bgmPlayer.Bus})."
                        );
                        AssertTrue(
                            sePlayer.Bus == busNameA,
                            $"SE player must inherit custom bus A (actual={sePlayer.Bus})."
                        );
                    }

                    // 動的 SetBus の反映検証
                    using (var backend = new GodotAudioBackend(root, loader))
                    using (var dynamicAudio = new Audio<SandboxAudioChannels>(backend))
                    {
                        backend.SetBus(dynamicAudio.Channels.General, busNameA);

                        var bgmHandle = dynamicAudio
                            .PlayExclusive(dynamicAudio.Channels.General.Bgm, "bgm/dynamic_bus")
                            .Loop()
                            .StartAsync()
                            .AsTask()
                            .GetAwaiter()
                            .GetResult();
                        var seHandle = dynamicAudio
                            .PlayOverlapping(dynamicAudio.Channels.General.Se, "se/dynamic_bus")
                            .Loop()
                            .StartAsync()
                            .AsTask()
                            .GetAwaiter()
                            .GetResult();

                        AssertTrue(bgmHandle.IsAlive && seHandle.IsAlive, "Dynamic bus playback must start.");

                        var audioHost = root.GetNode<Node>("UnityKitsAudio");
                        var bgmPlayer = audioHost.GetNode<AudioStreamPlayer>("Exclusive_General_Bgm_A");
                        var sePlayer = audioHost.GetNode<AudioStreamPlayer>("Voice2D_0");
                        AssertTrue(bgmPlayer.Bus == busNameA, "Initial dynamic bus must be A.");
                        AssertTrue(sePlayer.Bus == busNameA, "Initial dynamic SE bus must be A.");

                        backend.SetBus(dynamicAudio.Channels.General, busNameB);
                        AssertTrue(bgmPlayer.Bus == busNameB, "Dynamic SetBus must update active BGM player to B.");
                        AssertTrue(sePlayer.Bus == busNameB, "Dynamic SetBus must update active SE player to B.");

                        backend.SetBus(dynamicAudio.Channels.General, null);
                        AssertTrue(
                            bgmPlayer.Bus == new StringName("Master"),
                            "Clearing bus must restore Master on BGM player."
                        );
                        AssertTrue(
                            sePlayer.Bus == new StringName("Master"),
                            "Clearing bus must restore Master on SE player."
                        );
                    }
                }
                finally
                {
                    while (AudioServer.BusCount > initialBusCount)
                    {
                        AudioServer.RemoveBus(AudioServer.BusCount - 1);
                    }

                    root.GetParent()?.RemoveChild(root);
                    root.Free();
                }
            }

            private void VerifyAsyncLoadInterruptions()
            {
                var root = new Node { Name = "AudioAsyncInterruptTestRoot" };
                _caseRoot!.AddChild(root);
                try
                {
                    // 1. ロード中の Stop 割り込み（Overlapping & Exclusive）
                    {
                        var deferred = new DeferredAudioStreamLoader();
                        using var audio = GodotAudio.Create<SandboxAudioChannels>(root, deferred).Build();
                        var se = audio.Channels.General.Se;
                        var bgm = audio.Channels.General.Bgm;

                        var seTask = audio.PlayOverlapping(se, "se/pending_stop").StartAsync().AsTask();
                        se.Stop();
                        deferred.CompleteNext();
                        var seHandle = seTask.GetAwaiter().GetResult();
                        AssertTrue(!seHandle.IsValid, "Overlapping load interrupted by Stop must return Invalid.");
                        AssertTrue(deferred.ActiveLeaseCount == 0, "Interrupted overlapping lease must be released.");

                        var bgmTask = audio.PlayExclusive(bgm, "bgm/pending_stop").Loop().StartAsync().AsTask();
                        bgm.Stop();
                        deferred.CompleteNext();
                        var bgmHandle = bgmTask.GetAwaiter().GetResult();
                        AssertTrue(!bgmHandle.IsValid, "Exclusive load interrupted by Stop must return Invalid.");
                        AssertTrue(deferred.ActiveLeaseCount == 0, "Interrupted exclusive lease must be released.");
                    }

                    // 2. ロード中の StopAll 割り込み
                    {
                        var deferred = new DeferredAudioStreamLoader();
                        using var audio = GodotAudio.Create<SandboxAudioChannels>(root, deferred).Build();
                        var seTask = audio
                            .PlayOverlapping(audio.Channels.General.Se, "se/pending_stopall")
                            .StartAsync()
                            .AsTask();
                        audio.StopAll();
                        deferred.CompleteNext();
                        var handle = seTask.GetAwaiter().GetResult();
                        AssertTrue(!handle.IsValid, "Load interrupted by StopAll must return Invalid.");
                        AssertTrue(deferred.ActiveLeaseCount == 0, "StopAll-interrupted lease must be released.");
                    }

                    // 3. ロード中の後続 PlayExclusive 割り込み
                    {
                        var deferred = new DeferredAudioStreamLoader();
                        using var audio = GodotAudio.Create<SandboxAudioChannels>(root, deferred).Build();
                        var bgm = audio.Channels.General.Bgm;

                        var firstTask = audio.PlayExclusive(bgm, "bgm/first_pending").Loop().StartAsync().AsTask();
                        var secondTask = audio.PlayExclusive(bgm, "bgm/second_pending").Loop().StartAsync().AsTask();

                        // 後続が先に完了、続いて先行が完了するケース
                        deferred.CompleteAt(1);
                        var secondHandle = secondTask.GetAwaiter().GetResult();
                        AssertTrue(
                            secondHandle.IsAlive && bgm.CurrentAddress == "bgm/second_pending",
                            "Superseding PlayExclusive must start and own channel."
                        );

                        deferred.CompleteAt(0);
                        var firstHandle = firstTask.GetAwaiter().GetResult();
                        AssertTrue(!firstHandle.IsValid, "Superseded PlayExclusive must return Invalid.");
                        AssertTrue(
                            deferred.ActiveLeaseCount == 1,
                            "Superseded lease must be released while superseding lease stays active."
                        );
                        AssertTrue(
                            bgm.CurrentAddress == "bgm/second_pending",
                            "Superseded PlayExclusive completion must not overwrite CurrentAddress."
                        );
                    }

                    // 4. ロード中の Dispose 割り込み
                    {
                        var deferred = new DeferredAudioStreamLoader();
                        var logger = new CapturingLogger();
                        var audio = GodotAudio.Create<SandboxAudioChannels>(root, deferred).WithLogger(logger).Build();

                        var bgmTask = audio
                            .PlayExclusive(audio.Channels.General.Bgm, "bgm/pending_dispose")
                            .Loop()
                            .StartAsync()
                            .AsTask();

                        audio.Dispose();
                        deferred.CompleteNext();

                        AssertThrows<ObjectDisposedException>(
                            () => bgmTask.GetAwaiter().GetResult(),
                            "Load completed after Dispose must throw ObjectDisposedException."
                        );
                        AssertTrue(deferred.ActiveLeaseCount == 0, "Post-Dispose lease must be released immediately.");
                        AssertTrue(logger.ErrorCount == 0, "Dispose race must not emit StreamLoadFailed error logs.");
                    }
                }
                finally
                {
                    root.GetParent()?.RemoveChild(root);
                    root.Free();
                }
            }

            private void VerifyVoicePoolStealingAndHandles()
            {
                var root = new Node { Name = "AudioStealingTestRoot" };
                _caseRoot!.AddChild(root);
                try
                {
                    var loader = new TestAudioStreamLoader();
                    var listener = new Node3D { Name = "StealListener" };
                    root.AddChild(listener);
                    listener.GlobalPosition = Vector3.Zero;

                    using var audio = GodotAudio
                        .Create<SandboxAudioChannels>(root, loader)
                        .WithPooledSourceCount(2)
                        .WithListenerNode(listener)
                        .Build();

                    var se = audio.Channels.General.Se;
                    var lowPrio = audio
                        .PlayOverlapping(se, "se/low")
                        .WithPriority(10)
                        .Loop()
                        .StartAsync()
                        .AsTask()
                        .GetAwaiter()
                        .GetResult();

                    var highPrio = audio
                        .PlayOverlapping(se, "se/high")
                        .WithPriority(20)
                        .Loop()
                        .StartAsync()
                        .AsTask()
                        .GetAwaiter()
                        .GetResult();

                    // 低優先度は奪取拒否され Invalid 返却・リース即解放
                    var rejected = audio
                        .PlayOverlapping(se, "se/rejected")
                        .WithPriority(5)
                        .StartAsync()
                        .AsTask()
                        .GetAwaiter()
                        .GetResult();

                    AssertTrue(!rejected.IsValid, "Lower priority sound must be rejected when pool is full.");
                    AssertTrue(loader.ActiveLeaseCount == 2, "Rejected sound lease must be released immediately.");

                    // 優先度 15 は優先度 10 のスロットを奪取
                    var stealer = audio
                        .PlayOverlapping(se, "se/stealer")
                        .WithPriority(15)
                        .Loop()
                        .StartAsync()
                        .AsTask()
                        .GetAwaiter()
                        .GetResult();

                    AssertTrue(stealer.IsAlive, "Higher priority incoming sound must steal weakest voice.");
                    AssertTrue(!lowPrio.IsAlive, "Stolen handle must no longer be alive.");
                    AssertTrue(highPrio.IsAlive, "Higher priority voice must remain alive.");

                    // 古いハンドルで Stop を呼んでも再利用後の新ボイスを誤停止しない契約
                    lowPrio.Stop();
                    AssertTrue(stealer.IsAlive, "Stale handle Stop() must not stop reused voice slot.");

                    // 同一優先度では距離が遠い 3D ボイスが奪取されること
                    audio.StopAll();
                    var nearHandle = audio
                        .PlayOverlapping(se, "se/near")
                        .WithPriority(10)
                        .AtPosition(new Vector3(2f, 0f, 0f))
                        .Loop()
                        .StartAsync()
                        .AsTask()
                        .GetAwaiter()
                        .GetResult();

                    var farHandle = audio
                        .PlayOverlapping(se, "se/far")
                        .WithPriority(10)
                        .AtPosition(new Vector3(50f, 0f, 0f))
                        .Loop()
                        .StartAsync()
                        .AsTask()
                        .GetAwaiter()
                        .GetResult();

                    var thirdHandle = audio
                        .PlayOverlapping(se, "se/third")
                        .WithPriority(10)
                        .AtPosition(new Vector3(5f, 0f, 0f))
                        .Loop()
                        .StartAsync()
                        .AsTask()
                        .GetAwaiter()
                        .GetResult();

                    AssertTrue(
                        thirdHandle.IsAlive && nearHandle.IsAlive,
                        "Closer voice must survive distance stealing."
                    );
                    AssertTrue(!farHandle.IsAlive, "Farthest voice must be stolen at equal priority.");

                    // 奪取タイブレーク 1: 同優先度では非ループがループより先に奪取されること
                    audio.StopAll();
                    var loopingHandle = audio
                        .PlayOverlapping(se, "se/looping")
                        .WithPriority(10)
                        .Loop()
                        .StartAsync()
                        .AsTask()
                        .GetAwaiter()
                        .GetResult();

                    var nonLoopingHandle = audio
                        .PlayOverlapping(se, "se/nonlooping")
                        .WithPriority(10)
                        .StartAsync()
                        .AsTask()
                        .GetAwaiter()
                        .GetResult();

                    var incomingLoopTie = audio
                        .PlayOverlapping(se, "se/incoming_loop_tie")
                        .WithPriority(10)
                        .Loop()
                        .StartAsync()
                        .AsTask()
                        .GetAwaiter()
                        .GetResult();

                    AssertTrue(
                        incomingLoopTie.IsAlive && loopingHandle.IsAlive,
                        "Looping voice must survive when non-looping voice has equal priority."
                    );
                    AssertTrue(
                        !nonLoopingHandle.IsAlive,
                        "Non-looping voice must be stolen before looping voice at equal priority."
                    );

                    // 奪取タイブレーク 2: 同優先度・同距離では古い再生が先に奪取されること
                    audio.StopAll();
                    var oldestHandle = audio
                        .PlayOverlapping(se, "se/oldest")
                        .WithPriority(10)
                        .AtPosition(new Vector3(10f, 0f, 0f))
                        .Loop()
                        .StartAsync()
                        .AsTask()
                        .GetAwaiter()
                        .GetResult();

                    var newerHandle = audio
                        .PlayOverlapping(se, "se/newer")
                        .WithPriority(10)
                        .AtPosition(new Vector3(10f, 0f, 0f))
                        .Loop()
                        .StartAsync()
                        .AsTask()
                        .GetAwaiter()
                        .GetResult();

                    var newestHandle = audio
                        .PlayOverlapping(se, "se/newest")
                        .WithPriority(10)
                        .AtPosition(new Vector3(10f, 0f, 0f))
                        .Loop()
                        .StartAsync()
                        .AsTask()
                        .GetAwaiter()
                        .GetResult();

                    AssertTrue(
                        newestHandle.IsAlive && newerHandle.IsAlive,
                        "Newer voice must survive equal-priority equal-distance stealing."
                    );
                    AssertTrue(
                        !oldestHandle.IsAlive,
                        "Oldest voice must be stolen first at equal priority and equal distance."
                    );

                    // 個別ハンドル停止とチャネル停止
                    newerHandle.Stop();
                    AssertTrue(
                        !newerHandle.IsAlive && newestHandle.IsAlive,
                        "Handle Stop() must stop only target voice."
                    );
                    se.Stop();
                    AssertTrue(
                        !newestHandle.IsAlive && !se.IsPlaying,
                        "Channel Stop() must stop all voices on channel."
                    );
                    AssertTrue(loader.ActiveLeaseCount == 0, "All leases must be released after channel stop.");
                }
                finally
                {
                    root.GetParent()?.RemoveChild(root);
                    root.Free();
                }
            }

            private void VerifySpatialSettingsMapping()
            {
                var root = new Node { Name = "AudioSpatialTestRoot" };
                _caseRoot!.AddChild(root);
                try
                {
                    var loader = new TestAudioStreamLoader();
                    var logger = new CapturingLogger();

                    using var audio = GodotAudio
                        .Create<SandboxAudioChannels>(root, loader)
                        .WithPooledSourceCount(2)
                        .WithLogger(logger)
                        .Build();

                    var spatialLinear = AudioSpatialSettings
                        .ThreeDimensional.WithSpatialBlend(0.75f)
                        .WithDistance(minDistance: 2.5f, maxDistance: 80f)
                        .WithRolloffMode(AudioRolloffMode.Linear)
                        .WithDopplerLevel(1.5f)
                        .WithSpread(45f);

                    var handle0 = audio
                        .PlayOverlapping(audio.Channels.General.Se, "se/spatial_linear")
                        .AtPosition(new Vector3(3f, 4f, 5f))
                        .WithSpatialSettings(spatialLinear)
                        .Loop()
                        .StartAsync()
                        .AsTask()
                        .GetAwaiter()
                        .GetResult();

                    AssertTrue(handle0.IsAlive, "Spatial linear voice must be alive.");

                    var audioHost = root.GetNode<Node>("UnityKitsAudio");
                    var player3D0 = audioHost.GetNode<AudioStreamPlayer3D>("Voice3D_0");
                    AssertNear(player3D0.GlobalPosition.X, 3f, Tolerance, "Fixed 3D position X mismatch.");
                    AssertNear(player3D0.GlobalPosition.Y, 4f, Tolerance, "Fixed 3D position Y mismatch.");
                    AssertNear(player3D0.GlobalPosition.Z, 5f, Tolerance, "Fixed 3D position Z mismatch.");
                    AssertNear(player3D0.UnitSize, 2.5f, Tolerance, "MinDistance must map to UnitSize.");
                    AssertNear(player3D0.MaxDistance, 80f, Tolerance, "MaxDistance must map to MaxDistance.");
                    AssertNear(
                        player3D0.PanningStrength,
                        0.75f,
                        Tolerance,
                        "SpatialBlend must map to PanningStrength."
                    );
                    AssertTrue(
                        player3D0.AttenuationModel == AudioStreamPlayer3D.AttenuationModelEnum.InverseDistance,
                        "Linear rolloff must map to AttenuationModelEnum.InverseDistance."
                    );
                    AssertTrue(
                        player3D0.DopplerTracking == AudioStreamPlayer3D.DopplerTrackingEnum.IdleStep,
                        "Positive DopplerLevel must map to DopplerTrackingEnum.IdleStep."
                    );
                    AssertTrue(
                        logger.WarningCount > 0,
                        "Non-zero Spread must emit a warning log rather than being silently ignored."
                    );

                    var spatialLog = AudioSpatialSettings
                        .ThreeDimensional.WithDistance(minDistance: 1f, maxDistance: 120f)
                        .WithRolloffMode(AudioRolloffMode.Logarithmic)
                        .WithDopplerLevel(0f);

                    var handle1 = audio
                        .PlayOverlapping(audio.Channels.General.Se, "se/spatial_log")
                        .AtPosition(new Vector3(-1f, 0f, 2f))
                        .WithSpatialSettings(spatialLog)
                        .Loop()
                        .StartAsync()
                        .AsTask()
                        .GetAwaiter()
                        .GetResult();

                    AssertTrue(handle1.IsAlive, "Spatial logarithmic voice must be alive.");
                    var player3D1 = audioHost.GetNode<AudioStreamPlayer3D>("Voice3D_1");
                    AssertTrue(
                        player3D1.AttenuationModel == AudioStreamPlayer3D.AttenuationModelEnum.Logarithmic,
                        "Logarithmic rolloff must map to AttenuationModelEnum.Logarithmic."
                    );
                    AssertTrue(
                        player3D1.DopplerTracking == AudioStreamPlayer3D.DopplerTrackingEnum.Disabled,
                        "Zero DopplerLevel must map to DopplerTrackingEnum.Disabled."
                    );
                }
                finally
                {
                    root.GetParent()?.RemoveChild(root);
                    root.Free();
                }
            }

            private void VerifyEarlyHostDestruction()
            {
                var ephemeralParent = new Node { Name = "EphemeralAudioParent" };
                _caseRoot!.AddChild(ephemeralParent);

                var loader = new TestAudioStreamLoader();
                using var audio = GodotAudio.Create<SandboxAudioChannels>(ephemeralParent, loader).Build();
                var bgm = audio.Channels.General.Bgm;
                var stoppedCount = 0;
                bgm.Stopped += () => stoppedCount++;

                var handle = audio
                    .PlayExclusive(bgm, "bgm/ephemeral")
                    .Loop()
                    .StartAsync()
                    .AsTask()
                    .GetAwaiter()
                    .GetResult();

                AssertTrue(handle.IsAlive && loader.ActiveLeaseCount == 1, "Ephemeral playback must start.");

                // 親ノード破棄により内部ホストも破棄される
                ephemeralParent.GetParent()?.RemoveChild(ephemeralParent);
                ephemeralParent.Free();

                AssertTrue(!handle.IsAlive, "Handle must become dead when host is freed.");
                AssertTrue(
                    !bgm.IsPlaying && stoppedCount == 1,
                    "Channel must notify stopped on early host destruction."
                );
                AssertTrue(loader.ActiveLeaseCount == 0, "Leases must be released on early host destruction.");

                var afterDestroy = audio
                    .PlayExclusive(bgm, "bgm/after_destroy")
                    .StartAsync()
                    .AsTask()
                    .GetAwaiter()
                    .GetResult();
                AssertTrue(!afterDestroy.IsValid, "PlayAsync after early host destruction must return Invalid.");
            }

            private static void AssertNear(float actual, float expected, float tolerance, string message)
            {
                if (MathF.Abs(actual - expected) > tolerance)
                {
                    throw new InvalidOperationException($"{message} (actual={actual}, expected={expected})");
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

            private static AudioStreamWav CreateSilentWav(int frameCount) =>
                new()
                {
                    Format = AudioStreamWav.FormatEnum.Format16Bits,
                    MixRate = SampleRateHz,
                    Stereo = false,
                    LoopMode = AudioStreamWav.LoopModeEnum.Disabled,
                    Data = new byte[frameCount * BytesPerSample16Bit],
                };

            private sealed class TestAudioStreamLoader : IGodotAudioStreamLoader
            {
                private readonly AudioStreamWav _longStream = CreateSilentWav(LongToneFrames);
                private readonly AudioStreamWav _shortStream = CreateSilentWav(ShortToneFrames);

                public int LoadCount { get; private set; }

                public int ActiveLeaseCount { get; private set; }

                public string? FailNextAddress { get; set; }

                public ValueTask<GodotAudioStreamLease> LoadAsync(
                    string address,
                    CancellationToken cancellationToken = default
                )
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (string.Equals(address, FailNextAddress, StringComparison.Ordinal))
                    {
                        FailNextAddress = null;
                        throw new InvalidOperationException($"Simulated stream load failure for '{address}'.");
                    }

                    LoadCount++;
                    ActiveLeaseCount++;
                    var stream = address.Contains("short", StringComparison.Ordinal) ? _shortStream : _longStream;
                    return new ValueTask<GodotAudioStreamLease>(
                        new GodotAudioStreamLease(stream, new TrackingRelease(() => ActiveLeaseCount--))
                    );
                }
            }

            private sealed class DeferredAudioStreamLoader : IGodotAudioStreamLoader
            {
                private readonly AudioStreamWav _stream = CreateSilentWav(LongToneFrames);
                private readonly List<TaskCompletionSource<GodotAudioStreamLease>> _pending = new();

                public int ActiveLeaseCount { get; private set; }

                public ValueTask<GodotAudioStreamLease> LoadAsync(
                    string address,
                    CancellationToken cancellationToken = default
                )
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var tcs = new TaskCompletionSource<GodotAudioStreamLease>();
                    _pending.Add(tcs);
                    return new ValueTask<GodotAudioStreamLease>(tcs.Task);
                }

                public void CompleteNext()
                {
                    if (_pending.Count == 0)
                    {
                        throw new InvalidOperationException("No pending deferred loads to complete.");
                    }

                    var tcs = _pending[0];
                    _pending.RemoveAt(0);
                    ActiveLeaseCount++;
                    tcs.SetResult(new GodotAudioStreamLease(_stream, new TrackingRelease(() => ActiveLeaseCount--)));
                }

                public void CompleteAt(int index)
                {
                    var tcs = _pending[index];
                    ActiveLeaseCount++;
                    tcs.SetResult(new GodotAudioStreamLease(_stream, new TrackingRelease(() => ActiveLeaseCount--)));
                }
            }

            private sealed class TrackingRelease : IDisposable
            {
                private Action? _onDispose;

                public TrackingRelease(Action onDispose)
                {
                    _onDispose = onDispose;
                }

                public void Dispose()
                {
                    var callback = _onDispose;
                    _onDispose = null;
                    callback?.Invoke();
                }
            }

            private sealed class CapturingLogger : ILogger
            {
                public int WarningCount { get; private set; }

                public int ErrorCount { get; private set; }

                public IDisposable BeginScope<TState>(TState state)
                    where TState : notnull => NoOpScope.Instance;

                public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

                public void Log<TState>(
                    LogLevel logLevel,
                    EventId eventId,
                    TState state,
                    Exception? exception,
                    Func<TState, Exception?, string> formatter
                )
                {
                    if (logLevel == LogLevel.Warning)
                    {
                        WarningCount++;
                    }
                    else if (logLevel == LogLevel.Error)
                    {
                        ErrorCount++;
                    }
                }

                private sealed class NoOpScope : IDisposable
                {
                    public static readonly NoOpScope Instance = new();

                    public void Dispose() { }
                }
            }
        }
    }
}
