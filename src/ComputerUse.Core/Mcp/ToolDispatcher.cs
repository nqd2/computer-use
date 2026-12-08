using System.Text.Json;
using System.Text.Json.Nodes;
using ComputerUse.Core.Abstractions;
using ComputerUse.Core.Models;
using ComputerUse.Core.Overlay;
using ComputerUse.Core.State;

namespace ComputerUse.Core.Mcp;

public sealed class ToolDispatcher
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };

    private readonly IWindowManager _windows;
    private readonly IWindowCaptureService _capture;
    private readonly IAccessibilityService _accessibility;
    private readonly IInputService _input;
    private readonly SessionStateStore _state;
    private readonly IOverlayController _overlay;

    public ToolDispatcher(
        IWindowManager windows,
        IWindowCaptureService capture,
        IAccessibilityService accessibility,
        IInputService input,
        SessionStateStore state,
        IOverlayController overlay)
    {
        _windows = windows;
        _capture = capture;
        _accessibility = accessibility;
        _input = input;
        _state = state;
        _overlay = overlay;
    }

    public JsonArray GetToolDefinitions()
    {
        return new JsonArray
        {
            Tool("list_apps", "List installed Windows apps and running windowed apps with their currently open targetable windows.",
                Obj()),
            Tool("list_windows", "List currently open, visible, non-blocked top-level Windows app windows.",
                Obj()),
            Tool("get_window", "Rehydrate and validate a currently open window by its opaque window id.",
                Obj(
                    Prop("id", "integer", "Opaque window handle ID returned by list_apps or list_windows."),
                    Prop("app", "string", "Optional app identifier carried forward from a previous Window object.")
                ), "id"),
            Tool("launch_app", "Launch a Windows desktop app by app id (Start Menu shortcut path) or explicit .exe path.",
                Obj(
                    Prop("app", "string", "App id from list_apps or explicit .exe path.")
                ), "app"),
            Tool("activate_window", "Restore (if minimized) and bring an open target window to the foreground.",
                Obj(
                    Prop("window_id", "integer", "Target window ID from list_apps or list_windows.")
                ), "window_id"),
            Tool("get_window_state", "Capture point-in-time state for an open window: occluded-capable screenshot (returned as PNG image) and/or UI Automation accessibility tree with element_index.",
                Obj(
                    Prop("window_id", "integer", "Target window ID from list_apps or list_windows."),
                    Prop("include_screenshot", "boolean", "Whether to capture and return a window screenshot (default: true)."),
                    Prop("include_text", "boolean", "Whether to capture the UI Automation accessibility tree with element indexes (default: false).")
                ), "window_id"),
            Tool("click", "Smoothly glide the cursor to and click either an indexed accessibility element (element_index) or window-relative (x, y) coordinates from the latest get_window_state.",
                Obj(
                    Prop("window_id", "integer", "Target window ID."),
                    Prop("element_index", "integer", "Element index from the latest accessibility tree."),
                    Prop("x", "number", "Window-relative X coordinate in screenshot logical pixels."),
                    Prop("y", "number", "Window-relative Y coordinate in screenshot logical pixels."),
                    Prop("screenshot_id", "string", "Optional screenshot id from get_window_state for DPI/scale-accurate coordinate mapping."),
                    Prop("mouse_button", "string", "Mouse button: left, right, or middle (default: left)."),
                    Prop("click_count", "integer", "Number of clicks: 1, 2, or 3 (default: 1).")
                ), "window_id"),
            Tool("move_mouse", "Smoothly glide the cursor to hover over an indexed accessibility element (element_index) or window-relative (x, y) coordinates without clicking.",
                Obj(
                    Prop("window_id", "integer", "Target window ID."),
                    Prop("element_index", "integer", "Element index from the latest accessibility tree."),
                    Prop("x", "number", "Window-relative X coordinate in screenshot logical pixels."),
                    Prop("y", "number", "Window-relative Y coordinate in screenshot logical pixels."),
                    Prop("screenshot_id", "string", "Optional screenshot id from get_window_state for DPI/scale-accurate coordinate mapping.")
                ), "window_id"),
            Tool("type_text", "Type literal Unicode text into the currently focused control in the target window.",
                Obj(
                    Prop("window_id", "integer", "Target window ID."),
                    Prop("text", "string", "Literal text to type.")
                ), "window_id", "text"),
            Tool("press_key", "Press a key or '+'-separated keyboard chord (e.g. Return, Tab, Control_L+a, Control_L+Shift_L+period, KP_0). Windows/Meta keys are blocked.",
                Obj(
                    Prop("window_id", "integer", "Target window ID."),
                    Prop("key", "string", "Key or '+'-separated chord using X11 keysym or Windows key names.")
                ), "window_id", "key"),
            Tool("scroll", "Scroll inside the target window from window-relative (x, y). Positive scroll_y scrolls down; negative scrolls up.",
                Obj(
                    Prop("window_id", "integer", "Target window ID."),
                    Prop("x", "number", "Window-relative X coordinate to scroll from."),
                    Prop("y", "number", "Window-relative Y coordinate to scroll from."),
                    Prop("scroll_x", "integer", "Horizontal scroll delta (default: 0)."),
                    Prop("scroll_y", "integer", "Vertical scroll delta; positive = down, negative = up (default: 0)."),
                    Prop("screenshot_id", "string", "Optional screenshot id from get_window_state.")
                ), "window_id", "x", "y"),
            Tool("drag", "Drag with the left mouse button from (from_x, from_y) to (to_x, to_y) inside the target window.",
                Obj(
                    Prop("window_id", "integer", "Target window ID."),
                    Prop("from_x", "number", "Starting window-relative X coordinate."),
                    Prop("from_y", "number", "Starting window-relative Y coordinate."),
                    Prop("to_x", "number", "Ending window-relative X coordinate."),
                    Prop("to_y", "number", "Ending window-relative Y coordinate."),
                    Prop("screenshot_id", "string", "Optional screenshot id from get_window_state.")
                ), "window_id", "from_x", "from_y", "to_x", "to_y"),
            Tool("set_value", "Replace the value of an indexed editable UI Automation element using ValuePattern.",
                Obj(
                    Prop("window_id", "integer", "Target window ID."),
                    Prop("element_index", "integer", "Element index from the latest accessibility tree."),
                    Prop("value", "string", "Replacement text value.")
                ), "window_id", "element_index", "value"),
            Tool("perform_secondary_action", "Invoke a secondary UI Automation action (Expand, Collapse, Toggle, Select, Invoke, Raise, Scroll Up/Down/Left/Right) on an indexed element.",
                Obj(
                    Prop("window_id", "integer", "Target window ID."),
                    Prop("element_index", "integer", "Element index from the latest accessibility tree."),
                    Prop("action", "string", "Secondary action name from the accessibility tree.")
                ), "window_id", "element_index", "action"),
            Tool("run_actions", "Execute a short ordered sequence of UI actions (click, move_mouse, type_text, press_key, scroll, drag, wait) on the same target window in one round-trip, keeping smooth Bezier cursor glide, click ripples, and Escape cancellation checks between every step.",
                Obj(
                    Prop("window_id", "integer", "Target window ID."),
                    ("actions", new JsonObject
                    {
                        ["type"] = "array",
                        ["description"] = "Ordered list of up to 25 action objects. Each item must have 'type' (click | move_mouse | type_text | press_key | scroll | drag | wait) plus that action's parameters.",
                        ["items"] = new JsonObject
                        {
                            ["type"] = "object",
                            ["properties"] = Obj(
                                Prop("type", "string", "Action type: click, move_mouse, type_text, press_key, scroll, drag, or wait."),
                                Prop("element_index", "integer", "Element index (for click or move_mouse)."),
                                Prop("x", "number", "Window-relative X coordinate."),
                                Prop("y", "number", "Window-relative Y coordinate."),
                                Prop("from_x", "number", "Drag start X."),
                                Prop("from_y", "number", "Drag start Y."),
                                Prop("to_x", "number", "Drag end X."),
                                Prop("to_y", "number", "Drag end Y."),
                                Prop("scroll_x", "integer", "Horizontal scroll delta."),
                                Prop("scroll_y", "integer", "Vertical scroll delta."),
                                Prop("screenshot_id", "string", "Optional screenshot id from latest get_window_state."),
                                Prop("mouse_button", "string", "Mouse button (left/right/middle)."),
                                Prop("click_count", "integer", "Click count (1-3)."),
                                Prop("text", "string", "Literal Unicode text (for type_text)."),
                                Prop("key", "string", "Key or chord (for press_key)."),
                                Prop("ms", "integer", "Wait duration in milliseconds (0-5000, for wait).")
                            ),
                            ["required"] = new JsonArray { "type" }
                        }
                    })
                ), "window_id", "actions"),
            Tool("release_control", "Hide the Computer Use overlay HUD and reset any prior Escape cancellation state when starting a new user-approved task or finishing automation.",
                Obj())
        };
    }

    public async Task<JsonObject> DispatchAsync(string toolName, JsonObject? args, CancellationToken ct)
    {
        args ??= new JsonObject();

        try
        {
            return toolName switch
            {
                "list_apps" => OkJson(_windows.ListApps()),
                "list_windows" => OkJson(_windows.ListWindows()),
                "get_window" => OkJson(_windows.GetWindowDetails(ReqLong(args, "id")).ToRef()),
                "launch_app" => HandleLaunchApp(args),
                "activate_window" => HandleActivateWindow(args),
                "get_window_state" => await HandleGetWindowStateAsync(args, ct).ConfigureAwait(false),
                "click" => HandleClick(args),
                "move_mouse" => HandleMoveMouse(args),
                "type_text" => HandleTypeText(args),
                "press_key" => HandlePressKey(args),
                "scroll" => HandleScroll(args),
                "drag" => HandleDrag(args),
                "set_value" => HandleSetValue(args),
                "perform_secondary_action" => HandleSecondaryAction(args),
                "run_actions" => HandleRunActions(args),
                "release_control" => HandleReleaseControl(),
                _ => ErrorResult($"Unknown tool '{toolName}'.")
            };
        }
        catch (UserCancelledException ex)
        {
            return ErrorResult(ex.Message);
        }
        catch (SafetyViolationException ex)
        {
            return ErrorResult(ex.Message);
        }
        catch (Exception ex)
        {
            return ErrorResult($"{ex.GetType().Name}: {ex.Message}");
        }
    }

    private JsonObject HandleLaunchApp(JsonObject args)
    {
        if (_overlay.IsCancelled) throw new UserCancelledException();
        string app = ReqString(args, "app");
        _windows.LaunchApp(app);
        return OkText($"Launched '{app}'. Call list_apps or list_windows to select its target window.");
    }

    private JsonObject HandleActivateWindow(JsonObject args)
    {
        if (_overlay.IsCancelled) throw new UserCancelledException();
        long wid = ReqLong(args, "window_id");
        var details = _windows.ActivateWindow(wid);
        _overlay.ShowForWindow(details);
        _overlay.SetThinking(immediate: true);
        return OkJson(details.ToRef());
    }

    private async Task<JsonObject> HandleGetWindowStateAsync(JsonObject args, CancellationToken ct)
    {
        if (_overlay.IsCancelled) throw new UserCancelledException();
        long wid = ReqLong(args, "window_id");
        bool includeScreenshot = OptBool(args, "include_screenshot", true);
        bool includeText = OptBool(args, "include_text", false);

        var details = _windows.GetWindowDetails(wid);

        CapturedImage? captured = null;
        if (includeScreenshot)
        {
            captured = await _capture.CaptureWindowAsync(details, ct).ConfigureAwait(false);
        }

        AccessibilityState? accessibility = null;
        var elements = new Dictionary<int, IndexedElement>();
        if (includeText)
        {
            var uiaResult = _accessibility.CaptureAccessibility(wid);
            accessibility = uiaResult.State;
            elements = uiaResult.Elements;
        }

        var snapshot = new WindowSnapshot(
            WindowId: wid,
            ScreenshotId: captured?.Metadata.Id,
            OriginX: details.Left,
            OriginY: details.Top,
            ImageWidth: captured?.Metadata.Width ?? details.Width,
            ImageHeight: captured?.Metadata.Height ?? details.Height,
            ScaleX: captured?.ScaleX ?? 1.0,
            ScaleY: captured?.ScaleY ?? 1.0,
            Elements: elements,
            CapturedAt: DateTimeOffset.UtcNow,
            IsStale: false
        );
        _state.SaveSnapshot(snapshot);
        _overlay.SetThinking(immediate: true);

        var content = new JsonArray();
        if (captured != null)
        {
            content.Add(new JsonObject
            {
                ["type"] = "image",
                ["data"] = Convert.ToBase64String(captured.PngBytes),
                ["mimeType"] = "image/png"
            });
        }

        var payload = new
        {
            window = details.ToRef(),
            screenshots = captured != null ? new[] { captured.Metadata } : Array.Empty<ScreenshotMetadata>(),
            accessibility
        };

        content.Add(new JsonObject
        {
            ["type"] = "text",
            ["text"] = JsonSerializer.Serialize(payload, JsonOpts)
        });

        return new JsonObject
        {
            ["content"] = content,
            ["isError"] = false
        };
    }

    private JsonObject HandleClick(JsonObject args)
    {
        long wid = ReqLong(args, "window_id");
        int? elementIndex = OptInt(args, "element_index");
        double? x = OptDouble(args, "x");
        double? y = OptDouble(args, "y");
        string? screenshotId = OptString(args, "screenshot_id");
        string button = OptString(args, "mouse_button") ?? "left";
        int count = OptInt(args, "click_count") ?? 1;

        _input.Click(wid, elementIndex, x, y, screenshotId, button, count);
        return OkText("Click performed. Call get_window_state to observe updated UI.");
    }

    private JsonObject HandleMoveMouse(JsonObject args)
    {
        long wid = ReqLong(args, "window_id");
        int? elementIndex = OptInt(args, "element_index");
        double? x = OptDouble(args, "x");
        double? y = OptDouble(args, "y");
        string? screenshotId = OptString(args, "screenshot_id");

        _input.MoveMouse(wid, elementIndex, x, y, screenshotId);
        return OkText("Cursor moved smoothly to target.");
    }

    private JsonObject HandleTypeText(JsonObject args)
    {
        long wid = ReqLong(args, "window_id");
        string text = ReqString(args, "text");
        _input.TypeText(wid, text);
        return OkText($"Typed {text.Length} character(s). Call get_window_state to verify.");
    }

    private JsonObject HandlePressKey(JsonObject args)
    {
        long wid = ReqLong(args, "window_id");
        string key = ReqString(args, "key");
        _input.PressKey(wid, key);
        return OkText($"Pressed '{key}'. Call get_window_state to verify.");
    }

    private JsonObject HandleScroll(JsonObject args)
    {
        long wid = ReqLong(args, "window_id");
        double x = ReqDouble(args, "x");
        double y = ReqDouble(args, "y");
        int scrollX = OptInt(args, "scroll_x") ?? 0;
        int scrollY = OptInt(args, "scroll_y") ?? 0;
        string? screenshotId = OptString(args, "screenshot_id");

        _input.Scroll(wid, x, y, scrollX, scrollY, screenshotId);
        return OkText("Scroll performed. Call get_window_state to observe updated UI.");
    }

    private JsonObject HandleDrag(JsonObject args)
    {
        long wid = ReqLong(args, "window_id");
        double fromX = ReqDouble(args, "from_x");
        double fromY = ReqDouble(args, "from_y");
        double toX = ReqDouble(args, "to_x");
        double toY = ReqDouble(args, "to_y");
        string? screenshotId = OptString(args, "screenshot_id");

        _input.Drag(wid, fromX, fromY, toX, toY, screenshotId);
        return OkText("Drag performed. Call get_window_state to observe updated UI.");
    }

    private JsonObject HandleSetValue(JsonObject args)
    {
        if (_overlay.IsCancelled) throw new UserCancelledException();
        long wid = ReqLong(args, "window_id");
        int elementIndex = ReqInt(args, "element_index");
        string value = ReqString(args, "value");

        var win = _windows.ActivateWindow(wid);
        _overlay.ShowForWindow(win);

        var snap = _state.GetLatest(wid);
        if (snap == null || snap.IsStale || !snap.Elements.TryGetValue(elementIndex, out var el))
        {
            throw new InvalidOperationException($"Element index {elementIndex} is unavailable or stale. Refresh with get_window_state(include_text: true).");
        }

        _overlay.SetActionLabel(ActionLabelFormatter.FormatSetValue(el.Name, value));
        _accessibility.SetValue(el, value);
        _state.MarkStale(wid);
        _overlay.SetThinking(immediate: false);
        return OkText($"Set value on element [{elementIndex}]. Call get_window_state to verify.");
    }

    private JsonObject HandleSecondaryAction(JsonObject args)
    {
        if (_overlay.IsCancelled) throw new UserCancelledException();
        long wid = ReqLong(args, "window_id");
        int elementIndex = ReqInt(args, "element_index");
        string action = ReqString(args, "action");

        var win = _windows.ActivateWindow(wid);
        _overlay.ShowForWindow(win);

        var snap = _state.GetLatest(wid);
        if (snap == null || snap.IsStale || !snap.Elements.TryGetValue(elementIndex, out var el))
        {
            throw new InvalidOperationException($"Element index {elementIndex} is unavailable or stale. Refresh with get_window_state(include_text: true).");
        }

        _overlay.SetActionLabel(ActionLabelFormatter.FormatSecondaryAction(action, el.Name));
        _accessibility.PerformSecondaryAction(el, action);
        _state.MarkStale(wid);
        _overlay.SetThinking(immediate: false);
        return OkText($"Performed '{action}' on element [{elementIndex}]. Call get_window_state to verify.");
    }

    private JsonObject HandleRunActions(JsonObject args)
    {
        if (_overlay.IsCancelled) throw new UserCancelledException();
        long wid = ReqLong(args, "window_id");
        if (args["actions"] is not JsonArray actions || actions.Count == 0)
        {
            throw new ArgumentException("Parameter 'actions' must be a non-empty array of action objects.");
        }
        if (actions.Count > 25)
        {
            throw new ArgumentException("run_actions supports at most 25 actions per batch.");
        }

        int executed = 0;
        try
        {
            foreach (var node in actions)
            {
                if (_overlay.IsCancelled) throw new UserCancelledException();
                if (node is not JsonObject step)
                {
                    throw new ArgumentException($"Action at index {executed} must be a JSON object.");
                }

                string type = ReqString(step, "type").Trim().ToLowerInvariant();
                switch (type)
                {
                    case "click":
                        _input.Click(
                            wid,
                            OptInt(step, "element_index"),
                            OptDouble(step, "x"),
                            OptDouble(step, "y"),
                            OptString(step, "screenshot_id"),
                            OptString(step, "mouse_button") ?? "left",
                            OptInt(step, "click_count") ?? 1,
                            markStale: false,
                            transitionToThinking: false);
                        break;
                    case "move_mouse":
                        _input.MoveMouse(
                            wid,
                            OptInt(step, "element_index"),
                            OptDouble(step, "x"),
                            OptDouble(step, "y"),
                            OptString(step, "screenshot_id"),
                            transitionToThinking: false);
                        break;
                    case "type_text":
                        _input.TypeText(wid, ReqString(step, "text"), markStale: false, transitionToThinking: false);
                        break;
                    case "press_key":
                        _input.PressKey(wid, ReqString(step, "key"), markStale: false, transitionToThinking: false);
                        break;
                    case "scroll":
                        _input.Scroll(
                            wid,
                            ReqDouble(step, "x"),
                            ReqDouble(step, "y"),
                            OptInt(step, "scroll_x") ?? 0,
                            OptInt(step, "scroll_y") ?? 0,
                            OptString(step, "screenshot_id"),
                            markStale: false,
                            transitionToThinking: false);
                        break;
                    case "drag":
                        _input.Drag(
                            wid,
                            ReqDouble(step, "from_x"),
                            ReqDouble(step, "from_y"),
                            ReqDouble(step, "to_x"),
                            ReqDouble(step, "to_y"),
                            OptString(step, "screenshot_id"),
                            markStale: false,
                            transitionToThinking: false);
                        break;
                    case "wait":
                        _input.WaitCancelable(OptInt(step, "ms") ?? 150);
                        break;
                    default:
                        throw new ArgumentException($"Unsupported batch action type '{type}' at index {executed}.");
                }

                executed++;
                if (executed < actions.Count && type != "wait")
                {
                    _input.WaitCancelable(60);
                }
            }
        }
        finally
        {
            if (executed > 0)
            {
                _input.MarkWindowStale(wid);
                _overlay.SetThinking(immediate: false);
            }
        }

        return OkText($"Executed {executed} batched action(s). Call get_window_state to verify updated UI.");
    }

    private JsonObject HandleReleaseControl()
    {
        _overlay.Hide();
        _overlay.ResetCancellation();
        return OkText("Overlay dismissed and cancellation state reset.");
    }

    // Schema & response helpers
    private static JsonObject Tool(string name, string description, JsonObject properties, params string[] required)
    {
        var reqArr = new JsonArray();
        foreach (var r in required) reqArr.Add(r);

        return new JsonObject
        {
            ["name"] = name,
            ["description"] = description,
            ["inputSchema"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = properties,
                ["required"] = reqArr,
                ["additionalProperties"] = false
            }
        };
    }

    private static JsonObject Obj(params (string Key, JsonObject Schema)[] props)
    {
        var o = new JsonObject();
        foreach (var (k, s) in props) o[k] = s;
        return o;
    }

    private static (string, JsonObject) Prop(string name, string type, string desc) =>
        (name, new JsonObject { ["type"] = type, ["description"] = desc });

    private static JsonObject OkJson(object value) => OkText(JsonSerializer.Serialize(value, JsonOpts));

    private static JsonObject OkText(string text) => new()
    {
        ["content"] = new JsonArray
        {
            new JsonObject { ["type"] = "text", ["text"] = text }
        },
        ["isError"] = false
    };

    private static JsonObject ErrorResult(string message) => new()
    {
        ["content"] = new JsonArray
        {
            new JsonObject { ["type"] = "text", ["text"] = message }
        },
        ["isError"] = true
    };

    private static long ReqLong(JsonObject args, string key) =>
        args[key]?.GetValue<long>() ?? throw new ArgumentException($"Missing required integer parameter '{key}'.");

    private static int ReqInt(JsonObject args, string key) =>
        args[key]?.GetValue<int>() ?? throw new ArgumentException($"Missing required integer parameter '{key}'.");

    private static double ReqDouble(JsonObject args, string key) =>
        args[key]?.GetValue<double>() ?? throw new ArgumentException($"Missing required number parameter '{key}'.");

    private static string ReqString(JsonObject args, string key) =>
        args[key]?.GetValue<string>() ?? throw new ArgumentException($"Missing required string parameter '{key}'.");

    private static string? OptString(JsonObject args, string key) =>
        args[key] != null ? args[key]!.GetValue<string>() : null;

    private static int? OptInt(JsonObject args, string key) =>
        args[key] != null ? args[key]!.GetValue<int>() : null;

    private static double? OptDouble(JsonObject args, string key) =>
        args[key] != null ? args[key]!.GetValue<double>() : null;

    private static bool OptBool(JsonObject args, string key, bool fallback) =>
        args[key] != null ? args[key]!.GetValue<bool>() : fallback;
}
