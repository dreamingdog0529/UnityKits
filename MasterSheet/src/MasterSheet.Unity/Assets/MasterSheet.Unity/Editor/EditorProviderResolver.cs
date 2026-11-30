using System;
using System.Linq;
using UnityEditor;

namespace MasterSheet.Unity.Editor
{
    public static class EditorProviderResolver
    {
        public static IMasterTableRegistryProvider Resolve()
        {
            var providerType = TypeCache
                .GetTypesDerivedFrom<IMasterTableRegistryProvider>()
                .FirstOrDefault(t => !t.IsAbstract && !t.IsInterface);
            if (providerType == null)
            {
                throw new InvalidOperationException(
                    $"No implementation of {nameof(IMasterTableRegistryProvider)} was found."
                );
            }

            return (IMasterTableRegistryProvider)Activator.CreateInstance(providerType);
        }
    }
}
