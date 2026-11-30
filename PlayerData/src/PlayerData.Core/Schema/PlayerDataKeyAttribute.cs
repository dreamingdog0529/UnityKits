using System;
using PlayerData.Documents;

namespace PlayerData.Schema;

[AttributeUsage(
    AttributeTargets.Property | AttributeTargets.Field,
    Inherited = false,
    AllowMultiple = false
)]
public sealed class PlayerDataKeyAttribute : Attribute { }
