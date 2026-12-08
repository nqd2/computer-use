using ComputerUse.Core.Models;

namespace ComputerUse.Core.Abstractions;

public interface IOverlayController : IDisposable
{
    bool IsCancelled { get; }
    void ShowForWindow(WindowDetails window);
    void UpdateCursorPosition(int screenX, int screenY);
    void ShowClickRipple(int screenX, int screenY);
    void SetActionLabel(string label);
    void SetThinking(bool immediate = false);
    void ResetCancellation();
    void Hide();
}
