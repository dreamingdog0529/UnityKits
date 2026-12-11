namespace UnityKits.Input
{
    public readonly record struct InputBindingSlot(
        int BindingIndex,
        string EffectivePath,
        string DefaultPath,
        bool IsOverridden,
        bool IsUnbound,
        bool IsComposite,
        bool IsPartOfComposite,
        string PartName,
        string Groups,
        bool IsRebindable
    );
}
