using System;
using System.Collections.Generic;
using MasterMemory;

namespace MasterSerializer.Unity.Editor
{
    public interface IMasterTableRegistryProvider
    {
        IReadOnlyList<IMasterRegistry> GetRegistries();

        DatabaseBuilderBase CreateDatabaseBuilder();

        void ValidateBinary(ReadOnlyMemory<byte> binary);
    }
}
