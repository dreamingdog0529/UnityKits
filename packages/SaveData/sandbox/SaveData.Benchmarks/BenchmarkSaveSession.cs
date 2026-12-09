using System;
using System.Collections.Generic;
using UnityKits.SaveData.Documents;
using UnityKits.SaveData.Migrations;
using UnityKits.SaveData.Persistence;
using UnityKits.SaveData.Sessions;

namespace UnityKits.SaveData.Benchmarks;

internal sealed class BenchmarkSaveSession : SaveSession
{
    public BenchmarkSaveSession(ISaveBackend backend, IEnumerable<ISaveMigration>? migrations = null)
        : base(backend, migrations) { }

    public new IDoc<T> AddDocument<T>(string key, Func<T> initialValueFactory)
        where T : class => base.AddDocument(key, initialValueFactory);

    public new IBag<TKey, T> AddCollection<TKey, T>(string key, Func<T, TKey> keySelector)
        where TKey : notnull
        where T : class => base.AddCollection(key, keySelector);
}
