using ComputerUse.Core.Models;

namespace ComputerUse.Core.Abstractions;

public interface ISafetyGuard
{
    bool IsDesktopLocked();
    bool IsProcessBlocked(string? processName);
    bool IsWindowBlocked(string? processName, string? className, string? title, int processId = 0);
    void ValidateTargetWindow(WindowDetails window);
    void ValidateLaunchTarget(string appIdOrPath);
    void ValidateKeyChord(string keyChord);
}
