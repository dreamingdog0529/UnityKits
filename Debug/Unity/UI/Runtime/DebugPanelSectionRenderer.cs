using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityKits.Debug.UI
{
    internal sealed class DebugPanelSectionRenderer
    {
        private readonly DebugPanelUiFactory _uiFactory;
        private readonly VisualElement _sectionList;
        private readonly Label _sectionText;
        private IReadOnlyList<DebugSectionSnapshot> _sections = Array.Empty<DebugSectionSnapshot>();
        private string? _selectedSectionName;

        public DebugPanelSectionRenderer(DebugPanelUiFactory uiFactory, VisualElement sectionList, Label sectionText)
        {
            _uiFactory = uiFactory;
            _sectionList = sectionList;
            _sectionText = sectionText;
        }

        public string DisplayedText => _sectionText.text ?? string.Empty;

        public Color DisplayedTextColor => _sectionText.style.color.value;

        public void Render(IReadOnlyList<DebugSectionSnapshot> sections)
        {
            _sections = sections;
            _sectionList.Clear();

            for (var i = 0; i < sections.Count; i++)
            {
                var section = sections[i];
                var buttonColor = section.IsError ? DebugPanelUiFactory.ErrorButtonBackgroundColor : DebugPanelUiFactory.ButtonBackgroundColor;
                var button = _uiFactory.CreateButton(
                    section.Name,
                    () =>
                    {
                        _selectedSectionName = section.Name;
                        UpdateSelectedText();
                    },
                    buttonColor
                );
                button.style.flexGrow = 0f;
                button.style.marginBottom = 8f;
                _sectionList.Add(button);
            }

            UpdateSelectedText();
        }

        private void UpdateSelectedText()
        {
            if (_sections.Count == 0)
            {
                _selectedSectionName = null;
                _sectionText.text = string.Empty;
                _sectionText.style.color = DebugPanelUiFactory.DefaultTextColor;
                return;
            }

            var selected = FindSelectedSection();
            _selectedSectionName = selected.Name;
            _sectionText.text = DebugPanelFormatter.FormatSection(selected);
            _sectionText.style.color = selected.IsError ? DebugPanelUiFactory.ErrorTextColor : DebugPanelUiFactory.DefaultTextColor;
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
