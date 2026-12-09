using UnityKits.SaveData.Persistence;

namespace UnityKits.SaveData.Migrations;

public interface ISaveMigration
{
    int FromVersion { get; }
    int ToVersion { get; }
    SaveBundle Migrate(SaveBundle bundle);
}
