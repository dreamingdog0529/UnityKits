using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using MasterMemory;
using MessagePack;
using MessagePack.Resolvers;
using UnityKits.MasterSerializer.Schema;

namespace UnityKits.MasterSerializer.Cli;

internal sealed class SchemaAssemblyContext : IDisposable
{
    readonly IsolatedLoadContext _loadContext;
    readonly Assembly _assembly;

    SchemaAssemblyContext(IsolatedLoadContext loadContext, Assembly assembly)
    {
        _loadContext = loadContext;
        _assembly = assembly;
    }

    public static SchemaAssemblyContext Load(string assemblyPath)
    {
        var fullPath = Path.GetFullPath(assemblyPath);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("Schema assembly file was not found.", fullPath);
        }

        var loadContext = new IsolatedLoadContext(fullPath);
        try
        {
            var assembly = loadContext.LoadFromAssemblyPath(fullPath);
            return new SchemaAssemblyContext(loadContext, assembly);
        }
        catch
        {
            loadContext.Unload();
            throw;
        }
    }

    public IReadOnlyList<MasterSchema> DiscoverSchemas()
    {
        var schemas = new List<MasterSchema>();
        foreach (var type in GetLoadableTypes())
        {
            var schemaProp = type.GetProperty("Schema", BindingFlags.Public | BindingFlags.Static);
            if (schemaProp == null || schemaProp.PropertyType != typeof(MasterSchema))
            {
                continue;
            }

            if (schemaProp.GetValue(null) is MasterSchema schema)
            {
                schemas.Add(schema);
            }
        }

        schemas.Sort((a, b) => string.Compare(a.TableName, b.TableName, StringComparison.Ordinal));
        return schemas;
    }

    public (IMasterRegistry Registry, Func<DatabaseBuilderBase> CreateBuilder) DiscoverBuildTarget(string @namespace)
    {
        var types = GetLoadableTypes();
        var builderType = types.FirstOrDefault(t => !t.IsAbstract && typeof(DatabaseBuilderBase).IsAssignableFrom(t));
        if (builderType == null)
        {
            throw new InvalidOperationException(
                $"No concrete DatabaseBuilderBase implementation was found in '{_assembly.GetName().Name}'."
            );
        }

        var resolver = ResolveFormatterResolver(types);
        var createBuilder = CreateBuilderFactory(builderType, resolver);

        var createBuilderMethod = typeof(MasterRegistry)
            .GetMethod(nameof(MasterRegistry.CreateBuilder), BindingFlags.Public | BindingFlags.Static)!
            .MakeGenericMethod(builderType);
        var registryBuilder = createBuilderMethod.Invoke(null, new object[] { @namespace })!;
        var registryBuilderType = registryBuilder.GetType();
        var addMethodDef = registryBuilderType.GetMethod("Add", BindingFlags.Public | BindingFlags.Instance)!;

        var discoveredCount = 0;
        foreach (var type in types)
        {
            var defProp = type.GetProperty("Definition", BindingFlags.Public | BindingFlags.Static);
            if (
                defProp == null
                || !defProp.PropertyType.IsGenericType
                || defProp.PropertyType.GetGenericTypeDefinition() != typeof(MasterTableDefinition<>)
            )
            {
                continue;
            }

            var rowType = defProp.PropertyType.GetGenericArguments()[0];
            var definition = defProp.GetValue(null);
            if (definition == null)
            {
                continue;
            }

            var appendMethod = FindAppendMethod(builderType, rowType);
            if (appendMethod == null)
            {
                throw new InvalidOperationException(
                    $"DatabaseBuilder '{builderType.FullName}' does not have an Append method accepting rows of type '{rowType.FullName}'."
                );
            }

            var appendDelegate = BuildAppendDelegate(builderType, rowType, appendMethod);
            var addMethod = addMethodDef.MakeGenericMethod(rowType);
            addMethod.Invoke(registryBuilder, new[] { definition, appendDelegate });
            discoveredCount++;
        }

        if (discoveredCount == 0)
        {
            throw new InvalidOperationException(
                $"No MasterTableDefinition<T> tables were found in '{_assembly.GetName().Name}'."
            );
        }

        var buildMethod = registryBuilderType.GetMethod("Build", BindingFlags.Public | BindingFlags.Instance)!;
        var registry = (IMasterRegistry)buildMethod.Invoke(registryBuilder, null)!;
        return (registry, createBuilder);
    }

    public void Dispose() => _loadContext.Unload();

    Type[] GetLoadableTypes()
    {
        try
        {
            return _assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.Where(t => t != null).Cast<Type>().ToArray();
        }
    }

    static IFormatterResolver? ResolveFormatterResolver(Type[] types)
    {
        var resolverType = types.FirstOrDefault(t =>
            !t.IsAbstract
            && typeof(IFormatterResolver).IsAssignableFrom(t)
            && t.Name.Contains("MasterMemoryResolver", StringComparison.Ordinal)
        );
        if (resolverType == null)
        {
            return null;
        }

        var instanceField = resolverType.GetField("Instance", BindingFlags.Public | BindingFlags.Static);
        if (instanceField?.GetValue(null) is IFormatterResolver fieldResolver)
        {
            return CompositeResolver.Create(fieldResolver, StandardResolver.Instance);
        }

        var instanceProp = resolverType.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static);
        if (instanceProp?.GetValue(null) is IFormatterResolver propResolver)
        {
            return CompositeResolver.Create(propResolver, StandardResolver.Instance);
        }

        return null;
    }

    static Func<DatabaseBuilderBase> CreateBuilderFactory(Type builderType, IFormatterResolver? resolver)
    {
        var resolverCtor = builderType.GetConstructor(new[] { typeof(IFormatterResolver) });
        if (resolverCtor != null && resolver != null)
        {
            return () => (DatabaseBuilderBase)resolverCtor.Invoke(new object[] { resolver });
        }

        var defaultCtor = builderType.GetConstructor(Type.EmptyTypes);
        if (defaultCtor != null)
        {
            return () => (DatabaseBuilderBase)defaultCtor.Invoke(null);
        }

        if (resolverCtor != null)
        {
            return () => (DatabaseBuilderBase)resolverCtor.Invoke(new object?[] { null });
        }

        throw new InvalidOperationException($"DatabaseBuilder '{builderType.FullName}' has no usable constructor.");
    }

    static MethodInfo? FindAppendMethod(Type builderType, Type rowType)
    {
        var enumerableRowType = typeof(IEnumerable<>).MakeGenericType(rowType);
        foreach (var method in builderType.GetMethods(BindingFlags.Public | BindingFlags.Instance))
        {
            if (method.Name != "Append")
            {
                continue;
            }

            var parameters = method.GetParameters();
            if (parameters.Length == 1 && parameters[0].ParameterType.IsAssignableFrom(enumerableRowType))
            {
                return method;
            }
        }

        return null;
    }

    static Delegate BuildAppendDelegate(Type builderType, Type rowType, MethodInfo appendMethod)
    {
        var helper = typeof(SchemaAssemblyContext)
            .GetMethod(nameof(CreateTypedAppendDelegate), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(builderType, rowType);
        return (Delegate)helper.Invoke(null, new object[] { appendMethod })!;
    }

    static Action<TBuilder, IReadOnlyList<TRow>> CreateTypedAppendDelegate<TBuilder, TRow>(MethodInfo appendMethod)
        where TBuilder : DatabaseBuilderBase
    {
        return (builder, rows) => appendMethod.Invoke(builder, new object[] { rows });
    }

    sealed class IsolatedLoadContext : AssemblyLoadContext
    {
        static readonly HashSet<string> _sharedAssemblyNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "UnityKits.MasterSerializer",
            "MasterMemory",
            "MasterMemory.Annotations",
            "MessagePack",
            "MessagePack.Annotations",
            "Microsoft.Extensions.Logging.Abstractions",
        };

        readonly AssemblyDependencyResolver _resolver;

        public IsolatedLoadContext(string mainAssemblyPath)
            : base(isCollectible: true)
        {
            _resolver = new AssemblyDependencyResolver(mainAssemblyPath);
        }

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            if (assemblyName.Name != null && _sharedAssemblyNames.Contains(assemblyName.Name))
            {
                return null;
            }

            var path = _resolver.ResolveAssemblyToPath(assemblyName);
            return path != null ? LoadFromAssemblyPath(path) : null;
        }
    }
}
