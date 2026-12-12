using System;
using Microsoft.Extensions.Logging;

namespace UnityKits.Audio.Godot.Internal
{
    internal static class GodotAudioLog
    {
        private static readonly Action<ILogger, Exception?> _hostFreedBeforeDispose = LoggerMessage.Define(
            LogLevel.Warning,
            new EventId(1, nameof(HostFreedBeforeDispose)),
            "GodotAudioHostNode was freed before GodotAudioBackend.Dispose(); stopping all playback."
        );

        private static readonly Action<ILogger, string, Exception?> _streamLoadFailed = LoggerMessage.Define<string>(
            LogLevel.Error,
            new EventId(2, nameof(StreamLoadFailed)),
            "Failed to load audio stream '{Address}'."
        );

        private static readonly Action<ILogger, Exception?> _listenerPositionSourceFailed = LoggerMessage.Define(
            LogLevel.Warning,
            new EventId(3, nameof(ListenerPositionSourceFailed)),
            "Listener position source threw while resolving position."
        );

        private static readonly Action<ILogger, float, string, Exception?> _spreadNotSupported = LoggerMessage.Define<
            float,
            string
        >(
            LogLevel.Warning,
            new EventId(4, nameof(SpreadNotSupported)),
            "AudioSpatialSettings.Spread ({Spread}) has no equivalent property on Godot AudioStreamPlayer3D and is not applied for '{Address}'."
        );

        private static readonly Action<ILogger, string, Exception?> _leaseReleaseFailed = LoggerMessage.Define<string>(
            LogLevel.Warning,
            new EventId(5, nameof(LeaseReleaseFailed)),
            "Failed to release audio stream lease for '{Address}'."
        );

        private static readonly Action<ILogger, string, string, Exception?> _exclusiveStarted = LoggerMessage.Define<
            string,
            string
        >(
            LogLevel.Debug,
            new EventId(6, nameof(ExclusiveStarted)),
            "Started exclusive playback '{Address}' on channel '{ChannelPath}'."
        );

        private static readonly Action<ILogger, string, string, string, Exception?> _exclusiveCrossfadeStarted =
            LoggerMessage.Define<string, string, string>(
                LogLevel.Debug,
                new EventId(7, nameof(ExclusiveCrossfadeStarted)),
                "Started crossfade from '{PreviousAddress}' to '{Address}' on channel '{ChannelPath}'."
            );

        private static readonly Action<ILogger, string, int, int, Exception?> _voicePoolRejected = LoggerMessage.Define<
            string,
            int,
            int
        >(
            LogLevel.Debug,
            new EventId(8, nameof(VoicePoolRejected)),
            "Voice pool exhausted; rejected '{Address}' with priority {IncomingPriority} because lowest active voice has priority {VictimPriority}."
        );

        private static readonly Action<ILogger, string, int, string, int, Exception?> _voicePoolStolen =
            LoggerMessage.Define<string, int, string, int>(
                LogLevel.Warning,
                new EventId(9, nameof(VoicePoolStolen)),
                "Voice pool exhausted; stealing voice from '{VictimAddress}' with priority {VictimPriority} for '{IncomingAddress}' with priority {IncomingPriority}."
            );

        private static readonly Action<ILogger, string, Exception?> _positionSourceFailed =
            LoggerMessage.Define<string>(
                LogLevel.Warning,
                new EventId(10, nameof(PositionSourceFailed)),
                "Position source threw while tracking '{Address}'; detaching position source."
            );

        public static void HostFreedBeforeDispose(ILogger logger) => _hostFreedBeforeDispose(logger, null);

        public static void StreamLoadFailed(ILogger logger, string address, Exception exception) =>
            _streamLoadFailed(logger, address, exception);

        public static void ListenerPositionSourceFailed(ILogger logger, Exception exception) =>
            _listenerPositionSourceFailed(logger, exception);

        public static void SpreadNotSupported(ILogger logger, float spread, string address) =>
            _spreadNotSupported(logger, spread, address, null);

        public static void LeaseReleaseFailed(ILogger logger, string address, Exception exception) =>
            _leaseReleaseFailed(logger, address, exception);

        public static void ExclusiveStarted(ILogger logger, string address, string channelPath) =>
            _exclusiveStarted(logger, address, channelPath, null);

        public static void ExclusiveCrossfadeStarted(
            ILogger logger,
            string previousAddress,
            string address,
            string channelPath
        ) => _exclusiveCrossfadeStarted(logger, previousAddress, address, channelPath, null);

        public static void VoicePoolRejected(
            ILogger logger,
            string address,
            int incomingPriority,
            int victimPriority
        ) => _voicePoolRejected(logger, address, incomingPriority, victimPriority, null);

        public static void VoicePoolStolen(
            ILogger logger,
            string victimAddress,
            int victimPriority,
            string incomingAddress,
            int incomingPriority
        ) => _voicePoolStolen(logger, victimAddress, victimPriority, incomingAddress, incomingPriority, null);

        public static void PositionSourceFailed(ILogger logger, string address, Exception exception) =>
            _positionSourceFailed(logger, address, exception);
    }
}
