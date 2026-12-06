#if UNITYKITS_SAVEDATA_VCONTAINER

using System;
using System.Collections.Generic;
using System.Threading;
#if VCONTAINER_UNITASK_INTEGRATION
using Awaitable = Cysharp.Threading.Tasks.UniTask;
#else
using UnityEngine;
#endif
using Microsoft.Extensions.Logging;
using VContainer;
using VContainer.Unity;
using UnityKits.SaveData.Persistence;
using UnityKits.SaveData.Migrations;
using UnityKits.SaveData.Sessions;
using UnityKits.SaveData.Unity;

namespace UnityKits.SaveData.VContainer
{
    public static class PlayerDataVContainerExtensions
    {
        public static void RegisterPlayerDataSession<TSession>(
            this IContainerBuilder builder,
            string relativeFolder = "PlayerData",
            int? slot = null,
            IEnumerable<ISaveMigration>? migrations = null,
            Func<ISaveBackend, ISaveBackend>? wrapBackend = null
        )
            where TSession : class, ISaveSession
        {
            if (builder is null)
                throw new ArgumentNullException(nameof(builder));

            builder.Register<ISaveBackend>(
                resolver =>
                {
                    ISaveBackend backend = UnitySaveBackend.Create(
                        resolver.Resolve<ILoggerFactory>().CreateLogger<DirectorySaveBackend>(),
                        relativeFolder,
                        slot
                    );
                    return wrapBackend is null ? backend : wrapBackend(backend);
                },
                Lifetime.Singleton
            );

            builder.Register<TSession>(
                resolver =>
                {
                    var backend = resolver.Resolve<ISaveBackend>();
                    var session = (TSession)Activator.CreateInstance(typeof(TSession), backend, migrations)!;
                    return session;
                },
                Lifetime.Singleton
            );

            builder.RegisterEntryPoint<PlayerDataSessionLoader<TSession>>();
        }
    }

    internal sealed class PlayerDataSessionLoader<TSession> : IAsyncStartable
        where TSession : class, ISaveSession
    {
        private readonly TSession _session;

        public PlayerDataSessionLoader(TSession session) => _session = session;

        public async Awaitable StartAsync(CancellationToken cancellation = default)
        {
            await _session.LoadAsync(cancellation).ConfigureAwait(true);
        }
    }
}

#endif
