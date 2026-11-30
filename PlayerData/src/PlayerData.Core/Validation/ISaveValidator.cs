using PlayerData.Sessions;

namespace PlayerData.Validation;

public interface ISaveValidator
{
    void Validate(ISaveSession session);
}
