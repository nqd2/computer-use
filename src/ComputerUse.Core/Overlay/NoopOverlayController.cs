using ComputerUse.Core.Abstractions;
using ComputerUse.Core.Models;

namespace ComputerUse.Core.Overlay;

public sealed class NoopOverlayController : IOverlayController
{
    public bool IsCancelled { get; set; }
    public void ShowForWindow(WindowDetails window) { }
    public void UpdateCursorPosition(int screenX, int screenY) { }
    public void ShowClickRipple(int screenX, int screenY) { }
    public void SetActionLabel(string label) { }
    public void SetThinking(bool immediate = false) { }
    public void ResetCancellation() => IsCancelled = false;
    public void Hide() { }
    public void Dispose() { }
}
