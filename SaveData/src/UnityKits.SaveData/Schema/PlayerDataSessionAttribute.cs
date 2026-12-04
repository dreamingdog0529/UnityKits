using System;

namespace UnityKits.SaveData.Schema;

[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = false)]
public sealed class PlayerDataSessionAttribute : Attribute
{
    public bool AutoCommitOnDispose { get; set; }
}
