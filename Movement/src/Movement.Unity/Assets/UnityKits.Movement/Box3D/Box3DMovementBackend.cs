using System;
using System.Collections.Generic;
using Box3D;
using Box3D.Hybrid;
using Unity.Mathematics;
using UnityEngine;

namespace UnityKits.Movement.Box3D
{
    // Box3D バックエンド。問い合わせの基本操作とプレゼンスを持ち、
    // 面の素性は GameObject を軸に解決する。
    internal sealed class Box3DMovementBackend : IMovementBackend
    {
        private const int HitBufferSize = 16;
        private const int OverlapBufferSize = 8;
        private const int PlaneBufferSize = 16;
        private const int LayerCount = 32;

        // これより短い法線は方向として扱わない。開始時点で重なっている形状への
        // 掃引は、法線がゼロのヒットを返すことがある。
        private const float MinNormalLengthSquared = 0.5f;

        private readonly World _world;
        private readonly CharacterMotor _motor;
        private readonly ISet<Collider> _ignoreSet;
        private readonly Dictionary<ShapeId, IMotorSurface> _surfaces =
            new Dictionary<ShapeId, IMotorSurface>();

        private readonly RayHit[] _rayHits = new RayHit[HitBufferSize];
        private readonly ShapeId[] _overlapIds = new ShapeId[OverlapBufferSize];
        private readonly CollisionPlane[] _planes = new CollisionPlane[PlaneBufferSize];
        private readonly MoverHit[] _moverHits = new MoverHit[PlaneBufferSize];
        private readonly IMotorSurface[] _planeSurfaces = new IMotorSurface[PlaneBufferSize];
        private readonly float3[] _proxyPoints = new float3[2];

        private Body _presenceBody;
        private Shape _presenceShape;
        private ShapeId _presenceShapeId;
        private float _presenceRadius;
        private float _presenceHeight;
        private bool _presenceAttached;

        public Box3DMovementBackend(World world, CharacterMotor motor, ISet<Collider> ignoreSet)
        {
            _world = world;
            _motor = motor;
            _ignoreSet = ignoreSet;
        }

        // 問い合わせのフィルタ。モーターが名指すレイヤーだけを対象にする。
        internal QueryFilter CreateFilter(MotorSettings settings)
        {
            return new QueryFilter
            {
                CategoryBits = ulong.MaxValue,
                MaskBits = (ulong)settings.CollisionLayers.value,
            };
        }

        // ShapeId から面を解決する。順に: プレゼンス登録 → 形状コンポーネント →
        // 剛体コンポーネント → 素性なし。
        internal IMotorSurface ResolveSurface(ShapeId shapeId)
        {
            if (_surfaces.TryGetValue(shapeId, out var cached))
            {
                return cached;
            }

            IMotorSurface surface;
            if (Box3DPresenceRegistry.TryGetMotor(shapeId, out var motor))
            {
                surface = new Box3DSurface(motor);
            }
            else if (Box3DWorld.TryGetShape(shapeId, out var shape))
            {
                surface = new Box3DSurface(shape);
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

        // 自分のプレゼンスと、無視指定された対のコライダーを結果から落とす。
        // 自分の GameObject に解決する面（自分のカプセルの鏡など）も落とす。
        // 存在はプレゼンスで足り、二重に当たると自分に引っかかるため。
        private bool IsDropped(ShapeId shapeId, IMotorSurface surface)
        {
            if (_presenceAttached && shapeId.Equals(_presenceShapeId))
            {
                return true;
            }

            if (
                surface is Box3DSurface boxSurface
                && boxSurface.ResolvedGameObject != null
                && boxSurface.ResolvedGameObject == _motor.gameObject
            )
            {
                return true;
            }

            return surface.Collider != null && _ignoreSet.Contains(surface.Collider);
        }

        public void AttachPresence(Vector3 position, float radius, float capsuleHeight)
        {
            var def = BodyDef.Default;
            def.Type = BodyType.Kinematic;
            def.Position = position;
            _presenceBody = _world.CreateBody(def);

            // プレゼンスもモーターの Unity レイヤーで登録する。鏡の部品と
            // 同じ規則（カテゴリは自レイヤー、マスクはレイヤー衝突行列）。
            var shapeDef = ShapeDef.Default;
            shapeDef.Filter.CategoryBits = 1UL << _motor.gameObject.layer;
            shapeDef.Filter.MaskBits = LayerCollisionMask(_motor.gameObject.layer);
            _presenceShape = _presenceBody.CreateCapsuleShape(
                shapeDef,
                PresenceCapsule(radius, capsuleHeight)
            );
            _presenceShapeId = _presenceShape.Id;
            _presenceRadius = radius;
            _presenceHeight = capsuleHeight;
            _presenceAttached = true;
            Box3DPresenceRegistry.Register(_presenceShapeId, _motor);
        }

        // Unity のレイヤー衝突行列から Box3D のマスクを作る。
        private static ulong LayerCollisionMask(int layer)
        {
            ulong mask = 0;
            for (var other = 0; other < LayerCount; other++)
            {
                if (!Physics.GetIgnoreLayerCollision(layer, other))
                {
                    mask |= 1UL << other;
                }
            }

            return mask;
        }

        public void UpdatePresence(Vector3 position, float capsuleHeight)
        {
            if (!_presenceAttached)
            {
                return;
            }

            _presenceBody.SetTransform(position, quaternion.identity);
            if (capsuleHeight != _presenceHeight)
            {
                _presenceHeight = capsuleHeight;
                _presenceShape.SetCapsule(PresenceCapsule(_presenceRadius, capsuleHeight));
            }
        }

        public void DetachPresence()
        {
            if (!_presenceAttached)
            {
                return;
            }

            _presenceAttached = false;
            Box3DPresenceRegistry.Unregister(_presenceShapeId);
            _presenceShape.Destroy();
            _presenceBody.Destroy();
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

        public int CastCapsule(
            Vector3 top,
            Vector3 bottom,
            float radius,
            Vector3 direction,
            float distance,
            MotorSettings settings,
            MotorHit[] hits
        )
        {
            var center = (top + bottom) * 0.5f;
            var filter = CreateFilter(settings);
            var written = 0;

            // 開始時点で重なっている相手は、掃引では距離0のヒットにならない。
            // CollideMover の平面から合成して先頭に置く。
            var moverCapsule = new Capsule
            {
                Center1 = bottom - center,
                Center2 = top - center,
                Radius = radius,
            };
            var planeCount = _world.CollideMover(center, moverCapsule, filter, _planes, _moverHits);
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
                // めり込みの深さは平面の Offset がそのまま表す（分離量は
                // dot(法線, 原点) - Offset で、原点では -Offset になる）。
                // SolvePlanes の Push は静止しためり込みでは書き込まれない
                // ことがあるため、判定にも選択にも使わない。
                var deepest = -1;
                for (var i = 0; i < active; i++)
                {
                    if (
                        _planes[i].Plane.Offset > 0f
                        && (deepest < 0 || _planes[i].Plane.Offset > _planes[deepest].Plane.Offset)
                    )
                    {
                        deepest = i;
                    }
                }

                if (deepest >= 0)
                {
                    hits[0] = new MotorHit(
                        _moverHits[deepest].Point,
                        (Vector3)_planes[deepest].Plane.Normal,
                        0f,
                        _planeSurfaces[deepest]
                    );
                    written = 1;
                }
            }

            _proxyPoints[0] = bottom - center;
            _proxyPoints[1] = top - center;
            return CastShapeSweep(center, 2, radius, direction, distance, filter, hits, written);
        }

        public int CastSphere(
            Vector3 center,
            float radius,
            Vector3 direction,
            float distance,
            MotorSettings settings,
            MotorHit[] hits
        )
        {
            _proxyPoints[0] = float3.zero;
            return CastShapeSweep(
                center,
                1,
                radius,
                direction,
                distance,
                CreateFilter(settings),
                hits,
                0
            );
        }

        private int CastShapeSweep(
            Vector3 origin,
            int proxyCount,
            float radius,
            Vector3 direction,
            float distance,
            QueryFilter filter,
            MotorHit[] hits,
            int written
        )
        {
            var count = _world.CastShape(
                origin,
                new ReadOnlySpan<float3>(_proxyPoints, 0, proxyCount),
                radius,
                direction * distance,
                filter,
                _rayHits
            );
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

                hits[written++] = new MotorHit(
                    _rayHits[i].Point,
                    (Vector3)_rayHits[i].Normal,
                    _rayHits[i].Fraction * distance,
                    surface
                );
            }

            return written;
        }

        public int CastRay(
            Vector3 origin,
            Vector3 direction,
            float distance,
            MotorSettings settings,
            MotorHit[] hits
        )
        {
            var count = _world.CastRay(
                origin,
                direction * distance,
                CreateFilter(settings),
                _rayHits
            );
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

                hits[written++] = new MotorHit(
                    _rayHits[i].Point,
                    (Vector3)_rayHits[i].Normal,
                    _rayHits[i].Fraction * distance,
                    surface
                );
            }

            return written;
        }

        public int OverlapCapsule(
            Vector3 top,
            Vector3 bottom,
            float radius,
            MotorSettings settings,
            IMotorSurface[] surfaces
        )
        {
            var center = (top + bottom) * 0.5f;
            _proxyPoints[0] = bottom - center;
            _proxyPoints[1] = top - center;
            var count = _world.OverlapShape(
                center,
                new ReadOnlySpan<float3>(_proxyPoints, 0, 2),
                radius,
                CreateFilter(settings),
                _overlapIds
            );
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
    }
}
