using UnityEngine;
using UnityEngine.EventSystems;

namespace RefinedUGUI
{
    public class PressableAnimatorDriver : MonoBehaviour
    {
        private static readonly int PressedAnimatorTrigger = Animator.StringToHash("Pressed");
        private static readonly int ReleasedAnimatorTrigger = Animator.StringToHash("Released");
        private static readonly int ClickedAnimatorTrigger = Animator.StringToHash("Clicked");
        private static readonly int EnteredAnimatorTrigger = Animator.StringToHash("Entered");
        private static readonly int ExitedAnimatorTrigger = Animator.StringToHash("Exited");

        [SerializeField]
        private Pressable _pressable;

        [SerializeField]
        private Animator _animator;

        private void Awake()
        {
            if (_pressable == null)
                _pressable = GetComponent<Pressable>();
            if (_animator == null)
                _animator = GetComponent<Animator>();
        }

        private void OnEnable()
        {
            if (_pressable == null)
                return;

            _pressable.Pressed += OnPressed;
            _pressable.Released += OnReleased;
            _pressable.Clicked += OnClicked;
            _pressable.Entered += OnEntered;
            _pressable.Exited += OnExited;
        }

        private void OnDisable()
        {
            if (_pressable == null)
                return;

            _pressable.Pressed -= OnPressed;
            _pressable.Released -= OnReleased;
            _pressable.Clicked -= OnClicked;
            _pressable.Entered -= OnEntered;
            _pressable.Exited -= OnExited;
        }

        private void OnPressed(PointerEventData eventData)
        {
            _animator?.SetTrigger(PressedAnimatorTrigger);
        }

        private void OnReleased(PointerEventData eventData)
        {
            _animator?.SetTrigger(ReleasedAnimatorTrigger);
        }

        private void OnClicked(PointerEventData eventData)
        {
            _animator?.SetTrigger(ClickedAnimatorTrigger);
        }

        private void OnEntered(PointerEventData eventData)
        {
            _animator?.SetTrigger(EnteredAnimatorTrigger);
        }

        private void OnExited(PointerEventData eventData)
        {
            _animator?.SetTrigger(ExitedAnimatorTrigger);
        }
    }
}
