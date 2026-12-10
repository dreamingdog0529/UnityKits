using System;
using System.Collections.Generic;
using System.Threading;
using Godot;

namespace UnityKits.Pathfinding.Godot
{
    /// <summary>
    /// <see cref="IPathfindingWorld"/> に対する Godot 座標クエリ補助および <see cref="Node"/> 階層接続拡張メソッド群。
    /// </summary>
    public static class PathfindingWorldGodotExtensions
    {
        private const string DriverNodeName = "UnityKits_PathfindingDriver";

        private static readonly object _attachedLock = new();
        private static readonly HashSet<IPathfindingWorld> _attachedWorlds = new(ReferenceEqualityComparer.Instance);

        /// <summary>Godot 座標で既定の地面プロファイルによる経路クエリを開始する。</summary>
        public static PathQueryBuilder Query(this IPathfindingWorld world, Vector3 start, Vector3 goal)
        {
            ArgumentNullException.ThrowIfNull(world);
            return world.Query(start.ToNavVec3(), goal.ToNavVec3());
        }

        /// <summary>Godot 座標と指定プロファイルで経路クエリを開始する。</summary>
        public static PathQueryBuilder Query(
            this IPathfindingWorld world,
            Vector3 start,
            Vector3 goal,
            in AgentProfile profile
        )
        {
            ArgumentNullException.ThrowIfNull(world);
            return world.Query(start.ToNavVec3(), goal.ToNavVec3(), in profile);
        }

        /// <summary><see cref="Aabb"/> で指定した領域をダーティとしてマークする。</summary>
        public static void MarkRegionDirty(this IPathfindingWorld world, Aabb worldBounds)
        {
            ArgumentNullException.ThrowIfNull(world);
            world.MarkRegionDirty(worldBounds.ToNavBounds());
        }

        /// <summary>
        /// 指定したホスト <see cref="Node"/> の子として <see cref="GodotPathfindingHostNode"/> を生成・接続し、
        /// 破棄時に駆動を停止するハンドルを返す。
        /// </summary>
        public static IDisposable AttachToNode(
            this IPathfindingWorld world,
            Node host,
            float maxDeltaTime = GodotPathfindingHostNode.DefaultMaxDeltaTime,
            int processPriority = 0,
            Node.ProcessModeEnum processMode = Node.ProcessModeEnum.Inherit,
            bool disposeWorldOnDetach = false
        )
        {
            ArgumentNullException.ThrowIfNull(world);
            ArgumentNullException.ThrowIfNull(host);
            ObjectDisposedException.ThrowIf(!GodotObject.IsInstanceValid(host) || host.IsQueuedForDeletion(), host);
            ObjectDisposedException.ThrowIf(world is GodotPathfindingWorld { IsDisposed: true }, world);

            GodotPathfindingHostNode.ValidateMaxDeltaTime(maxDeltaTime, nameof(maxDeltaTime));

            lock (_attachedLock)
            {
                if (!_attachedWorlds.Add(world))
                {
                    throw new InvalidOperationException(
                        "This IPathfindingWorld instance is already attached to a Node."
                    );
                }
            }

            GodotPathfindingHostNode? driver = null;
            HostedPathfindingHandle? handle = null;

            try
            {
                driver = new GodotPathfindingHostNode
                {
                    Name = DriverNodeName,
                    MaxDeltaTime = maxDeltaTime,
                    ProcessPriority = processPriority,
                    ProcessMode = processMode,
                };
                driver.Attach(world, disposeWorldOnPredelete: disposeWorldOnDetach);
                handle = new HostedPathfindingHandle(world, driver, disposeWorldOnDetach);
                host.AddChild(driver);

                if (!ReferenceEquals(driver.GetParent(), host))
                {
                    throw new InvalidOperationException(
                        "Failed to attach GodotPathfindingHostNode as a child of the specified host Node."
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
                    ReleaseWorldRegistration(world);
                    driver?.Detach();
                }

                if (driver is not null && GodotObject.IsInstanceValid(driver))
                {
                    driver.GetParent()?.RemoveChild(driver);
                    driver.QueueFree();
                }

                throw;
            }
        }

        private static void ReleaseWorldRegistration(IPathfindingWorld world)
        {
            lock (_attachedLock)
            {
                _attachedWorlds.Remove(world);
            }
        }

        private sealed class HostedPathfindingHandle : IDisposable
        {
            private readonly IPathfindingWorld _world;
            private readonly GodotPathfindingHostNode _driver;
            private readonly bool _disposeWorldOnDetach;
            private readonly Action _predeleteHandler;
            private readonly Action _worldDisposedHandler;
            private readonly Action _detachedHandler;
            private int _detached;
            private int _worldDisposed;

            public HostedPathfindingHandle(
                IPathfindingWorld world,
                GodotPathfindingHostNode driver,
                bool disposeWorldOnDetach
            )
            {
                _world = world;
                _driver = driver;
                _disposeWorldOnDetach = disposeWorldOnDetach;
                _predeleteHandler = OnDriverPredeleting;
                _worldDisposedHandler = OnWorldDisposed;
                _detachedHandler = OnDriverDetached;
                _driver.Predeleting += _predeleteHandler;
                _driver.WorldDisposed += _worldDisposedHandler;
                _driver.Detached += _detachedHandler;
            }

            public void Dispose() => DisposeCore(fromPredelete: false, disposeWorld: _disposeWorldOnDetach);

            internal void DetachWithoutQueueFree()
            {
                if (Interlocked.Exchange(ref _detached, 1) != 0)
                {
                    return;
                }

                UnsubscribeEvents();
                _driver.Detach();
                ReleaseWorldRegistration(_world);
            }

            private void OnDriverPredeleting()
            {
                if (_disposeWorldOnDetach)
                {
                    Interlocked.Exchange(ref _worldDisposed, 1);
                }

                DisposeCore(fromPredelete: true, disposeWorld: false);
            }

            private void OnWorldDisposed()
            {
                Interlocked.Exchange(ref _worldDisposed, 1);
                DisposeCore(fromPredelete: false, disposeWorld: false);
            }

            private void OnDriverDetached() => DisposeCore(fromPredelete: false, disposeWorld: false);

            private void DisposeCore(bool fromPredelete, bool disposeWorld)
            {
                var firstDetach = Interlocked.Exchange(ref _detached, 1) == 0;
                var shouldDisposeWorld =
                    !fromPredelete && disposeWorld && Interlocked.Exchange(ref _worldDisposed, 1) == 0;

                if (!firstDetach && !shouldDisposeWorld)
                {
                    return;
                }

                if (firstDetach)
                {
                    UnsubscribeEvents();
                    if (!fromPredelete)
                    {
                        _driver.Detach();
                    }

                    ReleaseWorldRegistration(_world);
                }

                try
                {
                    if (shouldDisposeWorld)
                    {
                        _world.Dispose();
                    }
                }
                finally
                {
                    if (
                        firstDetach
                        && !fromPredelete
                        && GodotObject.IsInstanceValid(_driver)
                        && !_driver.IsQueuedForDeletion()
                    )
                    {
                        _driver.GetParent()?.RemoveChild(_driver);
                        _driver.QueueFree();
                    }
                }
            }

            private void UnsubscribeEvents()
            {
                _driver.Predeleting -= _predeleteHandler;
                _driver.WorldDisposed -= _worldDisposedHandler;
                _driver.Detached -= _detachedHandler;
            }
        }
    }
}
