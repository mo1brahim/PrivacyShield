using PrivacyShield.Core.Models;

namespace PrivacyShield.Core.Services;

public interface IRegistryService
{
    RegistrySnapshotValue ReadValue(RegistryHiveKind hive, string subKeyPath, string valueName, RegistryValueType expectedKind);
    void SetValue(RegistryHiveKind hive, string subKeyPath, string valueName, object value, RegistryValueType kind);
    void DeleteValue(RegistryHiveKind hive, string subKeyPath, string valueName);
    bool IsAdministrator();
}
