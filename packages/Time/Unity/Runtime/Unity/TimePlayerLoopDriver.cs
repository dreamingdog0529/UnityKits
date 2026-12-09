using System;
using System.Collections.Generic;
using System.Threading;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.LowLevel;
using UnityEngine.PlayerLoop;

namespace UnityKits.Time
{
    // MonoBehaviour ドライバではなく PlayerLoop の Update 先頭へ差し込む。隠し GameObject や DefaultExecutionOrder に依存せず、すべての MonoBehaviour.Update より前に全チャネルを更新するため。
    internal static partial class TimePlayerLoopDriver
    {
        private const float MinDeltaTime = 0f;

        private static readonly List<LoopEntry> _entries = new List<LoopEntry>();
        private static bool _isInstalled;
        private static bool _hooksRegistered;
        private static bool _isTicking;
        private static bool _needsCompaction;

        public static IDisposable Attach<TChannels>(Time<TChannels> time, float maxDeltaTime)
            where TChannels : class, ITimeChannelSet, new()
        {
            EnsureLifecycleHooks();

            for (var i = 0; i < _entries.Count; i++)
            {
                var existing = _entries[i];
                if (!existing.IsDisposed && existing.MatchesTarget(time))
                {
                    throw new InvalidOperationException(
                        "The specified Time instance is already attached to the PlayerLoop."
                    );
                }
            }

            var entry = new LoopEntry<TChannels>(time, maxDeltaTime);
            _entries.Add(entry);

            if (!_isInstalled || !IsInstalledInCurrentPlayerLoop())
            {
                try
                {
                    InstallLoop();
                }
                catch
                {
                    _entries.Remove(entry);
                    entry.MarkDisposedWithoutDetach();
                    throw;
                }
            }

            return entry;
        }

        [OnExitingPlayMode]
        private static void ResetOnPlayModeTransition()
        {
            ClearAll();
        }

        [OnCodeUnloading]
        private static void CleanupOnCodeUnloading()
        {
            ClearAll();
            if (_hooksRegistered)
            {
                Application.quitting -= ClearAll;
                _hooksRegistered = false;
            }
        }

        private static void EnsureLifecycleHooks()
        {
            if (_hooksRegistered)
            {
                return;
            }

            _hooksRegistered = true;
            Application.quitting += ClearAll;
        }

        private static void Detach(LoopEntry entry)
        {
            if (_isTicking)
            {
                _needsCompaction = true;
                return;
            }

            _entries.Remove(entry);
            if (_entries.Count == 0 && _isInstalled)
            {
                UninstallLoop();
            }
        }

        private static void ClearAll()
        {
            for (var i = 0; i < _entries.Count; i++)
            {
                _entries[i].MarkDisposedWithoutDetach();
            }

            if (_isTicking)
            {
                _needsCompaction = true;
                return;
            }

            _entries.Clear();
            _needsCompaction = false;

            if (_isInstalled)
            {
                UninstallLoop();
            }
        }

        private static void OnPlayerLoopUpdate()
        {
            var rawDelta = UnityEngine.Time.unscaledDeltaTime;
            if (float.IsNaN(rawDelta) || rawDelta < MinDeltaTime)
            {
                rawDelta = MinDeltaTime;
            }

            _isTicking = true;
            try
            {
                var count = _entries.Count;
                for (var i = 0; i < count; i++)
                {
                    var entry = _entries[i];
                    if (entry.IsDisposed)
                    {
                        continue;
                    }

                    try
                    {
                        entry.Tick(rawDelta);
                    }
                    catch (Exception ex)
                    {
                        UnityEngine.Debug.LogException(ex);
                    }
                }
            }
            finally
            {
                _isTicking = false;
                if (_needsCompaction)
                {
                    _needsCompaction = false;
                    for (var i = _entries.Count - 1; i >= 0; i--)
                    {
                        if (_entries[i].IsDisposed)
                        {
                            _entries.RemoveAt(i);
                        }
                    }

                    if (_entries.Count == 0 && _isInstalled)
                    {
                        UninstallLoop();
                    }
                }
            }
        }

        private static bool IsInstalledInCurrentPlayerLoop()
        {
            var loop = PlayerLoop.GetCurrentPlayerLoop();
            var subSystems = loop.subSystemList;
            if (subSystems is null)
            {
                return false;
            }

            for (var i = 0; i < subSystems.Length; i++)
            {
                if (subSystems[i].type == typeof(Update))
                {
                    var updateSubSystems = subSystems[i].subSystemList;
                    if (updateSubSystems is null)
                    {
                        return false;
                    }

                    for (var j = 0; j < updateSubSystems.Length; j++)
                    {
                        if (updateSubSystems[j].type == typeof(TimePlayerLoopUpdate))
                        {
                            return true;
                        }
                    }

                    return false;
                }
            }

            return false;
        }

        private static void InstallLoop()
        {
            var loop = PlayerLoop.GetCurrentPlayerLoop();
            if (!InsertAtUpdateHead(ref loop))
            {
                throw new InvalidOperationException(
                    "Failed to insert TimePlayerLoopUpdate because Unity Update PlayerLoopSystem was not found."
                );
            }

            PlayerLoop.SetPlayerLoop(loop);
            _isInstalled = true;
        }

        private static void UninstallLoop()
        {
            var loop = PlayerLoop.GetCurrentPlayerLoop();
            if (RemoveFromUpdate(ref loop))
            {
                PlayerLoop.SetPlayerLoop(loop);
            }

            _isInstalled = false;
        }

        private static bool InsertAtUpdateHead(ref PlayerLoopSystem root)
        {
            var subSystems = root.subSystemList;
            if (subSystems is null)
            {
                return false;
            }

            for (var i = 0; i < subSystems.Length; i++)
            {
                if (subSystems[i].type == typeof(Update))
                {
                    var updateSubSystems = subSystems[i].subSystemList ?? Array.Empty<PlayerLoopSystem>();
                    for (var j = 0; j < updateSubSystems.Length; j++)
                    {
                        if (updateSubSystems[j].type == typeof(TimePlayerLoopUpdate))
                        {
                            return true;
                        }
                    }

                    var next = new PlayerLoopSystem[updateSubSystems.Length + 1];
                    next[0] = new PlayerLoopSystem
                    {
                        type = typeof(TimePlayerLoopUpdate),
                        updateDelegate = OnPlayerLoopUpdate,
                    };
                    Array.Copy(updateSubSystems, 0, next, 1, updateSubSystems.Length);
                    subSystems[i].subSystemList = next;
                    root.subSystemList = subSystems;
                    return true;
                }
            }

            return false;
        }

        private static bool RemoveFromUpdate(ref PlayerLoopSystem root)
        {
            var subSystems = root.subSystemList;
            if (subSystems is null)
            {
                return false;
            }

            for (var i = 0; i < subSystems.Length; i++)
            {
                if (subSystems[i].type == typeof(Update))
                {
                    var updateSubSystems = subSystems[i].subSystemList;
                    if (updateSubSystems is null || updateSubSystems.Length == 0)
                    {
                        return false;
                    }

                    var removeCount = 0;
                    for (var j = 0; j < updateSubSystems.Length; j++)
                    {
                        if (updateSubSystems[j].type == typeof(TimePlayerLoopUpdate))
                        {
                            removeCount++;
                        }
                    }

                    if (removeCount == 0)
                    {
                        return false;
                    }

                    var next = new PlayerLoopSystem[updateSubSystems.Length - removeCount];
                    var dst = 0;
                    for (var j = 0; j < updateSubSystems.Length; j++)
                    {
                        if (updateSubSystems[j].type != typeof(TimePlayerLoopUpdate))
                        {
                            next[dst++] = updateSubSystems[j];
                        }
                    }

                    subSystems[i].subSystemList = next;
                    root.subSystemList = subSystems;
                    return true;
                }
            }

            return false;
        }

        private struct TimePlayerLoopUpdate { }

        private abstract class LoopEntry : IDisposable
        {
            private int _disposed;

            public bool IsDisposed => Volatile.Read(ref _disposed) != 0;

            public abstract bool MatchesTarget(object target);

            public abstract void Tick(float unscaledDeltaTime);

            protected abstract void ClearTarget();

            public void Dispose()
            {
                if (Interlocked.Exchange(ref _disposed, 1) != 0)
                {
                    return;
                }

                ClearTarget();
                Detach(this);
            }

            public void MarkDisposedWithoutDetach()
            {
                Interlocked.Exchange(ref _disposed, 1);
                ClearTarget();
            }
        }

        private sealed class LoopEntry<TChannels> : LoopEntry
            where TChannels : class, ITimeChannelSet, new()
        {
            private Time<TChannels>? _time;
            private readonly float _maxDeltaTime;

            public LoopEntry(Time<TChannels> time, float maxDeltaTime)
            {
                _time = time;
                _maxDeltaTime = maxDeltaTime;
            }

            public override bool MatchesTarget(object target)
            {
                return ReferenceEquals(_time, target);
            }

            public override void Tick(float unscaledDeltaTime)
            {
                var time = _time;
                if (time is null)
                {
                    return;
                }

                float delta;
                if (float.IsPositiveInfinity(unscaledDeltaTime))
                {
                    delta = float.IsPositiveInfinity(_maxDeltaTime) ? MinDeltaTime : _maxDeltaTime;
                }
                else
                {
                    delta = unscaledDeltaTime > _maxDeltaTime ? _maxDeltaTime : unscaledDeltaTime;
                }

                time.Tick(delta);
            }

            protected override void ClearTarget()
            {
                _time = null;
            }
        }
    }
}
