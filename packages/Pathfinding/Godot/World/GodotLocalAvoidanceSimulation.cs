using System;
using System.Collections.Generic;
using System.Threading;
using Godot;

namespace UnityKits.Pathfinding.Godot
{
    /// <summary>
    /// Godot の <see cref="NavigationServer3D"/> RVO2 回避エージェントをラップする <see cref="ILocalAvoidanceSimulation"/> 実装。
    /// </summary>
    /// <remarks>
    /// 各エージェントは <see cref="NavigationServer3D.AgentSetAvoidanceCallback(Rid, Callable)"/> によりネイティブ側から
    /// コールバック参照を保持するため、使用終了時は必ず <see cref="Dispose"/> を呼び出して解放すること。
    /// <see cref="AvoidanceSettings.StaticObstacleTimeHorizon"/> は <see cref="NavigationServer3D.AgentSetTimeHorizonObstacles(Rid, float)"/>
    /// へ反映する。一方、<see cref="FocusPosition"/> / <see cref="HasFocusPosition"/> および距離 LOD・速度平滑化系設定
    /// (<see cref="AvoidanceSettings.VelocitySmoothing"/>、<see cref="AvoidanceSettings.PriorityWeightScale"/> 等) は
    /// Godot RVO2 側に対応 API がないため設定値のみ保持する。
    /// </remarks>
    public sealed class GodotLocalAvoidanceSimulation : ILocalAvoidanceSimulation
    {
        private const float MaxPriorityValue = 99f;
        private const float VelocityEpsilon = 1e-6f;
        private const float SurfaceNormalEpsilonSq = 1e-4f;

        private sealed class AgentEntry
        {
            public uint Generation;
            public Rid AgentRid;
            public AvoidanceAgentDescriptor Descriptor;
            public NavVec3 SafeVelocity;
            public bool HasServerSafeVelocity;
        }

        private readonly Rid _navigationMap;
        private readonly Dictionary<int, AgentEntry> _agents = new();
        private uint _nextGeneration = 1u;
        private int _nextIndex;
        private NavVec3 _focusPosition;
        private bool _disposed;

        /// <summary>指定したナビゲーションマップに紐づくローカル回避シミュレーションを生成する。</summary>
        public GodotLocalAvoidanceSimulation(Rid navigationMap, AvoidanceSettings? settings = null)
        {
            if (!navigationMap.IsValid)
            {
                throw new ArgumentException("Navigation map RID must be valid.", nameof(navigationMap));
            }

            _navigationMap = navigationMap;
            Settings = (settings ?? new AvoidanceSettings()).Clone();
            Settings.Validate();
        }

        /// <inheritdoc />
        public AvoidanceSettings Settings { get; }

        /// <inheritdoc />
        public int ActiveAgentCount => _agents.Count;

        /// <inheritdoc />
        public int SlotCount => _nextIndex;

        /// <inheritdoc />
        public NavVec3 FocusPosition
        {
            get => _focusPosition;
            set
            {
                _focusPosition = value;
                HasFocusPosition = true;
            }
        }

        /// <inheritdoc />
        public bool HasFocusPosition { get; set; }

        /// <inheritdoc />
        public AvoidanceAgentHandle AddAgent(in AvoidanceAgentDescriptor descriptor)
        {
            ThrowIfDisposed();

            var index = _nextIndex++;
            var generation = NextGeneration(ref _nextGeneration);
            var agentRid = NavigationServer3D.AgentCreate();
            if (!agentRid.IsValid)
            {
                throw new InvalidOperationException("Failed to create NavigationServer3D avoidance agent.");
            }

            var entry = new AgentEntry
            {
                Generation = generation,
                AgentRid = agentRid,
                Descriptor = descriptor,
                SafeVelocity = ClampVelocity(descriptor.PreferredVelocity, descriptor.MaxSpeed),
                HasServerSafeVelocity = false,
            };

            try
            {
                NavigationServer3D.AgentSetMap(agentRid, _navigationMap);
                ApplyDescriptorToServer(agentRid, in descriptor);
                NavigationServer3D.AgentSetAvoidanceCallback(
                    agentRid,
                    Callable.From<Vector3>(velocity => OnSafeVelocityComputed(index, generation, velocity))
                );
                _agents[index] = entry;
            }
            catch
            {
                ReleaseAgentRidSafe(agentRid);
                throw;
            }

            return new AvoidanceAgentHandle(index, generation);
        }

        /// <inheritdoc />
        public bool RemoveAgent(AvoidanceAgentHandle handle)
        {
            ThrowIfDisposed();

            if (!TryGetEntry(handle, out var entry))
            {
                return false;
            }

            _agents.Remove(handle._index);
            ReleaseAgentRidSafe(entry.AgentRid);
            return true;
        }

        /// <inheritdoc />
        public bool UpdateAgentState(
            AvoidanceAgentHandle handle,
            NavVec3 position,
            NavVec3 currentVelocity,
            NavVec3 preferredVelocity,
            NavVec3 surfaceNormal = default
        )
        {
            ThrowIfDisposed();

            if (!TryGetEntry(handle, out var entry))
            {
                return false;
            }

            var desc = entry.Descriptor;
            var updated = new AvoidanceAgentDescriptor(
                position,
                currentVelocity,
                preferredVelocity,
                desc.Radius,
                desc.Height,
                desc.MaxSpeed,
                desc.TimeHorizon,
                desc.NeighborDistance,
                desc.MaxNeighbors,
                desc.Priority,
                desc.LayerMask,
                desc.AreaMask,
                desc.Mode,
                surfaceNormal.LengthSquared > SurfaceNormalEpsilonSq ? surfaceNormal : desc.SurfaceNormal,
                desc.Quality
            );

            entry.Descriptor = updated;
            NavigationServer3D.AgentSetPosition(entry.AgentRid, updated.Position.ToGodotVector3());
            NavigationServer3D.AgentSetVelocity(entry.AgentRid, updated.PreferredVelocity.ToGodotVector3());
            if (!entry.HasServerSafeVelocity || updated.Quality == AvoidanceQuality.Disabled)
            {
                entry.SafeVelocity = ClampVelocity(updated.PreferredVelocity, updated.MaxSpeed);
            }

            return true;
        }

        /// <inheritdoc />
        public bool UpdateAgentDescriptor(AvoidanceAgentHandle handle, in AvoidanceAgentDescriptor descriptor)
        {
            ThrowIfDisposed();

            if (!TryGetEntry(handle, out var entry))
            {
                return false;
            }

            entry.Descriptor = descriptor;
            ApplyDescriptorToServer(entry.AgentRid, in descriptor);
            if (descriptor.Quality == AvoidanceQuality.Disabled)
            {
                entry.HasServerSafeVelocity = false;
                entry.SafeVelocity = ClampVelocity(descriptor.PreferredVelocity, descriptor.MaxSpeed);
            }
            else if (entry.HasServerSafeVelocity)
            {
                entry.SafeVelocity = ClampVelocity(entry.SafeVelocity, descriptor.MaxSpeed);
            }
            else
            {
                entry.SafeVelocity = ClampVelocity(descriptor.PreferredVelocity, descriptor.MaxSpeed);
            }

            return true;
        }

        /// <inheritdoc />
        public bool TryGetSafeVelocity(AvoidanceAgentHandle handle, out NavVec3 safeVelocity)
        {
            ThrowIfDisposed();

            if (TryGetEntry(handle, out var entry))
            {
                safeVelocity = entry.SafeVelocity;
                return true;
            }

            safeVelocity = NavVec3.Zero;
            return false;
        }

        /// <inheritdoc />
        public void Step(float deltaTime)
        {
            ThrowIfDisposed();

            if (!float.IsFinite(deltaTime) || deltaTime <= 0f || _agents.Count == 0)
            {
                return;
            }

            foreach (var entry in _agents.Values)
            {
                // NavigationServer3D の RVO2 計算は物理フレーム側で非同期発火するため、
                // コールバック未到達または回避無効時のみ最大速度クランプでフォールバックする。
                if (!entry.HasServerSafeVelocity || entry.Descriptor.Quality == AvoidanceQuality.Disabled)
                {
                    entry.SafeVelocity = ClampVelocity(entry.Descriptor.PreferredVelocity, entry.Descriptor.MaxSpeed);
                }
            }
        }

        /// <inheritdoc />
        public void Dispose()
        {
            if (Volatile.Read(ref _disposed))
            {
                return;
            }

            Volatile.Write(ref _disposed, true);
            foreach (var entry in _agents.Values)
            {
                ReleaseAgentRidSafe(entry.AgentRid);
            }

            _agents.Clear();
        }

        private void OnSafeVelocityComputed(int index, uint generation, Vector3 safeVelocity)
        {
            if (Volatile.Read(ref _disposed))
            {
                return;
            }

            if (_agents.TryGetValue(index, out var entry) && entry.Generation == generation)
            {
                if (entry.Descriptor.Quality == AvoidanceQuality.Disabled)
                {
                    return;
                }

                entry.SafeVelocity = ClampVelocity(safeVelocity.ToNavVec3(), entry.Descriptor.MaxSpeed);
                entry.HasServerSafeVelocity = true;
            }
        }

        private void ApplyDescriptorToServer(Rid agentRid, in AvoidanceAgentDescriptor descriptor)
        {
            var avoidanceEnabled = descriptor.Quality != AvoidanceQuality.Disabled;
            NavigationServer3D.AgentSetAvoidanceEnabled(agentRid, avoidanceEnabled);
            NavigationServer3D.AgentSetUse3DAvoidance(agentRid, descriptor.Mode == LocomotionMode.Air);
            NavigationServer3D.AgentSetPosition(agentRid, descriptor.Position.ToGodotVector3());
            NavigationServer3D.AgentSetVelocity(agentRid, descriptor.PreferredVelocity.ToGodotVector3());
            NavigationServer3D.AgentSetRadius(agentRid, descriptor.Radius);
            NavigationServer3D.AgentSetHeight(agentRid, descriptor.Height);
            NavigationServer3D.AgentSetMaxSpeed(agentRid, descriptor.MaxSpeed);
            NavigationServer3D.AgentSetTimeHorizonAgents(agentRid, descriptor.TimeHorizon);
            NavigationServer3D.AgentSetTimeHorizonObstacles(agentRid, Settings.StaticObstacleTimeHorizon);
            NavigationServer3D.AgentSetNeighborDistance(agentRid, descriptor.NeighborDistance);
            NavigationServer3D.AgentSetMaxNeighbors(agentRid, descriptor.MaxNeighbors);
            // UnityKits.Pathfinding の Priority は 0 が最高優先・99 が最低優先のため、
            // Godot の avoidance_priority (1.0 が最高優先・0.0 が最低優先) へ反転して変換する。
            NavigationServer3D.AgentSetAvoidancePriority(agentRid, 1f - (descriptor.Priority / MaxPriorityValue));
            NavigationServer3D.AgentSetAvoidanceLayers(agentRid, descriptor.LayerMask);
            NavigationServer3D.AgentSetAvoidanceMask(agentRid, descriptor.LayerMask);
        }

        private static void ReleaseAgentRidSafe(Rid agentRid)
        {
            if (!agentRid.IsValid)
            {
                return;
            }

            try
            {
                // 解放後に遅延コールバックが飛ばないよう先にコールバックとマップ紐付けを解除する。
                NavigationServer3D.AgentSetAvoidanceCallback(agentRid, default);
                NavigationServer3D.AgentSetMap(agentRid, default);
                NavigationServer3D.FreeRid(agentRid);
            }
            catch (Exception ex)
            {
                GD.PushError($"[UnityKits.Pathfinding.Godot] Failed to release avoidance agent RID: {ex}");
            }
        }

        private static uint NextGeneration(ref uint counter)
        {
            var next = counter++;
            if (next == 0u)
            {
                next = counter++;
            }

            return next;
        }

        private static NavVec3 ClampVelocity(NavVec3 velocity, float maxSpeed)
        {
            if (
                !float.IsFinite(maxSpeed)
                || maxSpeed <= 0f
                || !float.IsFinite(velocity.X)
                || !float.IsFinite(velocity.Y)
                || !float.IsFinite(velocity.Z)
            )
            {
                return NavVec3.Zero;
            }

            var length = velocity.Length;
            if (!float.IsFinite(length))
            {
                return NavVec3.Zero;
            }

            if (length > maxSpeed && length > VelocityEpsilon)
            {
                return velocity * (maxSpeed / length);
            }

            return velocity;
        }

        private bool TryGetEntry(AvoidanceAgentHandle handle, out AgentEntry entry)
        {
            if (
                handle.IsValid
                && _agents.TryGetValue(handle._index, out var found)
                && found.Generation == handle._generation
            )
            {
                entry = found;
                return true;
            }

            entry = null!;
            return false;
        }

        private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed), this);
    }
}
