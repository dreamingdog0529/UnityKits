using System.Collections.Generic;
using UnityEngine.UIElements;

namespace UnityKits.UI.Testing
{
    public interface IUiLayoutScanner
    {
        string Name { get; }

        void Scan(VisualElement root, UiLayoutScanOptions options, List<UiLayoutViolation> violations);
    }
}
