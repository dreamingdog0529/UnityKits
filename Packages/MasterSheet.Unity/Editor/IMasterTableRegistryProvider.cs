using System.Collections.Generic;
using MasterMemory;
using MasterMemory.Validation;
using UnityKits.MasterSheet.Core;

namespace UnityKits.MasterSheet.Unity.Editor
{
    public interface IMasterTableRegistryProvider
    {
        IReadOnlyDictionary<string, MasterRegistry> GetRegistriesByNamespace();

        DatabaseBuilderBase CreateBuilder();

        ValidateResult Validate(byte[] binary);
    }
}
