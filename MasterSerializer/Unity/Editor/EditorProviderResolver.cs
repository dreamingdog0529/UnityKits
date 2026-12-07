using System;
using System.Linq;
using UnityEditor;

namespace UnityKits.MasterSerializer.Editor
{
    internal static class EditorProviderResolver
    {
        public static IMasterTableRegistryProvider Resolve()
        {
            var providerTypes = TypeCache
                .GetTypesDerivedFrom<IMasterTableRegistryProvider>()
                .Where(t => !t.IsAbstract && !t.IsInterface)
                .OrderBy(t => t.FullName, StringComparer.Ordinal)
                .ToArray();

            if (providerTypes.Length == 0)
            {
                throw new InvalidOperationException(
                    $"No implementation of {nameof(IMasterTableRegistryProvider)} was found."
                );
            }

            if (providerTypes.Length > 1)
            {
                var names = string.Join(", ", providerTypes.Select(t => t.FullName ?? t.Name));
                throw new InvalidOperationException(
                    $"Multiple implementations of {nameof(IMasterTableRegistryProvider)} were found ({providerTypes.Length}). Exactly one implementation is allowed: {names}"
                );
            }

            return (IMasterTableRegistryProvider)Activator.CreateInstance(providerTypes[0]);
        }

        public static IGoogleSheetsEditorBackend ResolveGoogleSheetsBackend()
        {
            var backendTypes = TypeCache
                .GetTypesDerivedFrom<IGoogleSheetsEditorBackend>()
                .Where(t => !t.IsAbstract && !t.IsInterface)
                .ToArray();

            if (backendTypes.Length == 0)
            {
                throw new InvalidOperationException(
                    "Google Sheets backend is not enabled. Install UnityKits.MasterSerializer.GoogleSheets and define the 'UNITYKITS_MASTERSERIALIZER_GOOGLE_SHEETS' Scripting Define Symbol."
                );
            }

            return (IGoogleSheetsEditorBackend)Activator.CreateInstance(backendTypes[0]);
        }
    }
}
