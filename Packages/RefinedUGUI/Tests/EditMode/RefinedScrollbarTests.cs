using System.Collections.Generic;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.EventSystems;

namespace UnityKits.RefinedUGUI.Tests
{
    public class RefinedScrollbarTests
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
        public void InitialState_HasZeroValueAndDefaultSize()
        {
            var bar = CreateScrollbar();

            Assert.AreEqual(0f, bar.Value.CurrentValue);
            Assert.AreEqual(0.2f, bar.Size);
            Assert.AreEqual(AxisDirection.LeftToRight, bar.Direction);
            Assert.IsNull(bar.HandleRect);
        }

        [Test]
        public void SetValue_ClampsAndNotifiesOncePerActualChange()
        {
            var bar = CreateScrollbar();
            var values = RecordValues(bar);

            bar.SetValue(0.5f);
            bar.SetValue(0.5f);
            bar.SetValue(2f);
            bar.SetValue(-1f);

            Assert.AreEqual(0f, bar.Value.CurrentValue);
            Assert.AreEqual(new[] { 0.5f, 1f, 0f }, values);
        }

        [Test]
        public void SetSize_ClampsIntoUnitRange()
        {
            var bar = CreateScrollbar();

            bar.Size = 2f;
            Assert.AreEqual(1f, bar.Size);

            bar.Size = -1f;
            Assert.AreEqual(0f, bar.Size);
        }

        [Test]
        public void Sync_UpdatesValueSizeAndHandleInSinglePass()
        {
            var bar = CreateScrollbar();
            var handle = CreateHandle(bar);
            bar.HandleRect = handle;

            bar.Sync(0.5f, 0.25f);

            Assert.AreEqual(0.5f, bar.Value.CurrentValue, 0.0001f);
            Assert.AreEqual(0.25f, bar.Size, 0.0001f);
            Assert.AreEqual(0.375f, handle.anchorMin.x, 0.0001f);
            Assert.AreEqual(0.625f, handle.anchorMax.x, 0.0001f);
        }

        [Test]
        public void ValueChange_DrivesTheHandleSpan()
        {
            var bar = CreateScrollbar();
            var handle = CreateHandle(bar);
            bar.HandleRect = handle;
            bar.Size = 0.25f;

            bar.SetValue(0.5f);

            Assert.AreEqual(0.375f, handle.anchorMin.x, 0.0001f);
            Assert.AreEqual(0.625f, handle.anchorMax.x, 0.0001f);
            Assert.AreEqual(0f, handle.offsetMin.x, 0.0001f);
            Assert.AreEqual(0f, handle.offsetMax.x, 0.0001f);
        }

        [Test]
        public void ValueChange_RightToLeft_MirrorsTheHandleSpan()
        {
            var bar = CreateScrollbar();
            var handle = CreateHandle(bar);
            bar.HandleRect = handle;
            bar.Direction = AxisDirection.RightToLeft;
            bar.Size = 0.25f;

            bar.SetValue(0.25f);

            Assert.AreEqual(0.5625f, handle.anchorMin.x, 0.0001f);
            Assert.AreEqual(0.8125f, handle.anchorMax.x, 0.0001f);
        }

        [Test]
        public void ValueChange_Vertical_DrivesTheYSpanAndLeavesXAlone()
        {
            var bar = CreateScrollbar();
            var handle = CreateHandle(bar);
            bar.Direction = AxisDirection.BottomToTop;
            bar.Size = 0.25f;
            bar.HandleRect = handle;

            bar.SetValue(0.5f);

            Assert.AreEqual(0.375f, handle.anchorMin.y, 0.0001f);
            Assert.AreEqual(0.625f, handle.anchorMax.y, 0.0001f);
            Assert.AreEqual(0.5f, handle.anchorMin.x, 0.0001f);
            Assert.AreEqual(0.5f, handle.anchorMax.x, 0.0001f);
        }

        [Test]
        public void PointerDown_OnTheTrack_JumpsSoTheHandleCentresOnThePoint()
        {
            var bar = CreateScrollbar();
            bar.HandleRect = CreateHandle(bar);

            PointerDown(bar, 60f, 0f);

            Assert.AreEqual(0.875f, bar.Value.CurrentValue, 0.0001f);
        }

        [Test]
        public void PointerDown_OnTheHandle_KeepsTheValueAndDragsWithTheOffset()
        {
            var bar = CreateScrollbar();
            bar.HandleRect = CreateHandle(bar);
            bar.SetValue(0.5f);
            var values = RecordValues(bar);

            PointerDown(bar, 10f, 0f);

            Assert.AreEqual(0.5f, bar.Value.CurrentValue, 0.0001f);
            Assert.IsEmpty(values);

            Drag(bar, 60f, 0f);

            Assert.AreEqual(0.8125f, bar.Value.CurrentValue, 0.0001f);
        }

        [Test]
        public void Drag_WhenTheSizeIsOne_DoesNotMoveTheValue()
        {
            var bar = CreateScrollbar();
            bar.HandleRect = CreateHandle(bar);
            bar.Size = 1f;
            bar.SetValue(0.3f);

            PointerDown(bar, 60f, 0f);
            Drag(bar, 100f, 0f);

            Assert.AreEqual(0.3f, bar.Value.CurrentValue, 0.0001f);
        }

        [Test]
        public void Move_AlongTheAxis_AdjustsByATenth()
        {
            var bar = CreateScrollbar();

            Move(bar, MoveDirection.Right);
            Assert.AreEqual(0.1f, bar.Value.CurrentValue, 0.0001f);

            Move(bar, MoveDirection.Left);
            Assert.AreEqual(0f, bar.Value.CurrentValue, 0.0001f);

            Move(bar, MoveDirection.Up);
            Assert.AreEqual(0f, bar.Value.CurrentValue, 0.0001f);
        }

        [Test]
        public void Move_Vertical_UpIncreasesAndReversedDecreases()
        {
            var bar = CreateScrollbar();
            bar.Direction = AxisDirection.BottomToTop;
            bar.SetValue(0.5f);

            Move(bar, MoveDirection.Up);
            Assert.AreEqual(0.6f, bar.Value.CurrentValue, 0.0001f);

            bar.Direction = AxisDirection.TopToBottom;
            Move(bar, MoveDirection.Up);
            Assert.AreEqual(0.5f, bar.Value.CurrentValue, 0.0001f);
        }

        [Test]
        public void Move_AtTheMaximum_StaysAndDoesNotNotify()
        {
            var bar = CreateScrollbar();
            bar.SetValue(1f);
            var values = RecordValues(bar);

            Move(bar, MoveDirection.Right);

            Assert.AreEqual(1f, bar.Value.CurrentValue);
            Assert.IsEmpty(values);
        }

        [Test]
        public void PointerDown_WhileNotInteractable_DoesNotChangeTheValue()
        {
            var bar = CreateScrollbar();
            bar.HandleRect = CreateHandle(bar);
            bar.IsInteractable = false;

            PointerDown(bar, 60f, 0f);
            Drag(bar, 100f, 0f);

            Assert.IsFalse(bar.IsPressed.CurrentValue);
            Assert.AreEqual(0f, bar.Value.CurrentValue);
        }

        [Test]
        public void PointerDown_UnderABlockingGroup_DoesNotChangeTheValue()
        {
            var group = CreateRefinedGroupParent();
            var bar = CreateScrollbar(group.transform);
            bar.HandleRect = CreateHandle(bar);
            group.BlocksRaycasts = false;

            PointerDown(bar, 60f, 0f);

            Assert.AreEqual(0f, bar.Value.CurrentValue);
        }

        private RefinedScrollbar CreateScrollbar()
        {
            return CreateScrollbar(null);
        }

        private RefinedScrollbar CreateScrollbar(Transform? parent)
        {
            var gameObject = new GameObject("Scrollbar", typeof(RectTransform));

            if (parent == null)
            {
                _roots.Add(gameObject);
            }
            else
            {
                gameObject.transform.SetParent(parent);
            }

            var rect = (RectTransform)gameObject.transform;
            rect.sizeDelta = new Vector2(200f, 20f);
            return gameObject.AddComponent<RefinedScrollbar>();
        }

        private RectTransform CreateHandle(RefinedScrollbar bar)
        {
            var gameObject = new GameObject("Handle", typeof(RectTransform));
            gameObject.transform.SetParent(bar.transform);
            var rect = (RectTransform)gameObject.transform;
            rect.sizeDelta = new Vector2(20f, 20f);
            return rect;
        }

        private RefinedGroup CreateRefinedGroupParent()
        {
            var gameObject = new GameObject("RefinedGroup");
            _roots.Add(gameObject);
            return gameObject.AddComponent<RefinedGroup>();
        }

        private static List<float> RecordValues(RefinedScrollbar bar)
        {
            var values = new List<float>();
            bar.Value.Skip(1).Subscribe(values.Add);
            return values;
        }

        private static void PointerDown(RefinedScrollbar bar, float x, float y)
        {
            ((IPointerDownHandler)bar).OnPointerDown(new PointerEventData(null) { position = new Vector2(x, y) });
        }

        private static void Drag(RefinedScrollbar bar, float x, float y)
        {
            ((IDragHandler)bar).OnDrag(new PointerEventData(null) { position = new Vector2(x, y) });
        }

        private static void Move(RefinedScrollbar bar, MoveDirection direction)
        {
            ((IMoveHandler)bar).OnMove(new AxisEventData(null) { moveDir = direction });
        }
    }
}
