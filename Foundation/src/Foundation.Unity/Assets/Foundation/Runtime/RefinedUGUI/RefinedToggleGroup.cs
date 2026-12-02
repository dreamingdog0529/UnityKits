using System;
using System.Collections.Generic;
using UnityEngine;

namespace RefinedUGUI
{
    public class RefinedToggleGroup : MonoBehaviour
    {
        [SerializeField]
        private bool _allowEmptySelection;

        private readonly List<RefinedToggle> _members = new();

        private RefinedToggle _selectedToggle;

        public event Action<RefinedToggle> SelectionChanged;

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
            SelectionChanged?.Invoke(toggle);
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
            SelectionChanged?.Invoke(null);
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
                SelectionChanged?.Invoke(null);
            }
        }
    }
}
