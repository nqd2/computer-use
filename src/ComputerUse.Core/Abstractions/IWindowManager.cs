using ComputerUse.Core.Models;

namespace ComputerUse.Core.Abstractions;

public interface IWindowManager
{
    List<WindowRef> ListWindows();
    List<AppInfo> ListApps();
    WindowDetails GetWindowDetails(long windowId);
    void LaunchApp(string appIdOrPath);
    WindowDetails ActivateWindow(long windowId);
}
