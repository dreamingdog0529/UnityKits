using System.Collections;
using NUnit.Framework;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;

namespace UnityKits.RefinedUGUI.Tests
{
    public class PressableAnimatorDriverFocusTests
    {
        [UnityTest]
        public IEnumerator Select_MovesAnimatorToFocusedState()
        {
            var gameObject = new GameObject("Button");
            var animator = gameObject.AddComponent<Animator>();
            animator.runtimeAnimatorController = CreateController();
            var button = gameObject.AddComponent<RefinedButton>();
            gameObject.AddComponent<PressableAnimatorDriver>();

            yield return null;

            ((ISelectHandler)button).OnSelect(new BaseEventData(null));

            Assert.IsTrue(WaitForState(animator, "FocusedState"), "Animator did not move to FocusedState.");
            Object.Destroy(gameObject);
        }

        [UnityTest]
        public IEnumerator Deselect_ReturnsAnimatorToIdleState()
        {
            var gameObject = new GameObject("Button");
            var animator = gameObject.AddComponent<Animator>();
            animator.runtimeAnimatorController = CreateController();
            var button = gameObject.AddComponent<RefinedButton>();
            gameObject.AddComponent<PressableAnimatorDriver>();

            yield return null;

            ((ISelectHandler)button).OnSelect(new BaseEventData(null));
            Assert.IsTrue(WaitForState(animator, "FocusedState"), "Animator did not move to FocusedState.");

            ((IDeselectHandler)button).OnDeselect(new BaseEventData(null));

            Assert.IsTrue(WaitForState(animator, "Idle"), "Animator did not return to Idle.");
            Object.Destroy(gameObject);
        }

        private static bool WaitForState(Animator animator, string stateName)
        {
            for (var i = 0; i < 10; i++)
            {
                animator.Update(0.1f);
                if (animator.GetCurrentAnimatorStateInfo(0).IsName(stateName))
                    return true;
            }

            return false;
        }

        private static AnimatorController CreateController()
        {
            var controller = new AnimatorController();
            controller.AddLayer("Base Layer");
            controller.AddParameter("Focused", AnimatorControllerParameterType.Trigger);
            controller.AddParameter("Unfocused", AnimatorControllerParameterType.Trigger);
            var stateMachine = controller.layers[0].stateMachine;
            var idleState = stateMachine.AddState("Idle");
            var focusedState = stateMachine.AddState("FocusedState");
            stateMachine.defaultState = idleState;

            var toFocused = idleState.AddTransition(focusedState);
            toFocused.AddCondition(AnimatorConditionMode.If, 0f, "Focused");
            toFocused.hasExitTime = false;
            toFocused.duration = 0f;

            var toIdle = focusedState.AddTransition(idleState);
            toIdle.AddCondition(AnimatorConditionMode.If, 0f, "Unfocused");
            toIdle.hasExitTime = false;
            toIdle.duration = 0f;

            return controller;
        }
    }
}
