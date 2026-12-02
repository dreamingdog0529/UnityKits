using System.Collections;
using NUnit.Framework;
using R3;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;

namespace UnityKits.RefinedUGUI.Tests
{
    public class PressableAnimatorDriverTests
    {
        [UnityTest]
        public IEnumerator Press_MovesAnimatorToPressedState()
        {
            var gameObject = new GameObject("Button");
            var animator = gameObject.AddComponent<Animator>();
            animator.runtimeAnimatorController = CreateController();
            var button = gameObject.AddComponent<RefinedButton>();
            gameObject.AddComponent<PressableAnimatorDriver>();

            yield return null;

            var eventData = new PointerEventData(null);
            ((IPointerEnterHandler)button).OnPointerEnter(eventData);
            ((IPointerDownHandler)button).OnPointerDown(eventData);

            var moved = false;
            for (var i = 0; i < 10 && !moved; i++)
            {
                animator.Update(0.1f);
                moved = animator.GetCurrentAnimatorStateInfo(0).IsName("PressedState");
                if (!moved)
                    yield return null;
            }

            Assert.IsTrue(moved, "Animator did not move to PressedState.");
            Object.Destroy(gameObject);
        }

        [UnityTest]
        public IEnumerator ButtonWithoutDriver_StillFiresClick()
        {
            var gameObject = new GameObject("Button");
            var button = gameObject.AddComponent<RefinedButton>();
            var clicked = 0;
            button.Clicked.Subscribe(_ => clicked++);

            yield return null;

            var eventData = new PointerEventData(null);
            ((IPointerEnterHandler)button).OnPointerEnter(eventData);
            ((IPointerDownHandler)button).OnPointerDown(eventData);
            ((IPointerUpHandler)button).OnPointerUp(eventData);

            Assert.AreEqual(1, clicked);
            Object.Destroy(gameObject);
        }

        private static AnimatorController CreateController()
        {
            var controller = new AnimatorController();
            controller.AddLayer("Base Layer");
            controller.AddParameter("Pressed", AnimatorControllerParameterType.Trigger);
            var stateMachine = controller.layers[0].stateMachine;
            var idleState = stateMachine.AddState("Idle");
            var pressedState = stateMachine.AddState("PressedState");
            stateMachine.defaultState = idleState;
            var transition = idleState.AddTransition(pressedState);
            transition.AddCondition(AnimatorConditionMode.If, 0f, "Pressed");
            transition.hasExitTime = false;
            transition.duration = 0f;
            return controller;
        }
    }
}
