using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using MasterMemory;
using UnityKits.MasterSerializer.Schema;

namespace UnityKits.MasterSerializer;

public interface IMasterRegistry
{
    string Namespace { get; }

    IReadOnlyList<MasterSchema> Schemas { get; }

    bool TryGetSchema(string tableName, [NotNullWhen(true)] out MasterSchema? schema);
}

internal interface IMasterRegistryInternal : IMasterRegistry
{
    IReadOnlyList<IMasterTableBinding> Bindings { get; }
}

public readonly record struct MasterNamespaceSource(IMasterTableStore Store, IMasterRegistry Registry);

public static class MasterRegistry
{
    public static MasterRegistryBuilder<TBuilder> CreateBuilder<TBuilder>(string @namespace)
        where TBuilder : DatabaseBuilderBase
    {
        if (string.IsNullOrWhiteSpace(@namespace))
        {
            throw new ArgumentException("Namespace must not be empty.", nameof(@namespace));
        }

        return new MasterRegistryBuilder<TBuilder>(@namespace);
    }
}

public sealed class MasterRegistry<TBuilder> : IMasterRegistryInternal
    where TBuilder : DatabaseBuilderBase
{
    readonly IReadOnlyList<IMasterTableBinding> _bindings;
    readonly IReadOnlyList<MasterSchema> _schemas;
    readonly Dictionary<string, MasterSchema> _schemaByTableName;

    internal MasterRegistry(string @namespace, IReadOnlyList<IMasterTableBinding> bindings)
    {
        Namespace = @namespace;
        _bindings = bindings;
        var schemas = new MasterSchema[bindings.Count];
        _schemaByTableName = new Dictionary<string, MasterSchema>(bindings.Count, StringComparer.Ordinal);
        for (var i = 0; i < bindings.Count; i++)
        {
            var schema = bindings[i].Schema;
            schemas[i] = schema;
            _schemaByTableName[schema.TableName] = schema;
        }

        _schemas = schemas;
    }

    public string Namespace { get; }

    public IReadOnlyList<MasterSchema> Schemas => _schemas;

    IReadOnlyList<IMasterTableBinding> IMasterRegistryInternal.Bindings => _bindings;

    public bool TryGetSchema(string tableName, [NotNullWhen(true)] out MasterSchema? schema)
    {
        if (tableName == null)
        {
            schema = null;
            return false;
        }

        return _schemaByTableName.TryGetValue(tableName, out schema);
    }
}

public sealed class MasterRegistryBuilder<TBuilder>
    where TBuilder : DatabaseBuilderBase
{
    readonly string _namespace;
    readonly List<IMasterTableBinding> _bindings = new();
    readonly HashSet<string> _registeredTables = new(StringComparer.Ordinal);

    internal MasterRegistryBuilder(string @namespace)
    {
        _namespace = @namespace;
    }

    public MasterRegistryBuilder<TBuilder> Add<TRow>(
        MasterTableDefinition<TRow> definition,
        Action<TBuilder, IReadOnlyList<TRow>> append
    )
    {
        if (definition == null)
        {
            throw new ArgumentNullException(nameof(definition));
        }

        if (append == null)
        {
            throw new ArgumentNullException(nameof(append));
        }

        if (!_registeredTables.Add(definition.Schema.TableName))
        {
            throw new ArgumentException(
                $"Table '{definition.Schema.TableName}' is already registered in namespace '{_namespace}'.",
                nameof(definition)
            );
        }

        _bindings.Add(new MasterTableBinding<TBuilder, TRow>(definition, append));
        return this;
    }

    public MasterRegistry<TBuilder> Build() => new(_namespace, _bindings.ToArray());
}
