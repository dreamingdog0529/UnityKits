namespace UnityKits.Input
{
    public interface IInputBindingStore
    {
        string? LoadOverridesJson();

        void SaveOverridesJson(string overridesJson);

        void Clear();
    }
}
