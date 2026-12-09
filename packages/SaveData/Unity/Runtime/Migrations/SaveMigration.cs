using System;
using UnityKits.SaveData.Persistence;

namespace UnityKits.SaveData.Migrations;

public static class SaveMigration
{
    public static ISaveMigration Create(int fromVersion, int toVersion, Func<SaveBundle, SaveBundle> migrate)
    {
        if (fromVersion < 0)
            throw new ArgumentOutOfRangeException(nameof(fromVersion));
        if (toVersion <= fromVersion)
            throw new ArgumentOutOfRangeException(
                nameof(toVersion),
                toVersion,
                "ToVersion must be greater than FromVersion."
            );
        if (migrate is null)
            throw new ArgumentNullException(nameof(migrate));

        return new DelegateSaveMigration(fromVersion, toVersion, migrate);
    }

    private sealed class DelegateSaveMigration : ISaveMigration
    {
        private readonly Func<SaveBundle, SaveBundle> _migrate;

        public DelegateSaveMigration(int fromVersion, int toVersion, Func<SaveBundle, SaveBundle> migrate)
        {
            FromVersion = fromVersion;
            ToVersion = toVersion;
            _migrate = migrate;
        }

        public int FromVersion { get; }

        public int ToVersion { get; }

        public SaveBundle Migrate(SaveBundle bundle) => _migrate(bundle);
    }
}
