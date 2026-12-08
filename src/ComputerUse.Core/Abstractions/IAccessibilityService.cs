using ComputerUse.Core.Models;

namespace ComputerUse.Core.Abstractions;

public interface IAccessibilityService
{
    (AccessibilityState State, Dictionary<int, IndexedElement> Elements) CaptureAccessibility(long windowId);
    void SetValue(IndexedElement target, string value);
    void PerformSecondaryAction(IndexedElement target, string action);
}
