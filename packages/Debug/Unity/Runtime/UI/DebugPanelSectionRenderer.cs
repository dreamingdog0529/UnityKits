using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using UnityKits.Debug.Signals;

namespace UnityKits.Debug.UI
{
    internal sealed class DebugPanelSectionRenderer
    {
        private const string SelectedClassName = "unitykits-debug-panel__section-item--selected";
        private const string ErrorItemClassName = "unitykits-debug-panel__section-item--error";
        private const string ErrorTextClassName = "unitykits-debug-panel__section-text--error";

        private readonly DebugPanelUiFactory _uiFactory;
        private readonly VisualElement _sectionList;
        private readonly Label _sectionText;
        private readonly List<Button> _sectionButtons = new();
        private IReadOnlyList<SignalSectionSnapshot> _sections = Array.Empty<SignalSectionSnapshot>();
        private string? _selectedSectionName;

        public DebugPanelSectionRenderer(DebugPanelUiFactory uiFactory, VisualElement sectionList, Label sectionText)
        {
            _uiFactory = uiFactory;
            _sectionList = sectionList;
            _sectionText = sectionText;
        }

        public string DisplayedText => _sectionText.text ?? string.Empty;

        public Color DisplayedTextColor =>
            _sectionText.ClassListContains(ErrorTextClassName)
                ? DebugPanelUiFactory.ErrorTextColor
                : DebugPanelUiFactory.DefaultTextColor;

        public void Render(IReadOnlyList<SignalSectionSnapshot> sections)
        {
            _sections = sections;
            _sectionList.Clear();
            _sectionButtons.Clear();

            for (var i = 0; i < sections.Count; i++)
            {
                var section = sections[i];
                var button = (Button)DebugPanelUiFactory.CloneInto(_uiFactory.SectionItemTemplate, _sectionList);
                button.name = "Button_" + section.Name;
                button.text = section.Name;
                button.EnableInClassList(ErrorItemClassName, section.IsError);
                button.clicked += () =>
                {
                    _selectedSectionName = section.Name;
                    UpdateSelectedText();
                };
                _sectionButtons.Add(button);
            }

            UpdateSelectedText();
        }

        private void UpdateSelectedText()
        {
            if (_sections.Count == 0)
            {
                _selectedSectionName = null;
                _sectionText.text = string.Empty;
                _sectionText.EnableInClassList(ErrorTextClassName, false);
                return;
            }

            var selected = FindSelectedSection();
            _selectedSectionName = selected.Name;
            _sectionText.text = DebugPanelFormatter.FormatSection(selected);
            _sectionText.EnableInClassList(ErrorTextClassName, selected.IsError);

            for (var i = 0; i < _sectionButtons.Count && i < _sections.Count; i++)
            {
                var isSelected = string.Equals(_sections[i].Name, _selectedSectionName, StringComparison.Ordinal);
                _sectionButtons[i].EnableInClassList(SelectedClassName, isSelected);
            }
        }

        private SignalSectionSnapshot FindSelectedSection()
        {
            if (_selectedSectionName is not null)
            {
                for (var i = 0; i < _sections.Count; i++)
                {
                    if (string.Equals(_sections[i].Name, _selectedSectionName, StringComparison.Ordinal))
                    {
                        return _sections[i];
                    }
                }
            }

            return _sections[0];
        }
    }
}
