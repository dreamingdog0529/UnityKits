using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Box3D;
using Box3D.Hybrid;
using Unity.Mathematics;
using UnityEngine;
using UnityKits.Movement.Physics;
using UnityPhysics = UnityEngine.Physics;

namespace UnityKits.Movement.Box3D
{
    internal sealed class Box3DMovementBackend : IMovementBackend
    {
        private const int HitBufferSize = 16;
        private const int OverlapBufferSize = 8;
        private const int PlaneBufferSize = 16;
        private const int SurfacePruneThreshold = 64;
        private const int LayerCount = 32;

        // これより短い法線は方向として扱わない。開始時点で重なっている形状への掃引は、法線がゼロのヒットを返すことがあるため
        private const float MinNormalLengthSquared = 0.5f;

        private readonly World _world;
        private readonly MovementBackendContext _context;
        private readonly Transform _transform;
        private readonly Dictionary<ShapeId, Box3DSurface> _surfaces = new Dictionary<ShapeId, Box3DSurface>();
        private readonly List<ShapeId> _staleKeys = new List<ShapeId>();

        private readonly RayHit[] _rayHits = new RayHit[HitBufferSize];
        private readonly ShapeId[] _overlapIds = new ShapeId[OverlapBufferSize];
        private readonly CollisionPlane[] _planes = new CollisionPlane[PlaneBufferSize];
        private readonly MoverHit[] _moverHits = new MoverHit[PlaneBufferSize];
        private readonly IMovementSurface[] _planeSurfaces = new IMovementSurface[PlaneBufferSize];
        private readonly float3[] _proxyPoints = new float3[2];

        private Body _presenceBody;
        private Shape _presenceShape;
        private GCHandle _presenceMotorHandle;
        private ShapeId _presenceShapeId;
        private float _presenceRadius;
        private float _presenceHeight;
        private bool _presenceAttached;

        public Box3DMovementBackend(World world, MovementBackendContext context)
        {
            _world = world;
            _context = context;
            _transform = context.GameObject != null ? context.GameObject.transform : null;
        }

        internal QueryFilter CreateFilter(MovementQueryFilter filter)
        {
            return new QueryFilter { CategoryBits = ulong.MaxValue, MaskBits = (ulong)filter.CollisionLayers.value };
        }

        internal IMovementSurface ResolveSurface(ShapeId shapeId)
        {
            if (_surfaces.TryGetValue(shapeId, out var cached))
            {
                return cached;
            }

            if (_surfaces.Count >= SurfacePruneThreshold)
            {
                PruneDestroyedSurfaces();
            }

            Box3DSurface surface;
            var shape = new Shape { Id = shapeId };
            if (shape.IsValid && shape.UserData != IntPtr.Zero && GCHandle.FromIntPtr(shape.UserData).Target is CharacterMotor presenceMotor)
            {
                surface = new Box3DSurface(presenceMotor);
            }
            else if (Box3DWorld.TryGetShape(shapeId, out var componentShape))
            {
                surface = new Box3DSurface(componentShape);
            }
            else if (Box3DWorld.TryGetBody(shapeId, out var body))
            {
                surface = new Box3DSurface(body);
            }
            else
            {
                surface = Box3DSurface.Anonymous;
            }

            _surfaces.Add(shapeId, surface);
            return surface;
        }

        private bool IsDropped(ShapeId shapeId, IMovementSurface surface)
        {
            if (_presenceAttached && shapeId.Equals(_presenceShapeId))
            {
                return true;
            }

            var target = surface.GameObject;
            if (target != null)
            {
                if (_context.GameObject != null && target == _context.GameObject)
                {
                    return true;
                }

                if (_context.IsIgnored(target))
                {
                    return true;
                }
            }

            return false;
        }

        public void AttachPresence(Vector3 position, Quaternion rotation, float radius, float height)
        {
            if (_presenceAttached || !_world.IsValid || _context.GameObject == null)
            {
                return;
            }

            var def = BodyDef.Default;
            def.Type = BodyType.Kinematic;
            def.Position = position;
            def.Rotation = rotation;
            _presenceBody = _world.CreateBody(def);

            var layer = _context.GameObject.layer;
            var shapeDef = ShapeDef.Default;
            shapeDef.Filter.CategoryBits = 1UL << layer;
            shapeDef.Filter.MaskBits = LayerCollisionMask(layer);
            _presenceShape = _presenceBody.CreateCapsuleShape(shapeDef, PresenceCapsule(radius, height));
            _presenceShapeId = _presenceShape.Id;
            _presenceRadius = radius;
            _presenceHeight = height;
            _presenceAttached = true;
            _presenceMotorHandle = GCHandle.Alloc(_context.Motor);
            _presenceShape.UserData = GCHandle.ToIntPtr(_presenceMotorHandle);
        }

        private static ulong LayerCollisionMask(int layer)
        {
            ulong mask = 0;
            for (var other = 0; other < LayerCount; other++)
            {
                if (!UnityPhysics.GetIgnoreLayerCollision(layer, other))
                {
                    mask |= 1UL << other;
                }
            }

            return mask;
        }

        public void SyncPose(Vector3 position, Quaternion rotation, float height)
        {
            if (_transform != null)
            {
                _transform.SetPositionAndRotation(position, rotation);
            }

            if (!_presenceAttached || !_world.IsValid)
            {
                return;
            }

            _presenceBody.SetTransform(position, rotation);
            if (height != _presenceHeight)
            {
                _presenceHeight = height;
                _presenceShape.SetCapsule(PresenceCapsule(_presenceRadius, height));
            }
        }

        public void DetachPresence()
        {
            if (_presenceAttached)
            {
                _presenceAttached = false;
                if (_world.IsValid)
                {
                    if (_presenceShape.IsValid)
                    {
                        _presenceShape.Destroy();
                    }

                    if (_presenceBody.IsValid)
                    {
                        _presenceBody.Destroy();
                    }
                }

                if (_presenceMotorHandle.IsAllocated)
                {
                    _presenceMotorHandle.Free();
                }
            }

            _surfaces.Clear();
        }

        public void Dispose()
        {
            DetachPresence();
            _surfaces.Clear();
        }

        private static Capsule PresenceCapsule(float radius, float capsuleHeight)
        {
            var halfSegment = capsuleHeight * 0.5f - radius;
            return new Capsule
            {
                Center1 = new float3(0f, -halfSegment, 0f),
                Center2 = new float3(0f, halfSegment, 0f),
                Radius = radius,
            };
        }

        public int CastCapsule(Vector3 top, Vector3 bottom, float radius, Vector3 direction, float distance, MovementQueryFilter filter, Span<MovementHit> hits)
        {
            var center = (top + bottom) * 0.5f;
            var boxFilter = CreateFilter(filter);
            var written = 0;

            // 開始時点で重なっている相手は CollideMover の平面から合成して先頭に置く。掃引では距離0のヒットにならないため
            var moverCapsule = new Capsule
            {
                Center1 = bottom - center,
                Center2 = top - center,
                Radius = radius,
            };
            var planeCount = _world.CollideMover(center, moverCapsule, boxFilter, _planes, _moverHits);
            var active = 0;
            for (var i = 0; i < planeCount; i++)
            {
                var surface = ResolveSurface(_moverHits[i].ShapeId);
                if (IsDropped(_moverHits[i].ShapeId, surface))
                {
                    continue;
                }

                _planes[active] = _planes[i];
                _moverHits[active] = _moverHits[i];
                _planeSurfaces[active] = surface;
                active++;
            }

            if (active > 0 && hits.Length > 0)
            {
                // SolvePlanes の Push は静止しためり込みでは書き込まれないことがあるため、判定にも選択にも使わない。めり込みの深さは平面の Offset で表す
                var deepest = -1;
                for (var i = 0; i < active; i++)
                {
                    if (_planes[i].Plane.Offset > 0f && (deepest < 0 || _planes[i].Plane.Offset > _planes[deepest].Plane.Offset))
                    {
                        deepest = i;
                    }
                }

                if (deepest >= 0)
                {
                    hits[0] = new MovementHit(_moverHits[deepest].Point, (Vector3)_planes[deepest].Plane.Normal, 0f, _planeSurfaces[deepest]);
                    written = 1;
                }
            }

            _proxyPoints[0] = bottom - center;
            _proxyPoints[1] = top - center;
            return CastShapeSweep(center, 2, radius, direction, distance, boxFilter, hits, written);
        }

        public int CastSphere(Vector3 center, float radius, Vector3 direction, float distance, MovementQueryFilter filter, Span<MovementHit> hits)
        {
            _proxyPoints[0] = float3.zero;
            return CastShapeSweep(center, 1, radius, direction, distance, CreateFilter(filter), hits, 0);
        }

        private int CastShapeSweep(Vector3 origin, int proxyCount, float radius, Vector3 direction, float distance, QueryFilter filter, Span<MovementHit> hits, int written)
        {
            var count = _world.CastShape(origin, new ReadOnlySpan<float3>(_proxyPoints, 0, proxyCount), radius, direction * distance, filter, _rayHits);
            for (var i = 0; i < count && written < hits.Length; i++)
            {
                var surface = ResolveSurface(_rayHits[i].ShapeId);
                if (IsDropped(_rayHits[i].ShapeId, surface))
                {
                    continue;
                }

                if (math.lengthsq(_rayHits[i].Normal) < MinNormalLengthSquared)
                {
                    continue;
                }

                hits[written++] = new MovementHit(_rayHits[i].Point, (Vector3)_rayHits[i].Normal, _rayHits[i].Fraction * distance, surface);
            }

            return written;
        }

        public int CastRay(Vector3 origin, Vector3 direction, float distance, MovementQueryFilter filter, Span<MovementHit> hits)
        {
            var count = _world.CastRay(origin, direction * distance, CreateFilter(filter), _rayHits);
            var written = 0;
            for (var i = 0; i < count && written < hits.Length; i++)
            {
                var surface = ResolveSurface(_rayHits[i].ShapeId);
                if (IsDropped(_rayHits[i].ShapeId, surface))
                {
                    continue;
                }

                if (math.lengthsq(_rayHits[i].Normal) < MinNormalLengthSquared)
                {
                    continue;
                }

                hits[written++] = new MovementHit(_rayHits[i].Point, (Vector3)_rayHits[i].Normal, _rayHits[i].Fraction * distance, surface);
            }

            return written;
        }

        public int OverlapCapsule(Vector3 top, Vector3 bottom, float radius, MovementQueryFilter filter, Span<IMovementSurface> surfaces)
        {
            var center = (top + bottom) * 0.5f;
            _proxyPoints[0] = bottom - center;
            _proxyPoints[1] = top - center;
            var count = _world.OverlapShape(center, new ReadOnlySpan<float3>(_proxyPoints, 0, 2), radius, CreateFilter(filter), _overlapIds);
            var written = 0;
            for (var i = 0; i < count && written < surfaces.Length; i++)
            {
                var surface = ResolveSurface(_overlapIds[i]);
                if (IsDropped(_overlapIds[i], surface))
                {
                    continue;
                }

                surfaces[written++] = surface;
            }

            return written;
        }

        private void PruneDestroyedSurfaces()
        {
            _staleKeys.Clear();
            foreach (var key in _surfaces.Keys)
            {
                var shape = new Shape { Id = key };
                if (!shape.IsValid)
                {
                    _staleKeys.Add(key);
                }
            }

            for (var i = 0; i < _staleKeys.Count; i++)
            {
                _surfaces.Remove(_staleKeys[i]);
            }

            _staleKeys.Clear();
        }
    }
}
