using System;
using UnityKits.PlayerData.Documents;

namespace UnityKits.PlayerData.Schema;

[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = true)]
public sealed class PlayerDataSingleAttribute : Attribute
{
    public PlayerDataSingleAttribute(Type documentType, string? propertyName = null)
    {
        DocumentType = documentType;
        PropertyName = propertyName;
    }

    public Type DocumentType { get; }

    public string? PropertyName { get; }

    public string? Key { get; set; }

    public string? Default { get; set; }
}
