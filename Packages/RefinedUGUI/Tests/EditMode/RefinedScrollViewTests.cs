using System.Collections.Generic;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.EventSystems;

namespace UnityKits.RefinedUGUI.Tests
{
    public class RefinedScrollViewTests
    {
        private readonly List<GameObject> _roots = new();

        private Vector2 _lastPointerPosition;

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
        public void InitialState_IsAtTheStartWithReferenceDefaults()
        {
            var view = CreateScrollView(new Vector2(200f, 200f), new Vector2(200f, 600f));

            Assert.IsTrue(view.Horizontal);
            Assert.IsTrue(view.Vertical);
            Assert.AreEqual(ScrollMovementType.Elastic, view.MovementType);
            Assert.IsTrue(view.Inertia);
            Assert.AreEqual(0.135f, view.DecelerationRate);
            Assert.AreEqual(0.1f, view.Elasticity);
            Assert.AreEqual(1f, view.ScrollSensitivity);
            Assert.AreEqual(new Vector2(0f, 1f), view.NormalizedPosition.CurrentValue);
            Assert.AreEqual(Vector2.zero, view.Velocity);
            Assert.AreEqual(Vector2.zero, ContentOf(view).anchoredPosition);
        }

        [Test]
        public void NormalizedPosition_SetterMovesTheContentAndNotifiesOncePerChange()
        {
            var view = CreateScrollView(new Vector2(200f, 200f), new Vector2(200f, 600f));
            var positions = RecordPositions(view);

            view.SetNormalizedPosition(new Vector2(0f, 0.5f));
            view.SetNormalizedPosition(new Vector2(0f, 0.5f));

            Assert.AreEqual(200f, ContentOf(view).anchoredPosition.y, 0.0001f);
            Assert.AreEqual(new[] { new Vector2(0f, 0.5f) }, positions);
        }

        [Test]
        public void NormalizedPosition_SetterClampsIntoRange()
        {
            var view = CreateScrollView(new Vector2(200f, 200f), new Vector2(600f, 600f));

            view.SetNormalizedPosition(new Vector2(2f, -1f));

            Assert.AreEqual(new Vector2(1f, 0f), view.NormalizedPosition.CurrentValue);
            Assert.AreEqual(-400f, ContentOf(view).anchoredPosition.x, 0.0001f);
            Assert.AreEqual(400f, ContentOf(view).anchoredPosition.y, 0.0001f);
        }

        [Test]
        public void Drag_Vertical_ContentFollowsThePointer()
        {
            var view = CreateScrollView(new Vector2(200f, 200f), new Vector2(200f, 600f));
            PointerDown(view, 0f, 0f);
            BeginDrag(view);

            Drag(view, 0f, 50f);
            Assert.AreEqual(50f, ContentOf(view).anchoredPosition.y, 0.0001f);
            Assert.AreEqual(0.875f, view.NormalizedPosition.CurrentValue.y, 0.0001f);

            Drag(view, 0f, 30f);
            Assert.AreEqual(30f, ContentOf(view).anchoredPosition.y, 0.0001f);
        }

        [Test]
        public void Drag_Horizontal_ContentFollowsThePointer()
        {
            var view = CreateScrollView(new Vector2(200f, 200f), new Vector2(600f, 200f));
            PointerDown(view, 0f, 0f);
            BeginDrag(view);

            Drag(view, -50f, 0f);
            Assert.AreEqual(-50f, ContentOf(view).anchoredPosition.x, 0.0001f);
            Assert.AreEqual(0.125f, view.NormalizedPosition.CurrentValue.x, 0.0001f);

            Drag(view, 0f, 0f);
            Assert.AreEqual(0f, ContentOf(view).anchoredPosition.x, 0.0001f);
        }

        [Test]
        public void Drag_OnADisabledAxis_DoesNotMoveThatAxis()
        {
            var view = CreateScrollView(new Vector2(200f, 200f), new Vector2(600f, 600f));
            view.Horizontal = false;
            PointerDown(view, 0f, 0f);
            BeginDrag(view);

            Drag(view, -50f, 50f);

            Assert.AreEqual(0f, ContentOf(view).anchoredPosition.x, 0.0001f);
            Assert.AreEqual(50f, ContentOf(view).anchoredPosition.y, 0.0001f);
        }

        [Test]
        public void Drag_WhenTheContentFits_DoesNotMove()
        {
            var view = CreateScrollView(new Vector2(200f, 200f), new Vector2(200f, 200f));
            PointerDown(view, 0f, 0f);
            BeginDrag(view);

            Drag(view, -50f, 50f);

            Assert.AreEqual(Vector2.zero, ContentOf(view).anchoredPosition);
            Assert.AreEqual(new Vector2(0f, 1f), view.NormalizedPosition.CurrentValue);
        }

        [Test]
        public void Drag_WithoutBeginDrag_DoesNotMove()
        {
            var view = CreateScrollView(new Vector2(200f, 200f), new Vector2(200f, 600f));
            PointerDown(view, 0f, 0f);

            Drag(view, 0f, 50f);

            Assert.AreEqual(0f, ContentOf(view).anchoredPosition.y, 0.0001f);
        }

        [Test]
        public void Drag_Clamped_StopsAtTheBound()
        {
            var view = CreateScrollView(new Vector2(200f, 200f), new Vector2(200f, 600f));
            view.MovementType = ScrollMovementType.Clamped;
            view.SetNormalizedPosition(new Vector2(0f, 0.05f));
            PointerDown(view, 0f, 0f);
            BeginDrag(view);

            Drag(view, 0f, 50f);

            Assert.AreEqual(400f, ContentOf(view).anchoredPosition.y, 0.0001f);
            Assert.AreEqual(0f, view.NormalizedPosition.CurrentValue.y, 0.0001f);
        }

        [Test]
        public void Drag_Elastic_OvershootsWithRubberBandAndStepsBackToTheBound()
        {
            var view = CreateScrollView(new Vector2(200f, 200f), new Vector2(200f, 600f));
            view.SetNormalizedPosition(new Vector2(0f, 0f));
            PointerDown(view, 0f, 0f);
            BeginDrag(view);

            Drag(view, 0f, 50f);

            Assert.AreEqual(424.18f, ContentOf(view).anchoredPosition.y, 0.5f);
            Assert.AreEqual(0f, view.NormalizedPosition.CurrentValue.y, 0.0001f);

            PointerUp(view);
            EndDrag(view);

            var previous = ContentOf(view).anchoredPosition.y;
            view.StepMovement(0.05f);
            Assert.Less(ContentOf(view).anchoredPosition.y, previous);

            for (var i = 0; i < 40; i++)
            {
                view.StepMovement(0.05f);
            }

            Assert.AreEqual(400f, ContentOf(view).anchoredPosition.y, 0.15f);
            Assert.AreEqual(Vector2.zero, view.Velocity);
        }

        [Test]
        public void Release_WithInertia_FlingsDecaysAndStops()
        {
            var view = CreateScrollView(new Vector2(200f, 200f), new Vector2(200f, 600f));
            PointerDown(view, 0f, 0f);
            BeginDrag(view);
            Drag(view, 0f, 30f);
            view.StepMovement(0.1f);

            Assert.AreEqual(300f, view.Velocity.y, 0.5f);

            PointerUp(view);
            EndDrag(view);
            view.StepMovement(0.1f);

            Assert.AreEqual(60f, ContentOf(view).anchoredPosition.y, 0.0001f);
            Assert.Less(view.Velocity.y, 300f);
            Assert.Greater(view.Velocity.y, 0f);

            for (var i = 0; i < 100; i++)
            {
                view.StepMovement(0.1f);
            }

            Assert.AreEqual(Vector2.zero, view.Velocity);

            var stopped = ContentOf(view).anchoredPosition.y;
            Assert.Greater(stopped, 150f);
            Assert.Less(stopped, 400f);

            view.StepMovement(0.1f);
            Assert.AreEqual(stopped, ContentOf(view).anchoredPosition.y, 0.0001f);
        }

        [Test]
        public void Release_WithoutInertia_DoesNotFling()
        {
            var view = CreateScrollView(new Vector2(200f, 200f), new Vector2(200f, 600f));
            view.Inertia = false;
            PointerDown(view, 0f, 0f);
            BeginDrag(view);
            Drag(view, 0f, 30f);
            view.StepMovement(0.1f);
            PointerUp(view);
            EndDrag(view);

            Assert.AreEqual(Vector2.zero, view.Velocity);

            view.StepMovement(0.1f);
            Assert.AreEqual(30f, ContentOf(view).anchoredPosition.y, 0.0001f);
        }

        [Test]
        public void Inertia_Clamped_ZeroesTheVelocityAtTheBound()
        {
            var view = CreateScrollView(new Vector2(200f, 200f), new Vector2(200f, 600f));
            view.MovementType = ScrollMovementType.Clamped;
            view.SetNormalizedPosition(new Vector2(0f, 0.05f));
            PointerDown(view, 0f, 0f);
            BeginDrag(view);
            Drag(view, 0f, 10f);
            view.StepMovement(0.1f);
            PointerUp(view);
            EndDrag(view);

            view.StepMovement(0.1f);
            Assert.AreEqual(400f, ContentOf(view).anchoredPosition.y, 0.0001f);

            view.StepMovement(0.1f);
            Assert.AreEqual(400f, ContentOf(view).anchoredPosition.y, 0.0001f);
            Assert.AreEqual(0f, view.Velocity.y, 0.0001f);
        }

        [Test]
        public void StopMovement_HaltsAnInertiaFling()
        {
            var view = CreateScrollView(new Vector2(200f, 200f), new Vector2(200f, 600f));
            PointerDown(view, 0f, 0f);
            BeginDrag(view);
            Drag(view, 0f, 30f);
            view.StepMovement(0.1f);
            PointerUp(view);
            EndDrag(view);
            view.StepMovement(0.1f);

            view.StopMovement();
            var stopped = ContentOf(view).anchoredPosition.y;
            view.StepMovement(0.1f);

            Assert.AreEqual(Vector2.zero, view.Velocity);
            Assert.AreEqual(stopped, ContentOf(view).anchoredPosition.y, 0.0001f);
        }

        [Test]
        public void Wheel_ScrollsByTheStepAndSensitivity()
        {
            var view = CreateScrollView(new Vector2(200f, 200f), new Vector2(200f, 600f));
            view.SetNormalizedPosition(new Vector2(0f, 0.5f));

            Scroll(view, 0f, 1f);
            Assert.AreEqual(160f, ContentOf(view).anchoredPosition.y, 0.0001f);

            Scroll(view, 0f, -1f);
            Assert.AreEqual(200f, ContentOf(view).anchoredPosition.y, 0.0001f);

            view.ScrollSensitivity = 2f;
            Scroll(view, 0f, -1f);
            Assert.AreEqual(280f, ContentOf(view).anchoredPosition.y, 0.0001f);
        }

        [Test]
        public void Wheel_StopsInertia()
        {
            var view = CreateScrollView(new Vector2(200f, 200f), new Vector2(200f, 600f));
            PointerDown(view, 0f, 0f);
            BeginDrag(view);
            Drag(view, 0f, 30f);
            view.StepMovement(0.1f);
            PointerUp(view);
            EndDrag(view);

            Scroll(view, 0f, -1f);

            Assert.AreEqual(Vector2.zero, view.Velocity);
            Assert.AreEqual(70f, ContentOf(view).anchoredPosition.y, 0.0001f);
        }

        [Test]
        public void Move_ScrollsAlongTheAxisAndFallsThroughAcrossIt()
        {
            var view = CreateScrollView(new Vector2(200f, 200f), new Vector2(200f, 600f));

            Move(view, MoveDirection.Down);
            Assert.AreEqual(40f, ContentOf(view).anchoredPosition.y, 0.0001f);

            Move(view, MoveDirection.Up);
            Assert.AreEqual(0f, ContentOf(view).anchoredPosition.y, 0.0001f);

            Move(view, MoveDirection.Left);
            Move(view, MoveDirection.Right);
            Assert.AreEqual(0f, ContentOf(view).anchoredPosition.x, 0.0001f);
        }

        [Test]
        public void PointerDown_WhileNotInteractable_DoesNotScroll()
        {
            var view = CreateScrollView(new Vector2(200f, 200f), new Vector2(200f, 600f));
            view.IsInteractable = false;

            PointerDown(view, 0f, 0f);
            BeginDrag(view);
            Drag(view, 0f, 50f);

            Assert.IsFalse(view.IsPressing);
            Assert.AreEqual(0f, ContentOf(view).anchoredPosition.y, 0.0001f);
        }

        [Test]
        public void Drag_AfterInputIsBlockedMidDrag_StopsAndFlingsNothing()
        {
            var group = CreateRefinedGroupParent();
            var view = CreateScrollView(new Vector2(200f, 200f), new Vector2(200f, 600f), group.transform);
            PointerDown(view, 0f, 0f);
            BeginDrag(view);
            Drag(view, 0f, 30f);
            view.StepMovement(0.1f);
            Assert.AreEqual(30f, ContentOf(view).anchoredPosition.y, 0.0001f);

            group.BlocksRaycasts = false;

            Assert.IsFalse(view.IsPressing);
            Assert.AreEqual(Vector2.zero, view.Velocity);

            Drag(view, 0f, 100f);
            Assert.AreEqual(30f, ContentOf(view).anchoredPosition.y, 0.0001f);

            PointerUp(view);
            EndDrag(view);
            view.StepMovement(0.1f);
            Assert.AreEqual(30f, ContentOf(view).anchoredPosition.y, 0.0001f);
        }

        [Test]
        public void Drag_AfterThePointerExits_IsCancelledWithoutInertia()
        {
            var view = CreateScrollView(new Vector2(200f, 200f), new Vector2(200f, 600f));
            PointerEnter(view);
            PointerDown(view, 0f, 0f);
            BeginDrag(view);
            Drag(view, 0f, 30f);
            view.StepMovement(0.1f);
            Assert.Greater(view.Velocity.y, 0f);

            PointerExit(view);

            Assert.AreEqual(Vector2.zero, view.Velocity);

            Drag(view, 0f, 100f);
            Assert.AreEqual(30f, ContentOf(view).anchoredPosition.y, 0.0001f);

            PointerUp(view);
            EndDrag(view);
            view.StepMovement(0.1f);
            Assert.AreEqual(30f, ContentOf(view).anchoredPosition.y, 0.0001f);
        }

        [Test]
        public void NestedDrag_TheAxisTheChildCannotScrollFlowsToTheParent()
        {
            var outer = CreateScrollView(new Vector2(200f, 200f), new Vector2(200f, 600f));
            var inner = CreateScrollView(new Vector2(200f, 200f), new Vector2(600f, 200f), ContentOf(outer).transform);
            PointerDown(inner, 0f, 0f);
            BeginDrag(inner);

            Drag(inner, -50f, 0f);
            Assert.AreEqual(-50f, ContentOf(inner).anchoredPosition.x, 0.0001f);
            Assert.AreEqual(0f, ContentOf(outer).anchoredPosition.y, 0.0001f);

            Drag(inner, -50f, 50f);
            Assert.AreEqual(50f, ContentOf(outer).anchoredPosition.y, 0.0001f);
            Assert.AreEqual(0f, ContentOf(inner).anchoredPosition.y, 0.0001f);
        }

        [Test]
        public void NestedDrag_ClampedPastTheBoundFlowsToTheParent()
        {
            var outer = CreateScrollView(new Vector2(200f, 200f), new Vector2(600f, 600f));
            var inner = CreateScrollView(new Vector2(200f, 200f), new Vector2(600f, 200f), ContentOf(outer).transform);
            inner.MovementType = ScrollMovementType.Clamped;
            inner.SetNormalizedPosition(new Vector2(1f, 1f));
            PointerDown(inner, 0f, 0f);
            BeginDrag(inner);

            Drag(inner, -50f, 0f);

            Assert.AreEqual(-400f, ContentOf(inner).anchoredPosition.x, 0.0001f);
            Assert.AreEqual(-50f, ContentOf(outer).anchoredPosition.x, 0.0001f);
        }

        [Test]
        public void NestedDrag_ElasticChildConsumesPastTheBoundItself()
        {
            var outer = CreateScrollView(new Vector2(200f, 200f), new Vector2(600f, 600f));
            var inner = CreateScrollView(new Vector2(200f, 200f), new Vector2(600f, 200f), ContentOf(outer).transform);
            inner.SetNormalizedPosition(new Vector2(1f, 1f));
            PointerDown(inner, 0f, 0f);
            BeginDrag(inner);

            Drag(inner, -50f, 0f);

            Assert.AreEqual(-424.18f, ContentOf(inner).anchoredPosition.x, 0.5f);
            Assert.AreEqual(0f, ContentOf(outer).anchoredPosition.x, 0.0001f);
        }

        [Test]
        public void Scrollbar_TheViewDrivesTheBarValueAndSize()
        {
            var view = CreateScrollView(new Vector2(200f, 200f), new Vector2(200f, 600f));
            var bar = CreateScrollbar(new Vector2(20f, 200f));
            var barValues = RecordBarValues(bar.Component);

            view.VerticalScrollbar = bar.Component;

            Assert.AreEqual(1f, bar.Component.Value.CurrentValue, 0.0001f);
            Assert.AreEqual(1f / 3f, bar.Component.Size, 0.0001f);
            Assert.AreEqual(new[] { 1f }, barValues);

            view.SetNormalizedPosition(new Vector2(0f, 0.5f));

            Assert.AreEqual(0.5f, bar.Component.Value.CurrentValue, 0.0001f);
            Assert.AreEqual(new[] { 1f, 0.5f }, barValues);
        }

        [Test]
        public void Scrollbar_DraggingTheBarDrivesTheView()
        {
            var view = CreateScrollView(new Vector2(200f, 200f), new Vector2(200f, 600f));
            var bar = CreateScrollbar(new Vector2(20f, 200f));
            view.VerticalScrollbar = bar.Component;
            var positions = RecordPositions(view);

            bar.Component.SetValue(0.25f);

            Assert.AreEqual(0.25f, view.NormalizedPosition.CurrentValue.y, 0.0001f);
            Assert.AreEqual(300f, ContentOf(view).anchoredPosition.y, 0.0001f);
            Assert.AreEqual(new[] { new Vector2(0f, 0.25f) }, positions);
        }

        private RefinedScrollView CreateScrollView(Vector2 viewSize, Vector2 contentSize)
        {
            return CreateScrollView(viewSize, contentSize, null);
        }

        private RefinedScrollView CreateScrollView(Vector2 viewSize, Vector2 contentSize, Transform parent)
        {
            var viewportObject = new GameObject("Viewport", typeof(RectTransform));

            if (parent == null)
            {
                _roots.Add(viewportObject);
            }
            else
            {
                viewportObject.transform.SetParent(parent);
            }

            var viewport = (RectTransform)viewportObject.transform;
            viewport.sizeDelta = viewSize;

            var contentObject = new GameObject("Content", typeof(RectTransform));
            contentObject.transform.SetParent(viewport);
            var content = (RectTransform)contentObject.transform;
            content.sizeDelta = contentSize;

            var view = viewportObject.AddComponent<RefinedScrollView>();
            view.Viewport = viewport;
            view.Content = content;
            return view;
        }

        private (RefinedScrollbar Component, RectTransform Handle) CreateScrollbar(Vector2 trackSize)
        {
            var trackObject = new GameObject("Scrollbar", typeof(RectTransform));
            _roots.Add(trackObject);
            var track = (RectTransform)trackObject.transform;
            track.sizeDelta = trackSize;

            var handleObject = new GameObject("Handle", typeof(RectTransform));
            handleObject.transform.SetParent(track);
            var handle = (RectTransform)handleObject.transform;
            handle.sizeDelta = new Vector2(20f, 20f);

            var bar = trackObject.AddComponent<RefinedScrollbar>();
            bar.Direction = SliderDirection.BottomToTop;
            bar.HandleRect = handle;
            return (bar, handle);
        }

        private RefinedGroup CreateRefinedGroupParent()
        {
            var gameObject = new GameObject("RefinedGroup");
            _roots.Add(gameObject);
            return gameObject.AddComponent<RefinedGroup>();
        }

        private static RectTransform ContentOf(RefinedScrollView view)
        {
            return view.Content;
        }

        private static List<Vector2> RecordPositions(RefinedScrollView view)
        {
            var positions = new List<Vector2>();
            view.NormalizedPosition.Skip(1).Subscribe(positions.Add);
            return positions;
        }

        private static List<float> RecordBarValues(RefinedScrollbar bar)
        {
            var values = new List<float>();
            bar.Value.Skip(1).Subscribe(values.Add);
            return values;
        }

        private void PointerEnter(RefinedScrollView view)
        {
            ((IPointerEnterHandler)view).OnPointerEnter(new PointerEventData(null) { position = _lastPointerPosition });
        }

        private void PointerExit(RefinedScrollView view)
        {
            ((IPointerExitHandler)view).OnPointerExit(new PointerEventData(null) { position = _lastPointerPosition });
        }

        private void PointerDown(RefinedScrollView view, float x, float y)
        {
            _lastPointerPosition = new Vector2(x, y);
            ((IPointerDownHandler)view).OnPointerDown(new PointerEventData(null) { position = _lastPointerPosition });
        }

        private void BeginDrag(RefinedScrollView view)
        {
            ((IBeginDragHandler)view).OnBeginDrag(new PointerEventData(null) { position = _lastPointerPosition });
        }

        private void Drag(RefinedScrollView view, float x, float y)
        {
            var position = new Vector2(x, y);
            var delta = position - _lastPointerPosition;
            _lastPointerPosition = position;
            ((IDragHandler)view).OnDrag(new PointerEventData(null) { position = position, delta = delta });
        }

        private void PointerUp(RefinedScrollView view)
        {
            ((IPointerUpHandler)view).OnPointerUp(new PointerEventData(null) { position = _lastPointerPosition });
        }

        private void EndDrag(RefinedScrollView view)
        {
            ((IEndDragHandler)view).OnEndDrag(new PointerEventData(null) { position = _lastPointerPosition });
        }

        private static void Scroll(RefinedScrollView view, float x, float y)
        {
            ((IScrollHandler)view).OnScroll(new PointerEventData(null) { scrollDelta = new Vector2(x, y) });
        }

        private static void Move(RefinedScrollView view, MoveDirection direction)
        {
            ((IMoveHandler)view).OnMove(new AxisEventData(null) { moveDir = direction });
        }
    }
}
