using System;
using System.Collections.Generic;
using System.Threading;
using Godot;

namespace UnityKits.Tween
{
    /// <summary>
    /// <see cref="TweenRunner"/> を Godot の <see cref="Node"/> 階層へ接続するための拡張メソッド群。
    /// </summary>
    public static class TweenRunnerGodotExtensions
    {
        private static readonly object _attachedLock = new object();
        private static readonly HashSet<TweenRunner> _attachedRunners = new HashSet<TweenRunner>(
            ReferenceEqualityComparer.Instance
        );

        /// <summary>
        /// 指定したホスト <see cref="Node"/> の子として <see cref="GodotTweenDriverNode"/> を生成・接続し、
        /// 破棄時に駆動を停止するハンドルを返す。
        /// </summary>
        /// <param name="runner">駆動対象の <see cref="TweenRunner"/>。</param>
        /// <param name="host">ドライバノードをぶら下げる親 <see cref="Node"/>。</param>
        /// <param name="maxDeltaTime">1 フレームあたりに許容する経過時間の上限（秒）。</param>
        /// <param name="processPriority">生成するドライバノードの <see cref="Node.ProcessPriority"/>。</param>
        /// <param name="processMode">生成するドライバノードの <see cref="Node.ProcessMode"/>。</param>
        /// <returns>呼び出し側またはノード破棄時に接続を解除する <see cref="IDisposable"/>。</returns>
        public static IDisposable AttachToNode(
            this TweenRunner runner,
            Node host,
            float maxDeltaTime = GodotTweenDriverNode.DefaultMaxDeltaTime,
            int processPriority = 0,
            Node.ProcessModeEnum processMode = Node.ProcessModeEnum.Inherit
        )
        {
            ArgumentNullException.ThrowIfNull(runner);
            ArgumentNullException.ThrowIfNull(host);
            ObjectDisposedException.ThrowIf(!GodotObject.IsInstanceValid(host) || host.IsQueuedForDeletion(), host);
            ObjectDisposedException.ThrowIf(runner.IsDisposed, runner);

            lock (_attachedLock)
            {
                if (!_attachedRunners.Add(runner))
                {
                    throw new InvalidOperationException("This TweenRunner instance is already attached to a Node.");
                }
            }

            GodotTweenDriverNode? driver = null;
            HostedTweenDriverHandle? handle = null;

            try
            {
                driver = new GodotTweenDriverNode
                {
                    Name = "UnityKits_TweenDriver",
                    MaxDeltaTime = maxDeltaTime,
                    ProcessPriority = processPriority,
                    ProcessMode = processMode,
                };
                driver.Attach(runner);
                handle = new HostedTweenDriverHandle(runner, driver);
                host.AddChild(driver);

                if (!ReferenceEquals(driver.GetParent(), host))
                {
                    throw new InvalidOperationException(
                        "Failed to attach GodotTweenDriverNode as a child of the specified host Node."
                    );
                }

                return handle;
            }
            catch
            {
                if (handle is not null)
                {
                    handle.DetachWithoutQueueFree();
                }
                else
                {
                    lock (_attachedLock)
                    {
                        _attachedRunners.Remove(runner);
                    }

                    driver?.Detach();
                }

                if (driver is not null && GodotObject.IsInstanceValid(driver))
                {
                    driver.GetParent()?.RemoveChild(driver);
                    driver.Free();
                }

                throw;
            }
        }

        private static void ReleaseRunnerRegistration(TweenRunner runner)
        {
            lock (_attachedLock)
            {
                _attachedRunners.Remove(runner);
            }
        }

        private sealed class HostedTweenDriverHandle : IDisposable
        {
            private readonly TweenRunner _runner;
            private readonly GodotTweenDriverNode _driver;
            private readonly Action _predeleteHandler;
            private readonly Action _runnerDisposedHandler;
            private int _disposed;

            public HostedTweenDriverHandle(TweenRunner runner, GodotTweenDriverNode driver)
            {
                _runner = runner;
                _driver = driver;
                _predeleteHandler = OnDriverPredeleting;
                _runnerDisposedHandler = OnRunnerDisposed;
                _driver.Predeleting += _predeleteHandler;
                _driver.RunnerDisposed += _runnerDisposedHandler;
            }

            public void Dispose()
            {
                DisposeCore(fromPredelete: false);
            }

            internal void DetachWithoutQueueFree()
            {
                if (Interlocked.Exchange(ref _disposed, 1) != 0)
                {
                    return;
                }

                _driver.Predeleting -= _predeleteHandler;
                _driver.RunnerDisposed -= _runnerDisposedHandler;
                _driver.Detach();
                ReleaseRunnerRegistration(_runner);
            }

            private void OnDriverPredeleting()
            {
                DisposeCore(fromPredelete: true);
            }

            private void OnRunnerDisposed()
            {
                DisposeCore(fromPredelete: false);
            }

            private void DisposeCore(bool fromPredelete)
            {
                if (Interlocked.Exchange(ref _disposed, 1) != 0)
                {
                    return;
                }

                _driver.Predeleting -= _predeleteHandler;
                _driver.RunnerDisposed -= _runnerDisposedHandler;
                _driver.Detach();
                ReleaseRunnerRegistration(_runner);

                if (!fromPredelete && GodotObject.IsInstanceValid(_driver) && !_driver.IsQueuedForDeletion())
                {
                    _driver.GetParent()?.RemoveChild(_driver);
                    _driver.QueueFree();
                }
            }
        }
    }
}
