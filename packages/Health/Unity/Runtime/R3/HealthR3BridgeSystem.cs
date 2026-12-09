#if UNITYKITS_HEALTH_R3
using System.Collections.Generic;
using Unity.Entities;

namespace UnityKits.Health.R3
{
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateAfter(typeof(HealthSystemGroup))]
    public partial class HealthR3BridgeSystem : SystemBase
    {
        private readonly List<HealthDamagedEvent> _damagedScratch = new();
        private readonly List<HealthHealedEvent> _healedScratch = new();
        private readonly List<HealthDiedEvent> _diedScratch = new();
        private readonly List<HealthRevivedEvent> _revivedScratch = new();
        private readonly List<HealthMaxChangedEvent> _maxChangedScratch = new();
        private HealthEventStream? _stream;

        public HealthEventStream Stream => _stream ??= new HealthEventStream();

        protected override void OnCreate()
        {
            _stream ??= new HealthEventStream();
            RequireForUpdate<HealthEventSingleton>();
        }

        protected override void OnUpdate()
        {
            if (_stream is null)
            {
                return;
            }

            if (!SystemAPI.TryGetSingletonEntity<HealthEventSingleton>(out var singleton))
            {
                return;
            }

            // 購読ハンドラからの構造変更や再入要求に耐えるため、ネイティブバッファを先に退避する
            CopyBuffer(EntityManager.GetBuffer<HealthDamagedEvent>(singleton), _damagedScratch);
            CopyBuffer(EntityManager.GetBuffer<HealthHealedEvent>(singleton), _healedScratch);
            CopyBuffer(EntityManager.GetBuffer<HealthDiedEvent>(singleton), _diedScratch);
            CopyBuffer(EntityManager.GetBuffer<HealthRevivedEvent>(singleton), _revivedScratch);
            CopyBuffer(EntityManager.GetBuffer<HealthMaxChangedEvent>(singleton), _maxChangedScratch);

            try
            {
                for (var i = 0; i < _maxChangedScratch.Count; i++)
                {
                    _stream.PublishMaxChanged(_maxChangedScratch[i]);
                }

                for (var i = 0; i < _revivedScratch.Count; i++)
                {
                    _stream.PublishRevived(_revivedScratch[i]);
                }

                for (var i = 0; i < _damagedScratch.Count; i++)
                {
                    _stream.PublishDamaged(_damagedScratch[i]);
                }

                for (var i = 0; i < _healedScratch.Count; i++)
                {
                    _stream.PublishHealed(_healedScratch[i]);
                }

                for (var i = 0; i < _diedScratch.Count; i++)
                {
                    _stream.PublishDied(_diedScratch[i]);
                }
            }
            finally
            {
                _maxChangedScratch.Clear();
                _revivedScratch.Clear();
                _damagedScratch.Clear();
                _healedScratch.Clear();
                _diedScratch.Clear();
            }
        }

        protected override void OnDestroy()
        {
            _stream?.Dispose();
            _stream = null;
        }

        private static void CopyBuffer<T>(DynamicBuffer<T> source, List<T> destination)
            where T : unmanaged, IBufferElementData
        {
            destination.Clear();
            for (var i = 0; i < source.Length; i++)
            {
                destination.Add(source[i]);
            }
        }
    }
}
#endif
