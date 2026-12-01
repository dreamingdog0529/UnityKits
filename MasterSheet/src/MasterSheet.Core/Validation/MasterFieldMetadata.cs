namespace MasterSheet.Core;

public sealed class MasterFieldMetadata
{
    public MasterFieldMetadata(
        string name,
        string description,
        string example,
        bool isPrimaryKey,
        bool isSecondaryKey,
        string typeLabel,
        MasterFieldValidation? validation = null
    )
    {
        Name = name;
        Description = description;
        Example = example;
        IsPrimaryKey = isPrimaryKey;
        IsSecondaryKey = isSecondaryKey;
        TypeLabel = typeLabel;
        Validation = validation;
    }

    public string Name { get; }

    public string Description { get; }

    public string Example { get; }

    public bool IsPrimaryKey { get; }

    public bool IsSecondaryKey { get; }

    public string TypeLabel { get; }

    public MasterFieldValidation? Validation { get; }
}
