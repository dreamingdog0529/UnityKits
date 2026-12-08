using System;
using Unity.Entities;
using UnityKits.Time;

namespace UnityKits.Projectiles.Time
{
    public static class ProjectileTimeExtensions
    {
        public static IDisposable BindProjectilesTime(this TimeChannel channel, World world)
        {
            if (channel is null)
            {
                throw new ArgumentNullException(nameof(channel));
            }

            if (world is null || !world.IsCreated)
            {
                throw new ArgumentException("World must be created and non-null.", nameof(world));
            }

            return new TimeChannelBinding(channel, world);
        }

        private sealed class TimeChannelBinding : IDisposable
        {
            private readonly TimeChannel _channel;
            private readonly World _world;
            private bool _disposed;

            public TimeChannelBinding(TimeChannel channel, World world)
            {
                _channel = channel;
                _world = world;

                Sync();
                _channel.EffectiveScaleChanged += OnEffectiveScaleChanged;
                _channel.IsEffectivelyPausedChanged += OnEffectivePausedChanged;
            }

            private void OnEffectiveScaleChanged(float _)
            {
                Sync();
            }

            private void OnEffectivePausedChanged(bool _)
            {
                Sync();
            }

            private void Sync()
            {
                if (_disposed || !_world.IsCreated)
                {
                    return;
                }

                var em = _world.EntityManager;
                var singleton = ProjectileFactory.EnsureSingleton(em);
                em.SetComponentData(
                    singleton,
                    new ProjectileTimeScale
                    {
                        Scale = _channel.EffectiveScale,
                        Paused = _channel.IsEffectivelyPaused ? (byte)1 : (byte)0,
                    }
                );
            }

            public void Dispose()
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                _channel.EffectiveScaleChanged -= OnEffectiveScaleChanged;
                _channel.IsEffectivelyPausedChanged -= OnEffectivePausedChanged;
            }
        }
    }
}
