using System;
using R3;

namespace UnityKits.PlayerData.Sessions;

public static class PlayerDataSessionR3Extensions
{
    public static Observable<bool> DirtyChangedAsObservable(this ISaveSession session)
    {
        if (session is null)
        {
            throw new ArgumentNullException(nameof(session));
        }

        return new PlayerDataSessionDirtyObservable(session);
    }

    public static Observable<Unit> LoadedAsObservable(this ISaveSession session)
    {
        if (session is null)
        {
            throw new ArgumentNullException(nameof(session));
        }

        return new PlayerDataSessionLoadedObservable(session);
    }

    public static Observable<Unit> CommittedAsObservable(this ISaveSession session)
    {
        if (session is null)
        {
            throw new ArgumentNullException(nameof(session));
        }

        return new PlayerDataSessionCommittedObservable(session);
    }
}
