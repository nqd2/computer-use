using System.Globalization;
using System.Text;
using System.Text.Json;
using ComputerUse.Core.Abstractions;
using ComputerUse.Core.Models;

namespace LinuxComputerUse.McpServer.Linux;

public sealed record AtSpiElementHandle(int ProcessId, string WindowTitle, int[] PathIndices);

public sealed class AtSpiAccessibilityService : IAccessibilityService
{
    private readonly IWindowManager _windows;
    private bool? _atSpiAvailable;

    public AtSpiAccessibilityService(IWindowManager windows)
    {
        _windows = windows;
    }

    public (AccessibilityState State, Dictionary<int, IndexedElement> Elements) CaptureAccessibility(long windowId)
    {
        var emptyElements = new Dictionary<int, IndexedElement>();

        if (!IsAtSpiAvailable())
        {
            return (CreateFallbackState("AT-SPI2 Python bindings (python3-gi / Atspi) not detected; operating in screenshot-only mode."), emptyElements);
        }

        WindowDetails win;
        try
        {
            win = _windows.GetWindowDetails(windowId);
        }
        catch
        {
            return (CreateFallbackState("Window details unavailable for AT-SPI2 query."), emptyElements);
        }

        try
        {
            var res = ProcessRunner.Run(
                "python3",
                ["-c", CapturePythonScript, win.ProcessId.ToString(CultureInfo.InvariantCulture), win.Title ?? string.Empty],
                timeoutMs: 6000);

            if (res.ExitCode != 0 || string.IsNullOrWhiteSpace(res.Stdout))
            {
                return (CreateFallbackState("AT-SPI2 returned no accessible tree for this window; operating in screenshot-only mode."), emptyElements);
            }

            return ParseAtSpiCaptureJson(res.Stdout, win.ProcessId, win.Title ?? string.Empty);
        }
        catch
        {
            return (CreateFallbackState("AT-SPI2 query failed; operating in screenshot-only mode."), emptyElements);
        }
    }

    public void SetValue(IndexedElement target, string value)
    {
        if (!IsAtSpiAvailable())
        {
            throw new InvalidOperationException("AT-SPI2 is not available on this system. Use click + type_text instead.");
        }

        if (target.NativeElement is not AtSpiElementHandle handle)
        {
            throw new InvalidOperationException($"Element [{target.Index}] does not have an AT-SPI2 handle. Use click + type_text instead.");
        }

        string pathJson = JsonSerializer.Serialize(handle.PathIndices);
        var res = ProcessRunner.Run(
            "python3",
            ["-c", SetValuePythonScript, handle.ProcessId.ToString(CultureInfo.InvariantCulture), pathJson, value],
            timeoutMs: 5000);

        if (res.ExitCode != 0)
        {
            throw new InvalidOperationException($"AT-SPI2 set_value failed on [{target.Index}] ({target.Name}): {res.Stderr.Trim()}");
        }
    }

    public void PerformSecondaryAction(IndexedElement target, string action)
    {
        if (!IsAtSpiAvailable())
        {
            throw new InvalidOperationException("AT-SPI2 is not available on this system. Use click instead.");
        }

        if (target.NativeElement is not AtSpiElementHandle handle)
        {
            throw new InvalidOperationException($"Element [{target.Index}] does not have an AT-SPI2 handle.");
        }

        string pathJson = JsonSerializer.Serialize(handle.PathIndices);
        var res = ProcessRunner.Run(
            "python3",
            ["-c", SecondaryActionPythonScript, handle.ProcessId.ToString(CultureInfo.InvariantCulture), pathJson, action],
            timeoutMs: 5000);

        if (res.ExitCode != 0)
        {
            throw new InvalidOperationException($"AT-SPI2 secondary action '{action}' failed on [{target.Index}]: {res.Stderr.Trim()}");
        }
    }

    public static (AccessibilityState State, Dictionary<int, IndexedElement> Elements) ParseAtSpiCaptureJson(
        string json,
        int processId,
        string windowTitle)
    {
        var elements = new Dictionary<int, IndexedElement>();
        var treeSb = new StringBuilder();
        string? focusedElement = null;

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        if (root.TryGetProperty("focused", out var fProp) && fProp.ValueKind == JsonValueKind.String)
        {
            focusedElement = fProp.GetString();
        }

        if (root.TryGetProperty("elements", out var elArray) && elArray.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in elArray.EnumerateArray())
            {
                int index = item.TryGetProperty("index", out var idxP) ? idxP.GetInt32() : elements.Count;
                string role = item.TryGetProperty("role", out var roleP) ? roleP.GetString() ?? "Unknown" : "Unknown";
                string name = item.TryGetProperty("name", out var nameP) ? nameP.GetString() ?? string.Empty : string.Empty;
                int x = item.TryGetProperty("x", out var xP) ? xP.GetInt32() : 0;
                int y = item.TryGetProperty("y", out var yP) ? yP.GetInt32() : 0;
                int w = item.TryGetProperty("w", out var wP) ? wP.GetInt32() : 0;
                int h = item.TryGetProperty("h", out var hP) ? hP.GetInt32() : 0;
                int depth = item.TryGetProperty("depth", out var dP) ? dP.GetInt32() : 0;
                bool enabled = !item.TryGetProperty("enabled", out var enP) || enP.GetBoolean();
                bool focused = item.TryGetProperty("focused", out var foP) && foP.GetBoolean();

                var actions = new List<string>();
                if (item.TryGetProperty("actions", out var actP) && actP.ValueKind == JsonValueKind.Array)
                {
                    foreach (var a in actP.EnumerateArray())
                    {
                        string? actName = a.GetString();
                        if (!string.IsNullOrWhiteSpace(actName))
                        {
                            actions.Add(actName);
                        }
                    }
                }

                var pathList = new List<int>();
                if (item.TryGetProperty("path", out var pathP) && pathP.ValueKind == JsonValueKind.Array)
                {
                    foreach (var p in pathP.EnumerateArray())
                    {
                        if (p.TryGetInt32(out int pi)) pathList.Add(pi);
                    }
                }

                int centerX = w > 0 ? x + w / 2 : x;
                int centerY = h > 0 ? y + h / 2 : y;

                var indexed = new IndexedElement(
                    Index: index,
                    ControlType: role,
                    Name: name,
                    AutomationId: null,
                    ScreenX: centerX,
                    ScreenY: centerY,
                    Width: w,
                    Height: h,
                    IsEnabled: enabled,
                    HasFocus: focused,
                    SecondaryActions: actions,
                    NativeElement: new AtSpiElementHandle(processId, windowTitle, pathList.ToArray())
                );
                elements[index] = indexed;

                string indent = new string(' ', Math.Clamp(depth, 0, 12) * 2);
                string focusTag = focused ? " [focused]" : string.Empty;
                treeSb.AppendLine($"{indent}[{index}] {role} \"{name}\" ({centerX},{centerY} {w}x{h}){focusTag}");
            }
        }

        string treeText = treeSb.Length > 0
            ? treeSb.ToString().TrimEnd()
            : "[AT-SPI2 tree is empty for this window; use screenshot coordinates.]";

        return (new AccessibilityState(treeText, focusedElement, null, null, null), elements);
    }

    private bool IsAtSpiAvailable()
    {
        if (_atSpiAvailable.HasValue) return _atSpiAvailable.Value;
        if (!ProcessRunner.IsToolAvailable("python3"))
        {
            _atSpiAvailable = false;
            return false;
        }

        try
        {
            var res = ProcessRunner.Run(
                "python3",
                ["-c", "import gi; gi.require_version('Atspi', '2.0'); from gi.repository import Atspi; print('ok')"],
                timeoutMs: 3000);
            _atSpiAvailable = res.ExitCode == 0 && res.Stdout.Contains("ok", StringComparison.Ordinal);
        }
        catch
        {
            _atSpiAvailable = false;
        }

        return _atSpiAvailable.Value;
    }

    private static AccessibilityState CreateFallbackState(string note) =>
        new($"[{note}]", null, null, null, null);

    private const string CapturePythonScript = """
import json, sys
import gi
gi.require_version('Atspi', '2.0')
from gi.repository import Atspi

target_pid = int(sys.argv[1]) if len(sys.argv) > 1 else 0
target_title = sys.argv[2] if len(sys.argv) > 2 else ""

desktop = Atspi.get_desktop(0)
app_node = None
for i in range(desktop.get_child_count()):
    child = desktop.get_child_at_index(i)
    if child is None:
        continue
    try:
        if target_pid > 0 and child.get_process_id() == target_pid:
            app_node = child
            break
    except Exception:
        pass

if app_node is None:
    print(json.dumps({"elements": [], "focused": None}))
    sys.exit(0)

elements = []
focused_name = None
MAX_NODES = 300

def walk(node, path, depth):
    global focused_name
    if node is None or len(elements) >= MAX_NODES or depth > 14:
        return
    try:
        role = node.get_role_name() or "unknown"
        name = node.get_name() or ""
        state_set = node.get_state_set()
        enabled = state_set.contains(Atspi.StateType.ENABLED) if state_set else True
        focused = state_set.contains(Atspi.StateType.FOCUSED) if state_set else False
        showing = state_set.contains(Atspi.StateType.SHOWING) if state_set else True
        x = y = w = h = 0
        comp = node.get_component_iface()
        if comp is not None:
            rect = comp.get_extents(Atspi.CoordType.SCREEN)
            x, y, w, h = int(rect.x), int(rect.y), int(rect.width), int(rect.height)
        actions = []
        act_iface = node.get_action_iface()
        if act_iface is not None:
            for ai in range(act_iface.get_n_actions()):
                an = act_iface.get_action_name(ai)
                if an:
                    actions.append(an)
        if focused:
            focused_name = f"{role} \"{name}\""
        if showing and (name or actions or role in ("push button", "text", "entry", "check box", "radio button", "menu item", "combo box", "link", "page tab")):
            elements.append({
                "index": len(elements),
                "role": role,
                "name": name,
                "x": x, "y": y, "w": w, "h": h,
                "depth": depth,
                "enabled": enabled,
                "focused": focused,
                "actions": actions,
                "path": path
            })
        count = min(node.get_child_count(), 80)
        for ci in range(count):
            if len(elements) >= MAX_NODES:
                break
            walk(node.get_child_at_index(ci), path + [ci], depth + 1)
    except Exception:
        pass

walk(app_node, [], 0)
print(json.dumps({"elements": elements, "focused": focused_name}))
""";

    private const string SetValuePythonScript = """
import json, sys
import gi
gi.require_version('Atspi', '2.0')
from gi.repository import Atspi

target_pid = int(sys.argv[1])
path = json.loads(sys.argv[2])
value = sys.argv[3]

desktop = Atspi.get_desktop(0)
node = None
for i in range(desktop.get_child_count()):
    child = desktop.get_child_at_index(i)
    if child is not None and child.get_process_id() == target_pid:
        node = child
        break

if node is None:
    sys.stderr.write("Application not found in AT-SPI2")
    sys.exit(1)

for idx in path:
    node = node.get_child_at_index(idx)
    if node is None:
        sys.stderr.write("Element path no longer valid")
        sys.exit(1)

editable = node.get_editable_text_iface()
if editable is None:
    sys.stderr.write("Element does not support EditableText")
    sys.exit(1)

editable.set_text_contents(value)
""";

    private const string SecondaryActionPythonScript = """
import json, sys
import gi
gi.require_version('Atspi', '2.0')
from gi.repository import Atspi

target_pid = int(sys.argv[1])
path = json.loads(sys.argv[2])
action_name = sys.argv[3].lower()

desktop = Atspi.get_desktop(0)
node = None
for i in range(desktop.get_child_count()):
    child = desktop.get_child_at_index(i)
    if child is not None and child.get_process_id() == target_pid:
        node = child
        break

if node is None:
    sys.stderr.write("Application not found in AT-SPI2")
    sys.exit(1)

for idx in path:
    node = node.get_child_at_index(idx)
    if node is None:
        sys.stderr.write("Element path no longer valid")
        sys.exit(1)

act = node.get_action_iface()
if act is None:
    sys.stderr.write("Element does not support AT-SPI2 Action interface")
    sys.exit(1)

for i in range(act.get_n_actions()):
    name = (act.get_action_name(i) or "").lower()
    if name == action_name or action_name in name:
        act.do_action(i)
        sys.exit(0)

sys.stderr.write(f"Action '{action_name}' not found on element")
sys.exit(1)
""";
}
