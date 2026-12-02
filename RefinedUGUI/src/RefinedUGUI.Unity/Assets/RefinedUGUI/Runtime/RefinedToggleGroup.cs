using System;
using System.Collections.Generic;
using R3;
using UnityEngine;

namespace UnityKits.RefinedUGUI
{
    public class RefinedToggleGroup : MonoBehaviour
    {
        [SerializeField]
        private bool _allowEmptySelection;

        private readonly List<RefinedToggle> _members = new();

        private RefinedToggle _selectedToggle;

        private readonly ReactiveProperty<RefinedToggle> _selectedToggleState = new(null);

        public ReadOnlyReactiveProperty<RefinedToggle> SelectedToggleState => _selectedToggleState;

        public bool AllowEmptySelection
        {
            get => _allowEmptySelection;
            set => _allowEmptySelection = value;
        }

        public RefinedToggle SelectedToggle => _selectedToggle;

        public IReadOnlyList<RefinedToggle> Members => _members;

        public void Select(RefinedToggle toggle)
        {
            if (toggle == null)
                throw new ArgumentNullException(nameof(toggle));
            if (!_members.Contains(toggle))
                throw new ArgumentException("The toggle is not a member of this group.", nameof(toggle));

            if (_selectedToggle == toggle)
                return;

            var previous = _selectedToggle;
            _selectedToggle = toggle;
            if (previous != null)
            {
                previous.ApplyIsOn(false);
            }
            toggle.ApplyIsOn(true);
            _selectedToggleState.Value = toggle;
        }

        public void ClearSelection()
        {
            if (_selectedToggle == null)
                return;
            if (!_allowEmptySelection)
                return;

            var previous = _selectedToggle;
            _selectedToggle = null;
            previous.ApplyIsOn(false);
            _selectedToggleState.Value = null;
        }

        internal void Register(RefinedToggle toggle)
        {
            if (_members.Contains(toggle))
                return;

            _members.Add(toggle);

            if (toggle.IsOn)
            {
                Select(toggle);
            }
        }

        internal void Unregister(RefinedToggle toggle)
        {
            if (!_members.Remove(toggle))
                return;

            if (_selectedToggle == toggle)
            {
                _selectedToggle = null;
                _selectedToggleState.Value = null;
            }
        }

#pragma warning disable UNT0021 // Unity メッセージは private でも呼ばれ、protected 化は継承面の公開 API を広げ、派生側の同名メッセージと衝突し得るため private のままにする
        private void OnEnable()
        {
            RefinedStructure.NotifyNearest(transform, false);
        }
#pragma warning restore UNT0021

#pragma warning disable UNT0021 // Unity メッセージは private でも呼ばれ、protected 化は継承面の公開 API を広げ、派生側の同名メッセージと衝突し得るため private のままにする
        private void OnDisable()
        {
            RefinedStructure.NotifyNearest(transform, false);
        }
#pragma warning restore UNT0021

#pragma warning disable UNT0021 // Unity メッセージは private でも呼ばれ、protected 化は継承面の公開 API を広げ、派生側の同名メッセージと衝突し得るため private のままにする
        private void OnDestroy()
        {
            RefinedStructure.NotifyNearest(transform, true);
            _selectedToggleState.Dispose();
        }
#pragma warning restore UNT0021
    }
}
