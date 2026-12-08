using System.Text.Json.Serialization;

namespace ComputerUse.Core.Models;

public sealed class SafetyViolationException : Exception
{
    public SafetyViolationException(string message) : base(message) { }
}

public sealed class UserCancelledException : Exception
{
    public UserCancelledException(string message = "USER_CANCELLED: The user pressed Escape to cancel computer use. Stop issuing further app input and inform the user.")
        : base(message) { }
}

public sealed record WindowRef(
    [property: JsonPropertyName("id")] long Id,
    [property: JsonPropertyName("app")] string App,
    [property: JsonPropertyName("title")] string? Title = null
);

public sealed record WindowDetails(
    long Id,
    string App,
    string ProcessName,
    string? ExecutablePath,
    string Title,
    string ClassName,
    int ProcessId,
    int Left,
    int Top,
    int Width,
    int Height,
    uint Dpi
)
{
    public WindowRef ToRef() => new(Id, App, Title);
}

public sealed record AppInfo(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("displayName")] string DisplayName,
    [property: JsonPropertyName("isRunning")] bool IsRunning,
    [property: JsonPropertyName("windows")] List<WindowRef> Windows
);

public sealed record ScreenshotMetadata(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("width")] int Width,
    [property: JsonPropertyName("height")] int Height,
    [property: JsonPropertyName("originX")] int OriginX,
    [property: JsonPropertyName("originY")] int OriginY,
    [property: JsonPropertyName("dpi")] uint Dpi,
    [property: JsonPropertyName("captureMethod")] string CaptureMethod,
    [property: JsonPropertyName("zIndex")] int ZIndex = 0
);

public sealed record AccessibilityState(
    [property: JsonPropertyName("tree")] string Tree,
    [property: JsonPropertyName("focused_element")] string? FocusedElement,
    [property: JsonPropertyName("selected_text")] string? SelectedText,
    [property: JsonPropertyName("selected_elements")] List<string>? SelectedElements,
    [property: JsonPropertyName("document_text")] string? DocumentText
);

public sealed record CapturedImage(
    ScreenshotMetadata Metadata,
    byte[] PngBytes,
    double ScaleX,
    double ScaleY
);

public sealed record IndexedElement(
    int Index,
    string ControlType,
    string Name,
    string? AutomationId,
    int ScreenX,
    int ScreenY,
    int Width,
    int Height,
    bool IsEnabled,
    bool HasFocus,
    List<string> SecondaryActions,
    object? NativeElement = null
);

public sealed record WindowSnapshot(
    long WindowId,
    string? ScreenshotId,
    int OriginX,
    int OriginY,
    int ImageWidth,
    int ImageHeight,
    double ScaleX,
    double ScaleY,
    Dictionary<int, IndexedElement> Elements,
    DateTimeOffset CapturedAt,
    bool IsStale = false
);
