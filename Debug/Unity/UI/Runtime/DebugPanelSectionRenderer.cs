using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace UnityKits.Debug.UI
{
    internal sealed class DebugPanelSectionRenderer
    {
        private readonly DebugPanelUiFactory _uiFactory;
        private readonly Transform _sectionList;
        private readonly TextMeshProUGUI _sectionText;
        private IReadOnlyList<DebugSectionSnapshot> _sections = Array.Empty<DebugSectionSnapshot>();
        private string? _selectedSectionName;

        public DebugPanelSectionRenderer(DebugPanelUiFactory uiFactory, Transform sectionList, TextMeshProUGUI sectionText)
        {
            _uiFactory = uiFactory;
            _sectionList = sectionList;
            _sectionText = sectionText;
        }

        public string DisplayedText => _sectionText != null ? _sectionText.text : string.Empty;

        public Color DisplayedTextColor => _sectionText != null ? _sectionText.color : DebugPanelUiFactory.DefaultTextColor;

        public void Render(IReadOnlyList<DebugSectionSnapshot> sections)
        {
            _sections = sections;
            DebugPanelUiFactory.ClearChildren(_sectionList);

            for (var i = 0; i < sections.Count; i++)
            {
                var section = sections[i];
                var buttonColor = section.IsError ? DebugPanelUiFactory.ErrorButtonBackgroundColor : DebugPanelUiFactory.ButtonBackgroundColor;
                _uiFactory.CreateButton(
                    _sectionList,
                    section.Name,
                    () =>
                    {
                        _selectedSectionName = section.Name;
                        UpdateSelectedText();
                    },
                    buttonColor
                );
            }

            UpdateSelectedText();
        }

        private void UpdateSelectedText()
        {
            if (_sections.Count == 0)
            {
                _selectedSectionName = null;
                _sectionText.text = string.Empty;
                _sectionText.color = DebugPanelUiFactory.DefaultTextColor;
                return;
            }

            var selected = FindSelectedSection();
            _selectedSectionName = selected.Name;
            _sectionText.text = DebugPanelFormatter.FormatSection(selected);
            _sectionText.color = selected.IsError ? DebugPanelUiFactory.ErrorTextColor : DebugPanelUiFactory.DefaultTextColor;
        }

        private DebugSectionSnapshot FindSelectedSection()
        {
            if (_selectedSectionName is not null)
            {
                for (var i = 0; i < _sections.Count; i++)
                {
                    if (string.Equals(_sections[i].Name, _selectedSectionName, StringComparison.Ordinal))
                        return _sections[i];
                }
            }

            return _sections[0];
        }
    }
}
