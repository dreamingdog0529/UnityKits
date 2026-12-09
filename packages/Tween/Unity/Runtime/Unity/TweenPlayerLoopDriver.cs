using System;
using System.Collections.Generic;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.LowLevel;
using UnityEngine.PlayerLoop;

namespace UnityKits.Tween
{
    internal static partial class TweenPlayerLoopDriver
    {
        private static readonly List<TweenRunner> _extraRunners = new List<TweenRunner>(4);
        private static bool _isInstalled;
        private static bool _hooksRegistered;
        private static bool _defaultRegistered;

        internal static void EnsureDefaultRegistered()
        {
            EnsureLifecycleHooks();
            _defaultRegistered = true;
            if (!_isInstalled)
            {
                InstallLoop();
            }
        }

        internal static void AttachRunner(TweenRunner runner)
        {
            if (runner is null)
            {
                return;
            }

            EnsureLifecycleHooks();
            if (!_extraRunners.Contains(runner))
            {
                _extraRunners.Add(runner);
            }

            if (!_isInstalled)
            {
                InstallLoop();
            }
        }

        internal static void DetachRunner(TweenRunner runner)
        {
            _extraRunners.Remove(runner);
            if (!_defaultRegistered && _extraRunners.Count == 0 && _isInstalled)
            {
                UninstallLoop();
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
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

        private static void ClearAll()
        {
            _defaultRegistered = false;
            for (var i = _extraRunners.Count - 1; i >= 0; i--)
            {
                var runner = _extraRunners[i];
                if (!runner.IsDisposed)
                {
                    runner.ClearWithoutCallbacks();
                }
            }

            _extraRunners.Clear();
            TweenRunner.ResetDefaultStaticState();

            if (_isInstalled)
            {
                UninstallLoop();
            }
        }

        private static void OnUpdate()
        {
            var dt = UnityEngine.Time.deltaTime;
            var unscaledDt = UnityEngine.Time.unscaledDeltaTime;
            TickAll(dt, unscaledDt, TweenUpdateTiming.Update);
        }

        private static void OnLateUpdate()
        {
            var dt = UnityEngine.Time.deltaTime;
            var unscaledDt = UnityEngine.Time.unscaledDeltaTime;
            TickAll(dt, unscaledDt, TweenUpdateTiming.LateUpdate);
        }

        private static void OnFixedUpdate()
        {
            var dt = UnityEngine.Time.fixedDeltaTime;
            var unscaledDt = UnityEngine.Time.fixedUnscaledDeltaTime;
            TickAll(dt, unscaledDt, TweenUpdateTiming.FixedUpdate);
        }

        private static void TickAll(float deltaTime, float unscaledDeltaTime, TweenUpdateTiming timing)
        {
            if (_defaultRegistered && TweenRunner.TryGetDefault(out var defaultRunner))
            {
                defaultRunner.Tick(deltaTime, unscaledDeltaTime, timing);
            }

            for (var i = _extraRunners.Count - 1; i >= 0; i--)
            {
                if (i >= _extraRunners.Count)
                {
                    continue;
                }

                var runner = _extraRunners[i];
                if (runner.IsDisposed)
                {
                    _extraRunners.RemoveAt(i);
                    continue;
                }

                runner.Tick(deltaTime, unscaledDeltaTime, timing);
            }
        }

        private static void InstallLoop()
        {
            var loop = PlayerLoop.GetCurrentPlayerLoop();
            var changed = false;
            changed |= InsertAfter(
                ref loop,
                typeof(Update),
                typeof(Update.ScriptRunBehaviourUpdate),
                typeof(TweenPlayerLoopUpdate),
                OnUpdate
            );
            changed |= InsertAfter(
                ref loop,
                typeof(PreLateUpdate),
                typeof(PreLateUpdate.ScriptRunBehaviourLateUpdate),
                typeof(TweenPlayerLoopLateUpdate),
                OnLateUpdate
            );
            changed |= InsertAfter(
                ref loop,
                typeof(FixedUpdate),
                typeof(FixedUpdate.ScriptRunBehaviourFixedUpdate),
                typeof(TweenPlayerLoopFixedUpdate),
                OnFixedUpdate
            );

            if (changed)
            {
                PlayerLoop.SetPlayerLoop(loop);
                _isInstalled = true;
            }
        }

        private static void UninstallLoop()
        {
            var loop = PlayerLoop.GetCurrentPlayerLoop();
            var changed = false;
            changed |= RemoveFrom(ref loop, typeof(Update), typeof(TweenPlayerLoopUpdate));
            changed |= RemoveFrom(ref loop, typeof(PreLateUpdate), typeof(TweenPlayerLoopLateUpdate));
            changed |= RemoveFrom(ref loop, typeof(FixedUpdate), typeof(TweenPlayerLoopFixedUpdate));

            if (changed)
            {
                PlayerLoop.SetPlayerLoop(loop);
            }

            _isInstalled = false;
        }

        private static bool InsertAfter(
            ref PlayerLoopSystem root,
            Type groupType,
            Type anchorType,
            Type markerType,
            PlayerLoopSystem.UpdateFunction callback
        )
        {
            var subSystems = root.subSystemList;
            if (subSystems is null)
            {
                return false;
            }

            for (var i = 0; i < subSystems.Length; i++)
            {
                if (subSystems[i].type != groupType)
                {
                    continue;
                }

                var list = subSystems[i].subSystemList ?? Array.Empty<PlayerLoopSystem>();
                var insertIndex = list.Length;
                for (var j = 0; j < list.Length; j++)
                {
                    if (list[j].type == markerType)
                    {
                        return true;
                    }

                    if (list[j].type == anchorType)
                    {
                        insertIndex = j + 1;
                    }
                }

                var next = new PlayerLoopSystem[list.Length + 1];
                Array.Copy(list, 0, next, 0, insertIndex);
                next[insertIndex] = new PlayerLoopSystem { type = markerType, updateDelegate = callback };
                Array.Copy(list, insertIndex, next, insertIndex + 1, list.Length - insertIndex);

                subSystems[i].subSystemList = next;
                root.subSystemList = subSystems;
                return true;
            }

            return false;
        }

        private static bool RemoveFrom(ref PlayerLoopSystem root, Type groupType, Type markerType)
        {
            var subSystems = root.subSystemList;
            if (subSystems is null)
            {
                return false;
            }

            for (var i = 0; i < subSystems.Length; i++)
            {
                if (subSystems[i].type != groupType)
                {
                    continue;
                }

                var list = subSystems[i].subSystemList;
                if (list is null || list.Length == 0)
                {
                    return false;
                }

                var removeCount = 0;
                for (var j = 0; j < list.Length; j++)
                {
                    if (list[j].type == markerType)
                    {
                        removeCount++;
                    }
                }

                if (removeCount == 0)
                {
                    return false;
                }

                var next = new PlayerLoopSystem[list.Length - removeCount];
                var dst = 0;
                for (var j = 0; j < list.Length; j++)
                {
                    if (list[j].type != markerType)
                    {
                        next[dst++] = list[j];
                    }
                }

                subSystems[i].subSystemList = next;
                root.subSystemList = subSystems;
                return true;
            }

            return false;
        }

        private struct TweenPlayerLoopUpdate { }

        private struct TweenPlayerLoopLateUpdate { }

        private struct TweenPlayerLoopFixedUpdate { }
    }
}
