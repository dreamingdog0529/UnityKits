using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.LowLevel;
using UnityEngine.PlayerLoop;

namespace UnityKits.Time
{
    // MonoBehaviour ドライバではなく PlayerLoop の Update 先頭へ差し込む。隠し GameObject や DefaultExecutionOrder に依存せず、すべての MonoBehaviour.Update より前に全チャネルを更新するため。
    internal static class TimePlayerLoopDriver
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

            var entry = new LoopEntry<TChannels>(time, maxDeltaTime);
            _entries.Add(entry);

            if (!_isInstalled)
            {
                InstallLoop();
            }

            return entry;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetOnSubsystemRegistration()
        {
            ClearAll();
            _hooksRegistered = false;
        }

        private static void EnsureLifecycleHooks()
        {
            if (_hooksRegistered)
            {
                return;
            }

            _hooksRegistered = true;
            Application.quitting += ClearAll;
#if UNITY_EDITOR
            UnityEditor.EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
#endif
        }

#if UNITY_EDITOR
        private static void OnPlayModeStateChanged(UnityEditor.PlayModeStateChange state)
        {
            if (state == UnityEditor.PlayModeStateChange.ExitingPlayMode)
            {
                ClearAll();
            }
        }
#endif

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
            if (rawDelta < MinDeltaTime)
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
                    if (!entry.IsDisposed)
                    {
                        entry.Tick(rawDelta);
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

        private static void InstallLoop()
        {
            var loop = PlayerLoop.GetCurrentPlayerLoop();
            if (InsertAtUpdateHead(ref loop))
            {
                PlayerLoop.SetPlayerLoop(loop);
                _isInstalled = true;
            }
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
            private bool _disposed;

            public bool IsDisposed => _disposed;

            public abstract void Tick(float unscaledDeltaTime);

            public void Dispose()
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                Detach(this);
            }

            public void MarkDisposedWithoutDetach()
            {
                _disposed = true;
            }
        }

        private sealed class LoopEntry<TChannels> : LoopEntry
            where TChannels : class, ITimeChannelSet, new()
        {
            private readonly Time<TChannels> _time;
            private readonly float _maxDeltaTime;

            public LoopEntry(Time<TChannels> time, float maxDeltaTime)
            {
                _time = time;
                _maxDeltaTime = maxDeltaTime;
            }

            public override void Tick(float unscaledDeltaTime)
            {
                var delta = unscaledDeltaTime > _maxDeltaTime ? _maxDeltaTime : unscaledDeltaTime;
                _time.Tick(delta);
            }
        }
    }
}
