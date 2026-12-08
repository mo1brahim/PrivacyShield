using PrivacyShield.Core.Models;

namespace PrivacyShield.Core.Services;

public interface IProcessRunner
{
    CommandResult Run(string fileName, int timeoutMilliseconds, params string[] arguments);
}
