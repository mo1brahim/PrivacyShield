using PrivacyShield.Core.Models;

namespace PrivacyShield.Core.Services;

public interface IStateStore
{
    string StateFilePath { get; }
    StateLoadResult Load();
    void Save(ShieldState state);
}
