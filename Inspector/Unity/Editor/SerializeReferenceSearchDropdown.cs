using System;
using System.Collections.Generic;
using UnityEditor.IMGUI.Controls;
using UnityEngine;

namespace UnityKits.Inspector.Editor
{
    internal sealed class SerializeReferenceSearchDropdown : AdvancedDropdown
    {
        private const string DefaultTitle = "Select Type";
        private const float MinimumWidth = 260f;
        private const float MinimumHeight = 280f;

        private sealed class TypeDropdownItem : AdvancedDropdownItem
        {
            public TypeDropdownItem(string name, Type candidateType)
                : base(name)
            {
                CandidateType = candidateType;
            }

            public Type CandidateType { get; }
        }

        private readonly string _title;
        private readonly IReadOnlyList<SerializeReferenceTypeCandidate> _candidates;
        private readonly Action<Type> _onSelected;

        public SerializeReferenceSearchDropdown(
            AdvancedDropdownState state,
            string title,
            IReadOnlyList<SerializeReferenceTypeCandidate> candidates,
            Action<Type> onSelected
        )
            : base(state)
        {
            _title = string.IsNullOrWhiteSpace(title) ? DefaultTitle : title;
            _candidates = candidates ?? Array.Empty<SerializeReferenceTypeCandidate>();
            _onSelected = onSelected;
            minimumSize = new Vector2(MinimumWidth, MinimumHeight);
        }

        protected override AdvancedDropdownItem BuildRoot()
        {
            var root = new AdvancedDropdownItem(_title);
            var groupFolders = new Dictionary<string, AdvancedDropdownItem>(StringComparer.Ordinal);
            var distinctCategories = CountDistinctCategories(_candidates);
            var useCategoryFolders = distinctCategories > 1;

            for (var i = 0; i < _candidates.Count; i++)
            {
                var candidate = _candidates[i];
                if (candidate.IsNullOption)
                {
                    root.AddChild(new TypeDropdownItem(candidate.DisplayName, null));
                    continue;
                }

                var leaf = new TypeDropdownItem(candidate.DisplayName, candidate.Type);
                if (!useCategoryFolders || string.IsNullOrEmpty(candidate.Category))
                {
                    root.AddChild(leaf);
                    continue;
                }

                if (!groupFolders.TryGetValue(candidate.Category, out var folder))
                {
                    folder = new AdvancedDropdownItem(candidate.Category);
                    groupFolders.Add(candidate.Category, folder);
                    root.AddChild(folder);
                }

                folder.AddChild(leaf);
            }

            return root;
        }

        protected override void ItemSelected(AdvancedDropdownItem item)
        {
            if (item is TypeDropdownItem typeItem)
            {
                _onSelected?.Invoke(typeItem.CandidateType);
            }
        }

        private static int CountDistinctCategories(IReadOnlyList<SerializeReferenceTypeCandidate> candidates)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < candidates.Count; i++)
            {
                var candidate = candidates[i];
                if (!candidate.IsNullOption && !string.IsNullOrEmpty(candidate.Category))
                {
                    seen.Add(candidate.Category);
                }
            }

            return seen.Count;
        }
    }
}
