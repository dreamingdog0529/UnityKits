using UnityEngine;

namespace UnityKits.RefinedUGUI
{
    internal struct ScrollPhysics
    {
        private const int AxisCount = 2;

        private const float RubberBandFactor = 0.55f;

        private const float VelocitySmoothingRate = 10f;

        private const float InertiaStopSpeed = 1f;

        private const float ElasticSettleDistance = 0.1f;

        private Vector2 _offset;

        private Vector2 _velocity;

        private Vector2 _lastStepOffset;

        public Vector2 Offset => _offset;

        public Vector2 Velocity => _velocity;

        public void BeginDrag()
        {
            _velocity = Vector2.zero;
            _lastStepOffset = _offset;
        }

        public void StopMovement()
        {
            _velocity = Vector2.zero;
        }

        public void ResetAxis(int axis)
        {
            _offset[axis] = 0f;
            _velocity[axis] = 0f;
        }

        public void ClampOffset(Vector2 maxOffset)
        {
            _offset = new Vector2(Mathf.Clamp(_offset.x, 0f, maxOffset.x), Mathf.Clamp(_offset.y, 0f, maxOffset.y));
        }

        public bool IsOutOfBounds(Vector2 maxOffset)
        {
            return _offset.x < 0f || _offset.x > maxOffset.x || _offset.y < 0f || _offset.y > maxOffset.y;
        }

        public Vector2 GetNormalizedPosition(Vector2 maxOffset)
        {
            return new Vector2(maxOffset.x > 0f ? Mathf.Clamp01(_offset.x / maxOffset.x) : 0f, maxOffset.y > 0f ? 1f - Mathf.Clamp01(_offset.y / maxOffset.y) : 1f);
        }

        public void SetNormalizedPosition(Vector2 value, Vector2 maxOffset)
        {
            _velocity = Vector2.zero;
            var clamped = new Vector2(Mathf.Clamp01(value.x), Mathf.Clamp01(value.y));
            _offset = new Vector2(clamped.x * maxOffset.x, (1f - clamped.y) * maxOffset.y);
            _lastStepOffset = _offset;
        }

        public Vector2 ConsumeDelta(Vector2 delta, Vector2 maxOffset, bool canScrollX, bool canScrollY, ScrollMovementType movementType, out bool moved)
        {
            var consumed = Vector2.zero;

            for (var axis = 0; axis < AxisCount; axis++)
            {
                var canScroll = axis == 0 ? canScrollX : canScrollY;
                if (delta[axis] == 0f || !canScroll)
                    continue;

                var target = _offset[axis] + delta[axis];
                var applied = movementType == ScrollMovementType.Clamped ? Mathf.Clamp(target, 0f, maxOffset[axis]) : target;
                consumed[axis] = applied - _offset[axis];
                _offset[axis] = applied;
            }

            moved = consumed != Vector2.zero;
            return delta - consumed;
        }

        public bool Step(float deltaTime, bool isDragging, Vector2 maxOffset, ScrollMovementType movementType, float decelerationRate, float elasticity)
        {
            if (deltaTime <= 0f)
                return false;

            if (isDragging)
            {
                var instant = (_offset - _lastStepOffset) / deltaTime;
                _velocity = Vector2.Lerp(_velocity, instant, Mathf.Clamp01(deltaTime * VelocitySmoothingRate));
                _lastStepOffset = _offset;
                return false;
            }

            var changed = false;

            for (var axis = 0; axis < AxisCount; axis++)
            {
                var offset = _offset[axis];
                var bound = maxOffset[axis];

                if (offset < 0f || offset > bound)
                {
                    if (movementType == ScrollMovementType.Elastic)
                    {
                        var target = Mathf.Clamp(offset, 0f, bound);
                        var velocity = _velocity[axis];
                        var next = Mathf.SmoothDamp(offset, target, ref velocity, elasticity, Mathf.Infinity, deltaTime);

                        if (Mathf.Abs(next - target) <= ElasticSettleDistance && Mathf.Abs(velocity) <= InertiaStopSpeed)
                        {
                            next = target;
                            velocity = 0f;
                        }

                        _velocity[axis] = velocity;
                        _offset[axis] = next;
                    }
                    else
                    {
                        _offset[axis] = Mathf.Clamp(offset, 0f, bound);
                        _velocity[axis] = 0f;
                    }

                    changed = true;
                }
                else if (_velocity[axis] != 0f)
                {
                    var next = offset + _velocity[axis] * deltaTime;
                    var velocity = _velocity[axis] * Mathf.Pow(decelerationRate, deltaTime);

                    if (movementType == ScrollMovementType.Clamped)
                    {
                        var clamped = Mathf.Clamp(next, 0f, bound);
                        if (clamped != next)
                        {
                            next = clamped;
                            velocity = 0f;
                        }
                    }

                    if (Mathf.Abs(velocity) < InertiaStopSpeed)
                    {
                        velocity = 0f;
                    }

                    _velocity[axis] = velocity;
                    _offset[axis] = next;
                    changed = true;
                }
            }

            return changed;
        }

        public Vector2 GetDisplayOffset(Vector2 maxOffset, Vector2 viewSize, ScrollMovementType movementType)
        {
            return new Vector2(GetDisplayAxis(0, maxOffset.x, viewSize.x, movementType), GetDisplayAxis(1, maxOffset.y, viewSize.y, movementType));
        }

        private float GetDisplayAxis(int axis, float max, float viewSize, ScrollMovementType movementType)
        {
            var offset = _offset[axis];
            if (movementType != ScrollMovementType.Elastic)
                return Mathf.Clamp(offset, 0f, max);

            if (offset < 0f)
                return RubberDelta(offset, viewSize);

            if (offset > max)
                return max + RubberDelta(offset - max, viewSize);

            return offset;
        }

        internal static float RubberDelta(float overStretching, float viewSize)
        {
            if (viewSize <= 0f)
                return overStretching;

            return (1f - 1f / (Mathf.Abs(overStretching) * RubberBandFactor / viewSize + 1f)) * viewSize * Mathf.Sign(overStretching);
        }
    }
}
