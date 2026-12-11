namespace UnityKits.Input
{
    public interface IInputAdjustmentStore
    {
        InputAdjustmentSnapshot? Load();

        void Save(InputAdjustmentSnapshot snapshot);

        void Clear();
    }
}
