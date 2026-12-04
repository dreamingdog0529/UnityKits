using UnityKits.PlayerData.Sessions;

namespace UnityKits.PlayerData.Validation;

public interface ISaveValidator
{
    void Validate(ISaveSession session);
}
