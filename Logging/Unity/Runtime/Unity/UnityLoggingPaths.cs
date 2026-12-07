using System.IO;
using UnityEngine;

namespace UnityKits.Logging.Unity
{
    public static class UnityLoggingPaths
    {
        public const string DefaultLogDirectoryName = "Logs";

        public static string DefaultLogDirectory =>
            Path.Combine(Application.persistentDataPath, DefaultLogDirectoryName);
    }
}
