using UnityEngine;

namespace UnityKits.UI.Testing
{
    public readonly struct UiLayoutViolation
    {
        public UiLayoutViolation(
            string scannerName,
            string elementPath,
            string message,
            Rect actualBounds,
            Rect referenceBounds
        )
        {
            ScannerName = scannerName;
            ElementPath = elementPath;
            Message = message;
            ActualBounds = actualBounds;
            ReferenceBounds = referenceBounds;
        }

        public string ScannerName { get; }

        public string ElementPath { get; }

        public string Message { get; }

        public Rect ActualBounds { get; }

        public Rect ReferenceBounds { get; }

        public override string ToString()
        {
            return $"[{ScannerName}] {ElementPath}: {Message}";
        }
    }
}
