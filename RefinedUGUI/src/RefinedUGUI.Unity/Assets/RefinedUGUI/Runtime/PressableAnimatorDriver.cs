using UnityEngine;
using UnityEngine.EventSystems;

namespace RefinedUGUI
{
    public class PressableAnimatorDriver : MonoBehaviour
    {
        private static readonly int _pressedAnimatorTrigger = Animator.StringToHash("Pressed");
        private static readonly int _releasedAnimatorTrigger = Animator.StringToHash("Released");
        private static readonly int _clickedAnimatorTrigger = Animator.StringToHash("Clicked");
        private static readonly int _enteredAnimatorTrigger = Animator.StringToHash("Entered");
        private static readonly int _exitedAnimatorTrigger = Animator.StringToHash("Exited");

        [SerializeField]
        private Pressable _pressable;

        [SerializeField]
        private Animator _animator;

        protected void Awake()
        {
#pragma warning disable UNT0039 // [SerializeField] の割り当てが優先で、同一オブジェクトからの取得は代替手段のため RequireComponent は使わない
            if (_pressable == null)
                _pressable = GetComponent<Pressable>();
            if (_animator == null)
                _animator = GetComponent<Animator>();
#pragma warning restore UNT0039
        }

        protected void OnEnable()
        {
            if (_pressable == null)
                return;

            _pressable.Pressed += OnPressed;
            _pressable.Released += OnReleased;
            _pressable.Clicked += OnClicked;
            _pressable.Entered += OnEntered;
            _pressable.Exited += OnExited;
        }

        protected void OnDisable()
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
            if (_animator != null)
            {
                _animator.SetTrigger(_pressedAnimatorTrigger);
            }
        }

        private void OnReleased(PointerEventData eventData)
        {
            if (_animator != null)
            {
                _animator.SetTrigger(_releasedAnimatorTrigger);
            }
        }

        private void OnClicked(PointerEventData eventData)
        {
            if (_animator != null)
            {
                _animator.SetTrigger(_clickedAnimatorTrigger);
            }
        }

        private void OnEntered(PointerEventData eventData)
        {
            if (_animator != null)
            {
                _animator.SetTrigger(_enteredAnimatorTrigger);
            }
        }

        private void OnExited(PointerEventData eventData)
        {
            if (_animator != null)
            {
                _animator.SetTrigger(_exitedAnimatorTrigger);
            }
        }
    }
}
