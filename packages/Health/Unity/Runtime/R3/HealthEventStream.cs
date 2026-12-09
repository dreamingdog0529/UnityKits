#if UNITYKITS_HEALTH_R3
using System;
using R3;
using Unity.Entities;

namespace UnityKits.Health.R3
{
    public sealed class HealthEventStream : IDisposable
    {
        private readonly Subject<HealthDamagedEvent> _damaged = new();
        private readonly Subject<HealthHealedEvent> _healed = new();
        private readonly Subject<HealthDiedEvent> _died = new();
        private readonly Subject<HealthRevivedEvent> _revived = new();
        private readonly Subject<HealthMaxChangedEvent> _maxChanged = new();
        private bool _disposed;

        public Observable<HealthDamagedEvent> OnDamaged => _damaged;
        public Observable<HealthHealedEvent> OnHealed => _healed;
        public Observable<HealthDiedEvent> OnDied => _died;
        public Observable<HealthRevivedEvent> OnRevived => _revived;
        public Observable<HealthMaxChangedEvent> OnMaxChanged => _maxChanged;

        internal void PublishDamaged(in HealthDamagedEvent ev)
        {
            if (!_disposed)
            {
                _damaged.OnNext(ev);
            }
        }

        internal void PublishHealed(in HealthHealedEvent ev)
        {
            if (!_disposed)
            {
                _healed.OnNext(ev);
            }
        }

        internal void PublishDied(in HealthDiedEvent ev)
        {
            if (!_disposed)
            {
                _died.OnNext(ev);
            }
        }

        internal void PublishRevived(in HealthRevivedEvent ev)
        {
            if (!_disposed)
            {
                _revived.OnNext(ev);
            }
        }

        internal void PublishMaxChanged(in HealthMaxChangedEvent ev)
        {
            if (!_disposed)
            {
                _maxChanged.OnNext(ev);
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _damaged.OnCompleted();
            _healed.OnCompleted();
            _died.OnCompleted();
            _revived.OnCompleted();
            _maxChanged.OnCompleted();
            _damaged.Dispose();
            _healed.Dispose();
            _died.Dispose();
            _revived.Dispose();
            _maxChanged.Dispose();
        }
    }

    public static class HealthEventStreamExtensions
    {
        public static Observable<HealthDamagedEvent> ForEntity(
            this Observable<HealthDamagedEvent> source,
            Entity entity
        )
        {
            if (source is null)
            {
                throw new ArgumentNullException(nameof(source));
            }

            return source.Where(e => e.Target == entity);
        }

        public static Observable<HealthHealedEvent> ForEntity(this Observable<HealthHealedEvent> source, Entity entity)
        {
            if (source is null)
            {
                throw new ArgumentNullException(nameof(source));
            }

            return source.Where(e => e.Target == entity);
        }

        public static Observable<HealthDiedEvent> ForEntity(this Observable<HealthDiedEvent> source, Entity entity)
        {
            if (source is null)
            {
                throw new ArgumentNullException(nameof(source));
            }

            return source.Where(e => e.Target == entity);
        }

        public static Observable<HealthRevivedEvent> ForEntity(
            this Observable<HealthRevivedEvent> source,
            Entity entity
        )
        {
            if (source is null)
            {
                throw new ArgumentNullException(nameof(source));
            }

            return source.Where(e => e.Target == entity);
        }

        public static Observable<HealthMaxChangedEvent> ForEntity(
            this Observable<HealthMaxChangedEvent> source,
            Entity entity
        )
        {
            if (source is null)
            {
                throw new ArgumentNullException(nameof(source));
            }

            return source.Where(e => e.Target == entity);
        }
    }
}
#endif
