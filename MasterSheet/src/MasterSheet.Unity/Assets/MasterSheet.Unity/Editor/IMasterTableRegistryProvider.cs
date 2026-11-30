using System.Collections.Generic;
using MasterMemory;
using MasterMemory.Validation;
using MasterSheet.Core;

namespace MasterSheet.Unity.Editor
{
    public interface IMasterTableRegistryProvider
    {
        IReadOnlyDictionary<string, MasterRegistry> GetRegistriesByNamespace();

        DatabaseBuilderBase CreateBuilder();

        ValidateResult Validate(byte[] binary);
    }
}
