using System;
using UnityKits.PlayerData.Documents;

namespace UnityKits.PlayerData.Schema;

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, Inherited = false, AllowMultiple = false)]
public sealed class PlayerDataKeyAttribute : Attribute { }
