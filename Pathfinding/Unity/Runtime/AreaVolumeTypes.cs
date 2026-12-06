using System;
using Unity.Mathematics;
using UnityEngine;

namespace UnityKits.Pathfinding
{
    public enum AreaVolumeMode : byte
    {
        StaticBake = 0,
        DynamicRuntime = 1,
    }

    public readonly struct AreaVolumeHandle : IEquatable<AreaVolumeHandle>
    {
        public static AreaVolumeHandle Invalid => default;

        internal readonly int _index;
        internal readonly uint _generation;

        internal AreaVolumeHandle(int index, uint generation)
        {
            _index = index;
            _generation = generation;
        }

        public bool IsValid => _generation != 0;

        public bool Equals(AreaVolumeHandle other) => _index == other._index && _generation == other._generation;

        public override bool Equals(object obj) => obj is AreaVolumeHandle other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(_index, _generation);

        public static bool operator ==(AreaVolumeHandle left, AreaVolumeHandle right) => left.Equals(right);

        public static bool operator !=(AreaVolumeHandle left, AreaVolumeHandle right) => !left.Equals(right);
    }

    public readonly struct AreaVolumeDescriptor : IEquatable<AreaVolumeDescriptor>
    {
        public readonly ObstacleShape Shape;
        public readonly float3 Center;
        public readonly quaternion Rotation;
        public readonly float3 HalfExtents;
        public readonly float Radius;
        public readonly float Height;
        public readonly byte AreaId;
        public readonly int Priority;

        public AreaVolumeDescriptor(ObstacleShape shape, float3 center, quaternion rotation, float3 halfExtents, float radius, float height, byte areaId, int priority = 0)
        {
            Shape = shape;
            Center = center;
            Rotation = math.lengthsq(rotation.value) > 1e-6f ? math.normalize(rotation) : quaternion.identity;
            HalfExtents = math.max(float3.zero, halfExtents);
            Radius = math.max(0f, radius);
            Height = math.max(0f, height);
            AreaId = areaId;
            Priority = priority;
        }

        public static AreaVolumeDescriptor CreateBox(float3 center, float3 halfExtents, byte areaId, int priority = 0, quaternion rotation = default) => new(ObstacleShape.Box, center, math.lengthsq(rotation.value) > 1e-6f ? rotation : quaternion.identity, halfExtents, 0f, 0f, areaId, priority);

        public static AreaVolumeDescriptor CreateSphere(float3 center, float radius, byte areaId, int priority = 0) => new(ObstacleShape.Sphere, center, quaternion.identity, float3.zero, radius, 0f, areaId, priority);

        public static AreaVolumeDescriptor CreateCapsule(float3 center, float radius, float height, byte areaId, int priority = 0, quaternion rotation = default) => new(ObstacleShape.Capsule, center, math.lengthsq(rotation.value) > 1e-6f ? rotation : quaternion.identity, float3.zero, radius, height, areaId, priority);

        public Bounds ComputeWorldBounds()
        {
            switch (Shape)
            {
                case ObstacleShape.Sphere:
                    return new Bounds(Center, new Vector3(Radius * 2f, Radius * 2f, Radius * 2f));
                case ObstacleShape.Capsule:
                {
                    var halfSeg = math.max(0f, Height * 0.5f - Radius);
                    var up = math.mul(Rotation, new float3(0f, halfSeg, 0f));
                    var ext = math.abs(up) + new float3(Radius);
                    return new Bounds(Center, ext * 2f);
                }
                default:
                {
                    var m = new float3x3(Rotation);
                    var ext = math.abs(m.c0) * HalfExtents.x + math.abs(m.c1) * HalfExtents.y + math.abs(m.c2) * HalfExtents.z;
                    return new Bounds(Center, ext * 2f);
                }
            }
        }

        public bool ContainsPoint(float3 worldPoint)
        {
            var local = math.mul(math.inverse(Rotation), worldPoint - Center);
            switch (Shape)
            {
                case ObstacleShape.Sphere:
                    return math.lengthsq(local) <= Radius * Radius;
                case ObstacleShape.Capsule:
                {
                    var halfSeg = math.max(0f, Height * 0.5f - Radius);
                    var clampedY = math.clamp(local.y, -halfSeg, halfSeg);
                    var diff = local - new float3(0f, clampedY, 0f);
                    return math.lengthsq(diff) <= Radius * Radius;
                }
                default:
                    return math.all(math.abs(local) <= HalfExtents);
            }
        }

        public bool Equals(AreaVolumeDescriptor other) => Shape == other.Shape && Center.Equals(other.Center) && Rotation.Equals(other.Rotation) && HalfExtents.Equals(other.HalfExtents) && Radius.Equals(other.Radius) && Height.Equals(other.Height) && AreaId == other.AreaId && Priority == other.Priority;

        public override bool Equals(object obj) => obj is AreaVolumeDescriptor other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Shape, Center, Rotation, HalfExtents, Radius, Height, AreaId, Priority);

        public static bool operator ==(AreaVolumeDescriptor left, AreaVolumeDescriptor right) => left.Equals(right);

        public static bool operator !=(AreaVolumeDescriptor left, AreaVolumeDescriptor right) => !left.Equals(right);
    }
}
