using System;
using System.Collections.Generic;
using System.Linq;

namespace MasterSheet.Core;

public sealed class MasterRegistry
{
    readonly List<MasterTableBinding> bindings;

    public MasterRegistry(IEnumerable<MasterTableBinding> bindings)
    {
        this.bindings = bindings?.ToList() ?? throw new ArgumentNullException(nameof(bindings));
    }

    public IReadOnlyList<MasterTableBinding> Bindings => bindings;

    public IReadOnlyList<MasterSchema> Schemas => bindings.Select(b => b.Schema).ToList();

    public MasterTableBinding this[string tableName]
    {
        get
        {
            foreach (var binding in bindings)
            {
                if (binding.Schema.TableName == tableName)
                {
                    return binding;
                }
            }

            throw new KeyNotFoundException($"No master table binding for '{tableName}'.");
        }
    }

    public static MasterRegistryBuilder CreateBuilder() => new();
}

public sealed class MasterRegistryBuilder
{
    readonly List<MasterTableBinding> bindings = new();

    public MasterRegistryBuilder Add(MasterTableBinding binding)
    {
        if (binding == null)
        {
            throw new ArgumentNullException(nameof(binding));
        }

        bindings.Add(binding);
        return this;
    }

    public MasterRegistryBuilder AddWithReflection<T>(
        Action<MasterMemory.DatabaseBuilderBase, IReadOnlyList<T>> append,
        string? namespaceName = null,
        IReadOnlyList<string>? columnNames = null
    )
        where T : class
    {
        var schema = MasterSchemaFactory.FromRecordType<T>(namespaceName, columnNames);
        return Add(MasterTableBinding.CreateWithReflection(schema, append));
    }

    public MasterRegistry Build() => new(bindings);
}
