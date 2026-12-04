using UnityKits.PlayerData.Persistence;

namespace UnityKits.PlayerData.Migrations;

public interface ISaveMigration
{
    int FromVersion { get; }
    int ToVersion { get; }
    SaveBundle Migrate(SaveBundle bundle);
}
