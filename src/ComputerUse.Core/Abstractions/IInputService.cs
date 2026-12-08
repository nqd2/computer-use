namespace ComputerUse.Core.Abstractions;

public interface IInputService
{
    void Click(
        long windowId,
        int? elementIndex = null,
        double? x = null,
        double? y = null,
        string? screenshotId = null,
        string mouseButton = "left",
        int clickCount = 1,
        bool markStale = true,
        bool transitionToThinking = true);

    void MoveMouse(
        long windowId,
        int? elementIndex = null,
        double? x = null,
        double? y = null,
        string? screenshotId = null,
        bool transitionToThinking = true);

    void TypeText(long windowId, string text, bool markStale = true, bool transitionToThinking = true);
    void PressKey(long windowId, string keyChord, bool markStale = true, bool transitionToThinking = true);

    void Scroll(
        long windowId,
        double x,
        double y,
        int scrollX,
        int scrollY,
        string? screenshotId = null,
        bool markStale = true,
        bool transitionToThinking = true);

    void Drag(
        long windowId,
        double fromX,
        double fromY,
        double toX,
        double toY,
        string? screenshotId = null,
        bool markStale = true,
        bool transitionToThinking = true);

    void WaitCancelable(int milliseconds);
    void MarkWindowStale(long windowId);
}
