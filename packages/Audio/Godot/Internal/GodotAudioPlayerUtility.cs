using System;
using Godot;
using Microsoft.Extensions.Logging;

namespace UnityKits.Audio.Godot.Internal
{
    internal static class GodotAudioPlayerUtility
    {
        public static readonly StringName DefaultBusName = new("Master");

        public const float MaxLinearVolume = 1f;
        public const float MinAudibleLinearVolume = 0.0001f;
        public const float SilentVolumeDb = -80f;
        public const float MinPitchScale = 0.0001f;
        public const float MinUnitSize = 0.0001f;
        public const float ZeroSpreadDegrees = 0f;
        public const float ZeroDopplerLevel = 0f;
        public const float PlaybackStartPositionSeconds = 0f;

        public static float LinearToVolumeDb(float linearVolume)
        {
            if (float.IsNaN(linearVolume) || linearVolume <= MinAudibleLinearVolume)
            {
                return SilentVolumeDb;
            }

            var clamped = Math.Clamp(linearVolume, MinAudibleLinearVolume, MaxLinearVolume);
            return Mathf.LinearToDb(clamped);
        }

        public static float ClampPitchScale(float pitch)
        {
            if (float.IsNaN(pitch) || pitch <= MinPitchScale)
            {
                return MinPitchScale;
            }

            return float.IsPositiveInfinity(pitch) ? float.MaxValue : pitch;
        }

        public static AudioStreamPlayer3D.AttenuationModelEnum ToGodotAttenuationModel(AudioRolloffMode mode) =>
            mode == AudioRolloffMode.Linear
                ? AudioStreamPlayer3D.AttenuationModelEnum.InverseDistance
                : AudioStreamPlayer3D.AttenuationModelEnum.Logarithmic;

        public static AudioStreamPlayer3D.DopplerTrackingEnum ToGodotDopplerTracking(float dopplerLevel) =>
            dopplerLevel > ZeroDopplerLevel
                ? AudioStreamPlayer3D.DopplerTrackingEnum.IdleStep
                : AudioStreamPlayer3D.DopplerTrackingEnum.Disabled;

        public static void ApplySpatialSettings(
            AudioStreamPlayer3D player,
            in AudioSpatialSettings settings,
            ILogger logger,
            string address
        )
        {
            // Godot の AudioStreamPlayer3D は UnitSize に正値を要求するため 0 付近を微小正値へ丸める。
            player.UnitSize = Math.Max(MinUnitSize, settings.MinDistance);
            player.MaxDistance = settings.MaxDistance;
            player.AttenuationModel = ToGodotAttenuationModel(settings.RolloffMode);
            player.PanningStrength = settings.SpatialBlend;
            player.DopplerTracking = ToGodotDopplerTracking(settings.DopplerLevel);

            if (settings.Spread > ZeroSpreadDegrees && logger.IsEnabled(LogLevel.Warning))
            {
                GodotAudioLog.SpreadNotSupported(logger, settings.Spread, address);
            }
        }

        public static void StopAndClearPlayer(AudioStreamPlayer? player)
        {
            if (player is null || !GodotObject.IsInstanceValid(player))
            {
                return;
            }

            player.StreamPaused = false;
            player.Stop();
            player.Stream = null;
        }

        public static void StopAndClearPlayer(AudioStreamPlayer3D? player)
        {
            if (player is null || !GodotObject.IsInstanceValid(player))
            {
                return;
            }

            player.StreamPaused = false;
            player.Stop();
            player.Stream = null;
        }

        public static void DisposeLeaseSafely(GodotAudioStreamLease? lease, ILogger logger, string address)
        {
            if (!lease.HasValue)
            {
                return;
            }

            try
            {
                lease.Value.Dispose();
            }
            catch (Exception exception)
            {
                if (logger.IsEnabled(LogLevel.Warning))
                {
                    GodotAudioLog.LeaseReleaseFailed(logger, address, exception);
                }
            }
        }
    }
}
