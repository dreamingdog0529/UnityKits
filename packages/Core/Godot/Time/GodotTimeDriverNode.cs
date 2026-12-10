using System;
using System.Collections.Generic;
using Godot;

namespace UnityKits.Time
{
    /// <summary><see cref="Node._Process(double)"/> から <see cref="Time{TChannels}"/> を毎フレーム駆動する Godot ノード</summary>
    public sealed partial class GodotTimeDriverNode : Node
    {
        /// <summary>既定のプロセス優先度（通常の <see cref="Node._Process(double)"/> より先に時間更新を完了させる負値）</summary>
        public const int DefaultProcessPriority = -1000;

        private const float MinDeltaTime = 0f;

        private readonly List<Entry> _entries = [];
        private float _maxDeltaTime = float.PositiveInfinity;
        private bool _isTicking;
        private bool _needsCompaction;

        /// <summary>既定優先度で <see cref="GodotTimeDriverNode"/> を初期化</summary>
        public GodotTimeDriverNode()
        {
            ProcessPriority = DefaultProcessPriority;
            SetProcess(false);
        }

        internal event Action? Predeleting;

        /// <summary>ノード全体で適用する 1 フレームあたりの最大非スケール経過時間（秒）</summary>
        public float MaxDeltaTime
        {
            get => _maxDeltaTime;
            set
            {
                ValidateMaxDeltaTime(value, nameof(value));
                _maxDeltaTime = value;
            }
        }

        /// <summary>現在アタッチされている <see cref="Time{TChannels}"/> の件数</summary>
        public int AttachedCount
        {
            get
            {
                var count = 0;
                for (var i = 0; i < _entries.Count; i++)
                {
                    if (_entries[i].IsActive)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        /// <summary>指定した <see cref="Time{TChannels}"/> をこのノードの <see cref="_Process(double)"/> に接続</summary>
        public IDisposable Attach<TChannels>(Time<TChannels> time, float maxDeltaTime = float.PositiveInfinity)
            where TChannels : class, ITimeChannelSet, new()
        {
            ArgumentNullException.ThrowIfNull(time);
            ObjectDisposedException.ThrowIf(!GodotObject.IsInstanceValid(this) || IsQueuedForDeletion(), this);
            ValidateMaxDeltaTime(maxDeltaTime, nameof(maxDeltaTime));

            for (var i = 0; i < _entries.Count; i++)
            {
                var existing = _entries[i];
                if (existing.IsActive && ReferenceEquals(existing.Owner, time))
                {
                    throw new InvalidOperationException(
                        "The specified Time instance is already attached to this GodotTimeDriverNode."
                    );
                }
            }

            var entry = new Entry(time, time.Tick, maxDeltaTime);
            _entries.Add(entry);
            SetProcess(true);
            return new DetachHandle(this, entry);
        }

        /// <summary>登録中のすべての <see cref="Time{TChannels}"/> を解除</summary>
        public void DetachAll()
        {
            for (var i = 0; i < _entries.Count; i++)
            {
                _entries[i].IsActive = false;
            }

            if (_isTicking)
            {
                _needsCompaction = true;
            }
            else
            {
                _entries.Clear();
                UpdateProcessState();
            }
        }

        /// <inheritdoc />
        public override void _Process(double delta)
        {
            if (_isTicking || _entries.Count == 0)
            {
                return;
            }

            var rawDelta = (float)delta;
            _isTicking = true;
            try
            {
                var count = _entries.Count;
                for (var i = 0; i < count; i++)
                {
                    var entry = _entries[i];
                    if (!entry.IsActive)
                    {
                        continue;
                    }

                    var limit = MathF.Min(_maxDeltaTime, entry.MaxDeltaTime);
                    var clampedDelta = SanitizeDelta(rawDelta, limit);
                    try
                    {
                        entry.Tick(clampedDelta);
                    }
                    catch (Exception ex)
                    {
                        GD.PushError($"[UnityKits.Core.Godot] Time.Tick failed: {ex}");
                    }
                }
            }
            finally
            {
                _isTicking = false;
                if (_needsCompaction)
                {
                    CompactEntries();
                }
            }
        }

        /// <inheritdoc />
        public override void _Notification(int what)
        {
            // _ExitTree ではなく破棄確定時のみクリアすることで、一時的なシーンツリー再配置での登録消失を防ぐ。
            if (what == NotificationPredelete)
            {
                var handler = Predeleting;
                Predeleting = null;
                DetachAll();
                if (handler is not null)
                {
                    try
                    {
                        handler();
                    }
                    catch (Exception ex)
                    {
                        GD.PushError($"[UnityKits.Core.Godot] GodotTimeDriverNode predelete handler failed: {ex}");
                    }
                }
            }
        }

        internal static float SanitizeDelta(float rawDelta, float maxDeltaTime)
        {
            if (float.IsNaN(rawDelta) || rawDelta <= MinDeltaTime)
            {
                return MinDeltaTime;
            }

            if (float.IsPositiveInfinity(rawDelta))
            {
                return float.IsPositiveInfinity(maxDeltaTime) ? MinDeltaTime : maxDeltaTime;
            }

            return rawDelta > maxDeltaTime ? maxDeltaTime : rawDelta;
        }

        internal static void ValidateMaxDeltaTime(float maxDeltaTime, string paramName)
        {
            if (float.IsNaN(maxDeltaTime) || maxDeltaTime < MinDeltaTime)
            {
                throw new ArgumentOutOfRangeException(
                    paramName,
                    maxDeltaTime,
                    "Max delta time must be a non-negative number or positive infinity."
                );
            }
        }

        private void Detach(Entry entry)
        {
            if (!entry.IsActive)
            {
                return;
            }

            entry.IsActive = false;
            if (_isTicking)
            {
                _needsCompaction = true;
            }
            else
            {
                _entries.Remove(entry);
                UpdateProcessState();
            }
        }

        private void CompactEntries()
        {
            _needsCompaction = false;
            for (var i = _entries.Count - 1; i >= 0; i--)
            {
                if (!_entries[i].IsActive)
                {
                    _entries.RemoveAt(i);
                }
            }

            UpdateProcessState();
        }

        private void UpdateProcessState()
        {
            if (GodotObject.IsInstanceValid(this) && !IsQueuedForDeletion())
            {
                SetProcess(_entries.Count > 0);
            }
        }

        private sealed class Entry
        {
            public Entry(object owner, Action<float> tick, float maxDeltaTime)
            {
                Owner = owner;
                Tick = tick;
                MaxDeltaTime = maxDeltaTime;
                IsActive = true;
            }

            public object Owner { get; }

            public Action<float> Tick { get; }

            public float MaxDeltaTime { get; }

            public bool IsActive { get; set; }
        }

        private sealed class DetachHandle : IDisposable
        {
            private GodotTimeDriverNode? _driver;
            private Entry? _entry;

            public DetachHandle(GodotTimeDriverNode driver, Entry entry)
            {
                _driver = driver;
                _entry = entry;
            }

            public void Dispose()
            {
                var driver = _driver;
                var entry = _entry;
                if (driver is null || entry is null)
                {
                    return;
                }

                _driver = null;
                _entry = null;
                driver.Detach(entry);
            }
        }
    }
}
