using System.Collections.Generic;
using UnityEngine;

namespace UnityKits.Graphics
{
    internal interface IGraphicsDisplaySource
    {
        int CurrentWidth { get; }

        int CurrentHeight { get; }

        bool IsFullScreen { get; }

        IReadOnlyList<Resolution> AvailableResolutions { get; }
    }
}
