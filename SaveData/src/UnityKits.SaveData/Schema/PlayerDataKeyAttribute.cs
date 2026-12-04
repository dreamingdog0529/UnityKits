using System;
using UnityKits.SaveData.Documents;

namespace UnityKits.SaveData.Schema;

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, Inherited = false, AllowMultiple = false)]
public sealed class PlayerDataKeyAttribute : Attribute { }
