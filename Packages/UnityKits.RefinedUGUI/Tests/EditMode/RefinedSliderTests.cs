using System.Collections.Generic;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.EventSystems;

namespace UnityKits.RefinedUGUI.Tests
{
    public class RefinedSliderTests
    {
        private readonly List<GameObject> _roots = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var root in _roots)
            {
                Object.DestroyImmediate(root);
            }

            _roots.Clear();
        }

        [Test]
        public void InitialState_HasUnitRangeAndZeroValue()
        {
            var slider = CreateSlider();

            Assert.AreEqual(0f, slider.MinValue);
            Assert.AreEqual(1f, slider.MaxValue);
            Assert.AreEqual(0f, slider.Value.CurrentValue);
            Assert.AreEqual(0f, slider.NormalizedValue);
            Assert.IsFalse(slider.WholeNumbers);
            Assert.AreEqual(AxisDirection.LeftToRight, slider.Direction);
            Assert.IsNull(slider.FillRect);
            Assert.IsNull(slider.HandleRect);
        }

        [Test]
        public void SetValue_ClampsToRangeAndNotifiesOncePerActualChange()
        {
            var slider = CreateSlider();
            var values = RecordValues(slider);

            slider.SetValue(0.5f);
            slider.SetValue(0.5f);
            slider.SetValue(2f);
            slider.SetValue(-1f);

            Assert.AreEqual(0f, slider.Value.CurrentValue);
            Assert.AreEqual(new[] { 0.5f, 1f, 0f }, values);
        }

        [Test]
        public void SetValue_WholeNumbers_RoundsToWholeNumbers()
        {
            var slider = CreateSlider();
            slider.MinValue = 0f;
            slider.MaxValue = 10f;
            slider.WholeNumbers = true;
            var values = RecordValues(slider);

            slider.SetValue(3.6f);
            slider.SetValue(3.4f);

            Assert.AreEqual(3f, slider.Value.CurrentValue);
            Assert.AreEqual(new[] { 4f, 3f }, values);
        }

        [Test]
        public void NormalizedValue_MapsTheValueIntoTheRange()
        {
            var slider = CreateSlider();
            slider.MinValue = 10f;
            slider.MaxValue = 20f;

            slider.SetValue(15f);
            Assert.AreEqual(0.5f, slider.NormalizedValue, 0.0001f);

            slider.SetNormalizedValue(0.25f);
            Assert.AreEqual(12.5f, slider.Value.CurrentValue, 0.0001f);
        }

        [Test]
        public void NormalizedValue_EmptyRange_IsZero()
        {
            var slider = CreateSlider();
            slider.MinValue = 5f;
            slider.MaxValue = 5f;

            Assert.AreEqual(0f, slider.NormalizedValue);
        }

        [Test]
        public void MinAndMaxSetters_EnforceMinLessThanOrEqualToMax()
        {
            var slider = CreateSlider();

            slider.MinValue = 5f;
            Assert.AreEqual(5f, slider.MinValue);
            Assert.AreEqual(5f, slider.MaxValue);
            Assert.AreEqual(5f, slider.Value.CurrentValue);

            slider.MaxValue = 2f;
            Assert.AreEqual(2f, slider.MinValue);
            Assert.AreEqual(2f, slider.MaxValue);
            Assert.AreEqual(2f, slider.Value.CurrentValue);
        }

        [Test]
        public void MaxValueSetter_ReclampsTheValueAndNotifies()
        {
            var slider = CreateSlider();
            slider.SetValue(0.8f);
            var values = RecordValues(slider);

            slider.MaxValue = 0.5f;

            Assert.AreEqual(0.5f, slider.Value.CurrentValue);
            Assert.AreEqual(new[] { 0.5f }, values);
        }

        [Test]
        public void MinValueSetter_ReclampsTheValueAndNotifies()
        {
            var slider = CreateSlider();
            slider.SetValue(0.2f);
            var values = RecordValues(slider);

            slider.MinValue = 0.4f;

            Assert.AreEqual(0.4f, slider.Value.CurrentValue);
            Assert.AreEqual(new[] { 0.4f }, values);
        }

        [Test]
        public void WholeNumbersSetter_ReroundsTheCurrentValue()
        {
            var slider = CreateSlider();
            slider.MinValue = 0f;
            slider.MaxValue = 10f;
            slider.SetValue(3.6f);
            var values = RecordValues(slider);

            slider.WholeNumbers = true;

            Assert.AreEqual(4f, slider.Value.CurrentValue);
            Assert.AreEqual(new[] { 4f }, values);
        }

        [Test]
        public void PointerDown_OnTheTrack_JumpsTheValueToThePosition()
        {
            var slider = CreateSlider();

            PointerDown(slider, 50f, 0f);

            Assert.IsTrue(slider.IsPressed.CurrentValue);
            Assert.AreEqual(0.75f, slider.Value.CurrentValue, 0.0001f);
        }

        [Test]
        public void Drag_UpdatesTheValueAndClampsAtTheEnds()
        {
            var slider = CreateSlider();
            PointerDown(slider, -100f, 0f);
            Assert.AreEqual(0f, slider.Value.CurrentValue, 0.0001f);

            Drag(slider, 0f, 0f);
            Assert.AreEqual(0.5f, slider.Value.CurrentValue, 0.0001f);

            Drag(slider, 300f, 0f);
            Assert.AreEqual(1f, slider.Value.CurrentValue, 0.0001f);
        }

        [Test]
        public void PointerDown_OnTheHandle_KeepsTheValueAndDragsWithTheOffset()
        {
            var slider = CreateSlider();
            slider.HandleRect = CreateChildRect(slider.transform, "Handle", new Vector2(20f, 20f));
            slider.SetValue(0.5f);
            var values = RecordValues(slider);

            PointerDown(slider, 5f, 0f);

            Assert.AreEqual(0.5f, slider.Value.CurrentValue, 0.0001f);
            Assert.IsEmpty(values);

            Drag(slider, 55f, 0f);

            Assert.AreEqual(0.75f, slider.Value.CurrentValue, 0.0001f);
        }

        [Test]
        public void PointerDown_Vertical_UsesTheYAxis()
        {
            var slider = CreateSlider(new Vector2(20f, 200f));
            slider.Direction = AxisDirection.BottomToTop;

            PointerDown(slider, 0f, 50f);

            Assert.AreEqual(0.75f, slider.Value.CurrentValue, 0.0001f);
        }

        [Test]
        public void PointerDown_RightToLeft_MirrorsTheValue()
        {
            var slider = CreateSlider();
            slider.Direction = AxisDirection.RightToLeft;

            PointerDown(slider, 50f, 0f);

            Assert.AreEqual(0.25f, slider.Value.CurrentValue, 0.0001f);
        }

        [Test]
        public void PointerDown_WholeNumbers_RoundsTheJumpedValue()
        {
            var slider = CreateSlider();
            slider.MinValue = 0f;
            slider.MaxValue = 10f;
            slider.WholeNumbers = true;

            PointerDown(slider, 48f, 0f);

            Assert.AreEqual(7f, slider.Value.CurrentValue);
        }

        [Test]
        public void PointerDown_WhileNotInteractable_DoesNotChangeTheValue()
        {
            var slider = CreateSlider();
            slider.IsInteractable = false;

            PointerDown(slider, 50f, 0f);
            Drag(slider, 100f, 0f);

            Assert.IsFalse(slider.IsPressed.CurrentValue);
            Assert.AreEqual(0f, slider.Value.CurrentValue);
        }

        [Test]
        public void PointerDown_UnderABlockingGroup_DoesNotChangeTheValue()
        {
            var group = CreateRefinedGroupParent();
            var slider = CreateSlider(new Vector2(200f, 20f), group.transform);
            group.BlocksRaycasts = false;

            PointerDown(slider, 50f, 0f);

            Assert.AreEqual(0f, slider.Value.CurrentValue);
        }

        [Test]
        public void Drag_AfterInputIsBlockedMidDrag_StopsUpdating()
        {
            var group = CreateRefinedGroupParent();
            var slider = CreateSlider(new Vector2(200f, 20f), group.transform);
            PointerDown(slider, 0f, 0f);
            Assert.AreEqual(0.5f, slider.Value.CurrentValue, 0.0001f);
            Assert.IsTrue(slider.IsPressed.CurrentValue);

            group.BlocksRaycasts = false;

            Assert.IsFalse(slider.IsPressed.CurrentValue);
            Drag(slider, 100f, 0f);
            Assert.AreEqual(0.5f, slider.Value.CurrentValue, 0.0001f);

            group.BlocksRaycasts = true;
            Drag(slider, 100f, 0f);
            Assert.AreEqual(0.5f, slider.Value.CurrentValue, 0.0001f);
        }

        [Test]
        public void MoveRight_Horizontal_IncreasesByATenthOfTheRange()
        {
            var slider = CreateSlider();
            slider.MinValue = 0f;
            slider.MaxValue = 10f;

            Move(slider, MoveDirection.Right);
            Move(slider, MoveDirection.Right);
            Move(slider, MoveDirection.Left);

            Assert.AreEqual(1f, slider.Value.CurrentValue, 0.0001f);
        }

        [Test]
        public void MoveUpAndDown_Horizontal_LeavesTheValueAlone()
        {
            var slider = CreateSlider();
            slider.SetValue(0.5f);

            Move(slider, MoveDirection.Up);
            Move(slider, MoveDirection.Down);

            Assert.AreEqual(0.5f, slider.Value.CurrentValue);
        }

        [Test]
        public void Move_WholeNumbers_StepsByOne()
        {
            var slider = CreateSlider();
            slider.MinValue = 0f;
            slider.MaxValue = 100f;
            slider.WholeNumbers = true;

            Move(slider, MoveDirection.Right);

            Assert.AreEqual(1f, slider.Value.CurrentValue);
        }

        [Test]
        public void Move_RightToLeft_ReversesTheAdjustment()
        {
            var slider = CreateSlider();
            slider.MinValue = 0f;
            slider.MaxValue = 10f;
            slider.Direction = AxisDirection.RightToLeft;
            slider.SetValue(5f);

            Move(slider, MoveDirection.Right);

            Assert.AreEqual(4f, slider.Value.CurrentValue, 0.0001f);
        }

        [Test]
        public void Move_Vertical_UpIncreasesAndDownDecreases()
        {
            var slider = CreateSlider();
            slider.MinValue = 0f;
            slider.MaxValue = 10f;
            slider.Direction = AxisDirection.BottomToTop;
            slider.SetValue(5f);

            Move(slider, MoveDirection.Up);
            Assert.AreEqual(6f, slider.Value.CurrentValue, 0.0001f);

            Move(slider, MoveDirection.Down);
            Assert.AreEqual(5f, slider.Value.CurrentValue, 0.0001f);
        }

        [Test]
        public void Move_TopToBottom_UpDecreases()
        {
            var slider = CreateSlider();
            slider.MinValue = 0f;
            slider.MaxValue = 10f;
            slider.Direction = AxisDirection.TopToBottom;
            slider.SetValue(5f);

            Move(slider, MoveDirection.Up);

            Assert.AreEqual(4f, slider.Value.CurrentValue, 0.0001f);
        }

        [Test]
        public void Move_AtTheMaximum_StaysAndDoesNotNotify()
        {
            var slider = CreateSlider();
            slider.SetValue(1f);
            var values = RecordValues(slider);

            Move(slider, MoveDirection.Right);

            Assert.AreEqual(1f, slider.Value.CurrentValue);
            Assert.IsEmpty(values);
        }

        [Test]
        public void Move_WhileNotInteractable_DoesNotAdjust()
        {
            var slider = CreateSlider();
            slider.IsInteractable = false;

            Move(slider, MoveDirection.Right);

            Assert.AreEqual(0f, slider.Value.CurrentValue);
        }

        [Test]
        public void ValueChange_DrivesTheFillAndHandleAnchors()
        {
            var slider = CreateSlider();
            var fill = CreateChildRect(slider.transform, "Fill", new Vector2(0f, 0f));
            var handle = CreateChildRect(slider.transform, "Handle", new Vector2(20f, 20f));
            slider.FillRect = fill;
            slider.HandleRect = handle;

            slider.SetValue(0.25f);

            Assert.AreEqual(0f, fill.anchorMin.x, 0.0001f);
            Assert.AreEqual(0.25f, fill.anchorMax.x, 0.0001f);
            Assert.AreEqual(0f, fill.offsetMin.x, 0.0001f);
            Assert.AreEqual(0f, fill.offsetMax.x, 0.0001f);
            Assert.AreEqual(0.25f, handle.anchorMin.x, 0.0001f);
            Assert.AreEqual(0.25f, handle.anchorMax.x, 0.0001f);
        }

        [Test]
        public void ValueChange_RightToLeft_FillSpansFromTheValueToTheEnd()
        {
            var slider = CreateSlider();
            var fill = CreateChildRect(slider.transform, "Fill", new Vector2(0f, 0f));
            var handle = CreateChildRect(slider.transform, "Handle", new Vector2(20f, 20f));
            slider.FillRect = fill;
            slider.HandleRect = handle;
            slider.Direction = AxisDirection.RightToLeft;

            slider.SetValue(0.25f);

            Assert.AreEqual(0.75f, fill.anchorMin.x, 0.0001f);
            Assert.AreEqual(1f, fill.anchorMax.x, 0.0001f);
            Assert.AreEqual(0.75f, handle.anchorMin.x, 0.0001f);
            Assert.AreEqual(0.75f, handle.anchorMax.x, 0.0001f);
        }

        [Test]
        public void ValueChange_Vertical_DrivesTheYAnchorsAndLeavesXAlone()
        {
            var slider = CreateSlider(new Vector2(20f, 200f));
            var fill = CreateChildRect(slider.transform, "Fill", new Vector2(0f, 0f));
            var handle = CreateChildRect(slider.transform, "Handle", new Vector2(20f, 20f));
            slider.Direction = AxisDirection.BottomToTop;
            slider.FillRect = fill;
            slider.HandleRect = handle;

            slider.SetValue(0.5f);

            Assert.AreEqual(0f, fill.anchorMin.y, 0.0001f);
            Assert.AreEqual(0.5f, fill.anchorMax.y, 0.0001f);
            Assert.AreEqual(0.5f, handle.anchorMin.y, 0.0001f);
            Assert.AreEqual(0.5f, fill.anchorMin.x, 0.0001f);
            Assert.AreEqual(0.5f, handle.anchorMax.x, 0.0001f);
        }

        [Test]
        public void AssigningTheFillRect_RefreshesTheVisualsImmediately()
        {
            var slider = CreateSlider();
            slider.SetValue(0.5f);
            var fill = CreateChildRect(slider.transform, "Fill", new Vector2(0f, 0f));

            slider.FillRect = fill;

            Assert.AreEqual(0.5f, fill.anchorMax.x, 0.0001f);
        }

        private RefinedSlider CreateSlider()
        {
            return CreateSlider(new Vector2(200f, 20f), null);
        }

        private RefinedSlider CreateSlider(Vector2 size)
        {
            return CreateSlider(size, null);
        }

        private RefinedSlider CreateSlider(Vector2 size, Transform? parent)
        {
            var gameObject = new GameObject("Slider", typeof(RectTransform));
            if (parent == null)
            {
                _roots.Add(gameObject);
            }
            else
            {
                gameObject.transform.SetParent(parent);
            }

            var rect = (RectTransform)gameObject.transform;
            rect.sizeDelta = size;
            return gameObject.AddComponent<RefinedSlider>();
        }

        private RectTransform CreateChildRect(Transform parent, string name, Vector2 size)
        {
            var gameObject = new GameObject(name, typeof(RectTransform));
            gameObject.transform.SetParent(parent);
            var rect = (RectTransform)gameObject.transform;
            rect.sizeDelta = size;
            return rect;
        }

        private RefinedGroup CreateRefinedGroupParent()
        {
            var gameObject = new GameObject("RefinedGroup");
            _roots.Add(gameObject);
            return gameObject.AddComponent<RefinedGroup>();
        }

        private static List<float> RecordValues(RefinedSlider slider)
        {
            var values = new List<float>();
            slider.Value.Skip(1).Subscribe(values.Add);
            return values;
        }

        private static void PointerDown(RefinedSlider slider, float x, float y)
        {
            ((IPointerDownHandler)slider).OnPointerDown(new PointerEventData(null) { position = new Vector2(x, y) });
        }

        private static void Drag(RefinedSlider slider, float x, float y)
        {
            ((IDragHandler)slider).OnDrag(new PointerEventData(null) { position = new Vector2(x, y) });
        }

        private static void Move(RefinedSlider slider, MoveDirection direction)
        {
            ((IMoveHandler)slider).OnMove(new AxisEventData(null) { moveDir = direction });
        }
    }
}
