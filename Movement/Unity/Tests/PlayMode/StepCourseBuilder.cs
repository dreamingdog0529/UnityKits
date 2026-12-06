using System;
using System.Collections.Generic;
using UnityEngine;

namespace UnityKits.Movement.Tests
{
    internal readonly struct CourseSection
    {
        public CourseSection(string name, float startX, float endX, float startY, float endY)
        {
            Name = name;
            StartX = startX;
            EndX = endX;
            StartY = startY;
            EndY = endY;
        }

        public string Name { get; }

        public float StartX { get; }

        public float EndX { get; }

        public float StartY { get; }

        public float EndY { get; }
    }

    internal sealed class StepCourseBuilder : IDisposable
    {
        private const float CourseWidth = 6f;
        private const float BaseY = -4f;
        private const float MinSlabThickness = 1f;

        private readonly List<GameObject> _created = new List<GameObject>();
        private readonly List<CourseSection> _sections = new List<CourseSection>();
        private readonly float _startX;

        private float _cursorX;
        private float _currentY;

        public StepCourseBuilder(float startX = -3f, float startY = 0f)
        {
            _startX = startX;
            _cursorX = startX;
            _currentY = startY;
        }

        public float StartX => _startX;

        public float CursorX => _cursorX;

        public float CurrentY => _currentY;

        public IReadOnlyList<CourseSection> Sections => _sections;

        public StepCourseBuilder AddFlat(string name, float length)
        {
            var sectionStartX = _cursorX;
            var startY = _currentY;
            CreateSlab(name, _cursorX, _cursorX + length, _currentY);
            _cursorX += length;
            _sections.Add(new CourseSection(name, sectionStartX, _cursorX, startY, _currentY));
            return this;
        }

        public StepCourseBuilder AddSingleStepUp(string name, float height, float runBefore, float landingLength)
        {
            var sectionStartX = _cursorX;
            var startY = _currentY;
            if (runBefore > 0f)
            {
                CreateSlab($"{name}_Approach", _cursorX, _cursorX + runBefore, _currentY);
                _cursorX += runBefore;
            }

            _currentY += height;
            CreateSlab($"{name}_Top", _cursorX, _cursorX + landingLength, _currentY);
            _cursorX += landingLength;
            _sections.Add(new CourseSection(name, sectionStartX, _cursorX, startY, _currentY));
            return this;
        }

        public StepCourseBuilder AddSingleStepDown(string name, float height, float runBefore, float landingLength)
        {
            var sectionStartX = _cursorX;
            var startY = _currentY;
            if (runBefore > 0f)
            {
                CreateSlab($"{name}_Approach", _cursorX, _cursorX + runBefore, _currentY);
                _cursorX += runBefore;
            }

            _currentY -= height;
            CreateSlab($"{name}_Bottom", _cursorX, _cursorX + landingLength, _currentY);
            _cursorX += landingLength;
            _sections.Add(new CourseSection(name, sectionStartX, _cursorX, startY, _currentY));
            return this;
        }

        public StepCourseBuilder AddStaircaseUp(string name, int stepCount, float riser, float tread, float landingLength)
        {
            var sectionStartX = _cursorX;
            var startY = _currentY;
            for (var i = 0; i < stepCount; i++)
            {
                _currentY += riser;
                CreateSlab($"{name}_Step{i + 1}", _cursorX, _cursorX + tread, _currentY);
                _cursorX += tread;
            }

            if (landingLength > 0f)
            {
                CreateSlab($"{name}_Landing", _cursorX, _cursorX + landingLength, _currentY);
                _cursorX += landingLength;
            }

            _sections.Add(new CourseSection(name, sectionStartX, _cursorX, startY, _currentY));
            return this;
        }

        public StepCourseBuilder AddStaircaseDown(string name, int stepCount, float riser, float tread, float landingLength)
        {
            var sectionStartX = _cursorX;
            var startY = _currentY;
            for (var i = 0; i < stepCount; i++)
            {
                _currentY -= riser;
                CreateSlab($"{name}_Step{i + 1}", _cursorX, _cursorX + tread, _currentY);
                _cursorX += tread;
            }

            if (landingLength > 0f)
            {
                CreateSlab($"{name}_Landing", _cursorX, _cursorX + landingLength, _currentY);
                _cursorX += landingLength;
            }

            _sections.Add(new CourseSection(name, sectionStartX, _cursorX, startY, _currentY));
            return this;
        }

        public StepCourseBuilder AddGrooveSequence(string name, int count, float grooveWidth, float grooveDepth, float ridgeWidth, float landingLength)
        {
            var sectionStartX = _cursorX;
            var startY = _currentY;
            for (var i = 0; i < count; i++)
            {
                CreateSlab($"{name}_Groove{i + 1}", _cursorX, _cursorX + grooveWidth, _currentY - grooveDepth);
                _cursorX += grooveWidth;

                var isLast = i == count - 1;
                var nextWidth = isLast ? Mathf.Max(ridgeWidth, landingLength) : ridgeWidth;
                CreateSlab($"{name}_Ridge{i + 1}", _cursorX, _cursorX + nextWidth, _currentY);
                _cursorX += nextWidth;
            }

            _sections.Add(new CourseSection(name, sectionStartX, _cursorX, startY, _currentY));
            return this;
        }

        public StepCourseBuilder AddConsecutiveSteps(string name, int count, float stepHeight, float barLength, float gapLength, float landingLength)
        {
            var sectionStartX = _cursorX;
            var startY = _currentY;
            for (var i = 0; i < count; i++)
            {
                CreateSlab($"{name}_Bar{i + 1}", _cursorX, _cursorX + barLength, _currentY + stepHeight);
                _cursorX += barLength;

                var isLast = i == count - 1;
                var nextGap = isLast ? Mathf.Max(gapLength, landingLength) : gapLength;
                CreateSlab($"{name}_Gap{i + 1}", _cursorX, _cursorX + nextGap, _currentY);
                _cursorX += nextGap;
            }

            _sections.Add(new CourseSection(name, sectionStartX, _cursorX, startY, _currentY));
            return this;
        }

        public StepCourseBuilder AddLowUnevenRoad(string name, float[] heightOffsets, float tileLength, float landingLength)
        {
            var sectionStartX = _cursorX;
            var startY = _currentY;
            for (var i = 0; i < heightOffsets.Length; i++)
            {
                CreateSlab($"{name}_Tile{i + 1}", _cursorX, _cursorX + tileLength, _currentY + heightOffsets[i]);
                _cursorX += tileLength;
            }

            if (landingLength > 0f)
            {
                CreateSlab($"{name}_Landing", _cursorX, _cursorX + landingLength, _currentY);
                _cursorX += landingLength;
            }

            _sections.Add(new CourseSection(name, sectionStartX, _cursorX, startY, _currentY));
            return this;
        }

        public StepCourseBuilder AddNarrowPlatformWithDrop(string name, float stepUpHeight, float platformLength, float dropDepth, float landingLength)
        {
            var sectionStartX = _cursorX;
            var startY = _currentY;
            var platformTopY = _currentY + stepUpHeight;
            CreateSlab($"{name}_Platform", _cursorX, _cursorX + platformLength, platformTopY);
            _cursorX += platformLength;

            _currentY = platformTopY - dropDepth;
            if (landingLength > 0f)
            {
                CreateSlab($"{name}_Landing", _cursorX, _cursorX + landingLength, _currentY);
                _cursorX += landingLength;
            }

            _sections.Add(new CourseSection(name, sectionStartX, _cursorX, startY, _currentY));
            return this;
        }

        public StepCourseBuilder AddSideWall(string name, float startX, float endX, float innerZ, float wallHeight = 6f, float wallThickness = 1f)
        {
            var length = endX - startX;
            var sign = innerZ >= 0f ? 1f : -1f;
            var centerZ = innerZ + sign * wallThickness * 0.5f;
            var bottomY = BaseY;
            var topY = Mathf.Max(_currentY, 0f) + wallHeight;
            var height = topY - bottomY;
            var obj = new GameObject(name);
            _created.Add(obj);
            obj.transform.position = new Vector3((startX + endX) * 0.5f, bottomY + height * 0.5f, centerZ);
            var collider = obj.AddComponent<BoxCollider>();
            collider.size = new Vector3(length, height, wallThickness);
            return this;
        }

        public CharacterMotor CreateMotor(float x, float yOffset = 1f)
        {
            var obj = new GameObject("CourseMotor");
            _created.Add(obj);
            obj.transform.position = new Vector3(x, yOffset, 0f);
            return obj.AddComponent<CharacterMotor>();
        }

        public CourseSection FindSectionAt(float x)
        {
            if (_sections.Count == 0)
            {
                return new CourseSection("Unknown", _startX, _cursorX, 0f, _currentY);
            }

            for (var i = 0; i < _sections.Count; i++)
            {
                var section = _sections[i];
                if (x >= section.StartX && x <= section.EndX)
                {
                    return section;
                }
            }

            return x < _sections[0].StartX ? _sections[0] : _sections[_sections.Count - 1];
        }

        public void Dispose()
        {
            for (var i = 0; i < _created.Count; i++)
            {
                if (_created[i] != null)
                {
                    UnityEngine.Object.Destroy(_created[i]);
                }
            }

            _created.Clear();
            _sections.Clear();
        }

        private void CreateSlab(string name, float startX, float endX, float topY)
        {
            var length = endX - startX;
            var bottomY = Mathf.Min(BaseY, topY - MinSlabThickness);
            var height = topY - bottomY;
            var obj = new GameObject(name);
            _created.Add(obj);
            obj.transform.position = new Vector3((startX + endX) * 0.5f, bottomY + height * 0.5f, 0f);
            var collider = obj.AddComponent<BoxCollider>();
            collider.size = new Vector3(length, height, CourseWidth);
        }
    }
}
