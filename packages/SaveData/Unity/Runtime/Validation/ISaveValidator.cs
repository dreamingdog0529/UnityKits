using UnityKits.SaveData.Sessions;

namespace UnityKits.SaveData.Validation;

public interface ISaveValidator
{
    void Validate(ISaveSession session);
}
