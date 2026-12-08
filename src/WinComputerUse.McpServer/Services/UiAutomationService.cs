using System.Text;
using System.Windows.Automation;
using ComputerUse.Core.Abstractions;
using ComputerUse.Core.Models;

namespace WinComputerUse.McpServer.Services;

public sealed class UiAutomationService : IAccessibilityService
{
    private const int MaxNodes = 350;
    private const int MaxDepth = 10;
    private const int MaxDocumentTextLength = 6000;

    public (AccessibilityState State, Dictionary<int, IndexedElement> Elements) CaptureAccessibility(long windowId)
    {
        var elements = new Dictionary<int, IndexedElement>();
        var treeBuilder = new StringBuilder();
        string? focusedElementLine = null;
        string? selectedText = null;
        var selectedElements = new List<string>();
        string? documentText = null;

        nint hWnd = new(windowId);
        AutomationElement? root;
        try
        {
            root = AutomationElement.FromHandle(hWnd);
        }
        catch (Exception ex)
        {
            return (new AccessibilityState($"[UIA unavailable: {ex.Message}]", null, null, null, null), elements);
        }

        if (root == null)
        {
            return (new AccessibilityState("[UIA root element not found]", null, null, null, null), elements);
        }

        int nextIndex = 0;
        var deadline = DateTime.UtcNow.AddSeconds(4);

        WalkElement(root, 0);

        // Try focused element directly if not captured during walk
        if (focusedElementLine == null)
        {
            try
            {
                var focused = AutomationElement.FocusedElement;
                if (focused != null && focused.Current.NativeWindowHandle != 0)
                {
                    focusedElementLine = FormatElementSummary(focused, -1);
                }
            }
            catch
            {
                // Ignore transient UIA focus errors
            }
        }

        var state = new AccessibilityState(
            Tree: treeBuilder.ToString().TrimEnd(),
            FocusedElement: focusedElementLine,
            SelectedText: string.IsNullOrEmpty(selectedText) ? null : selectedText,
            SelectedElements: selectedElements.Count > 0 ? selectedElements : null,
            DocumentText: string.IsNullOrEmpty(documentText) ? null : documentText
        );

        return (state, elements);

        void WalkElement(AutomationElement el, int depth)
        {
            if (depth > MaxDepth || nextIndex >= MaxNodes || DateTime.UtcNow > deadline) return;

            AutomationElement.AutomationElementInformation cur;
            try
            {
                cur = el.Current;
            }
            catch
            {
                return;
            }

            if (cur.IsOffscreen) return;

            string controlType = cur.ControlType?.ProgrammaticName?.Replace("ControlType.", "") ?? "Unknown";
            string name = SanitizeText(cur.Name, 120);
            string autoId = SanitizeText(cur.AutomationId, 60);
            var rect = cur.BoundingRectangle;

            bool hasBounds = !rect.IsEmpty && !double.IsInfinity(rect.Width) && rect.Width > 0 && rect.Height > 0;
            bool isFocused = cur.HasKeyboardFocus;

            var secondaryActions = GetSecondaryActions(el);
            string? valuePreview = TryGetValue(el);

            // Extract document / selection text from TextPattern controls
            if (el.TryGetCurrentPattern(TextPattern.Pattern, out var textPatObj) && textPatObj is TextPattern textPat)
            {
                try
                {
                    if (selectedText == null)
                    {
                        var selRanges = textPat.GetSelection();
                        if (selRanges != null && selRanges.Length > 0)
                        {
                            var sel = selRanges[0].GetText(500);
                            if (!string.IsNullOrEmpty(sel)) selectedText = sel;
                        }
                    }

                    if (documentText == null && (controlType is "Document" or "Edit" || isFocused))
                    {
                        var docText = textPat.DocumentRange.GetText(MaxDocumentTextLength);
                        if (!string.IsNullOrWhiteSpace(docText))
                        {
                            documentText = docText.Length >= MaxDocumentTextLength
                                ? docText[..MaxDocumentTextLength] + "…[truncated]"
                                : docText;
                        }
                    }
                }
                catch
                {
                    // Ignore inaccessible text ranges
                }
            }

            // SelectionItem state
            bool isSelected = false;
            if (el.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var selItemObj) && selItemObj is SelectionItemPattern selItem)
            {
                try { isSelected = selItem.Current.IsSelected; } catch { }
            }

            bool isInteresting = IsInteractiveOrInformative(controlType, name, valuePreview, isFocused, secondaryActions.Count > 0);
            if (isInteresting && hasBounds)
            {
                int idx = nextIndex++;
                int centerX = (int)Math.Round(rect.Left + rect.Width / 2.0);
                int centerY = (int)Math.Round(rect.Top + rect.Height / 2.0);

                var indexed = new IndexedElement(
                    Index: idx,
                    ControlType: controlType,
                    Name: name,
                    AutomationId: string.IsNullOrEmpty(autoId) ? null : autoId,
                    ScreenX: centerX,
                    ScreenY: centerY,
                    Width: (int)Math.Round(rect.Width),
                    Height: (int)Math.Round(rect.Height),
                    IsEnabled: cur.IsEnabled,
                    HasFocus: isFocused,
                    SecondaryActions: secondaryActions,
                    NativeElement: el
                );
                elements[idx] = indexed;

                string line = FormatIndexedLine(indexed, valuePreview, isSelected);
                treeBuilder.Append(new string(' ', depth * 2));
                treeBuilder.AppendLine(line);

                if (isFocused) focusedElementLine = line;
                if (isSelected && selectedElements.Count < 20) selectedElements.Add(line);
            }

            AutomationElement? child;
            try
            {
                child = TreeWalker.ControlViewWalker.GetFirstChild(el);
            }
            catch
            {
                return;
            }

            while (child != null && nextIndex < MaxNodes && DateTime.UtcNow <= deadline)
            {
                WalkElement(child, depth + 1);
                try
                {
                    child = TreeWalker.ControlViewWalker.GetNextSibling(child);
                }
                catch
                {
                    break;
                }
            }
        }
    }

    public void SetValue(IndexedElement target, string value)
    {
        if (target.NativeElement is not AutomationElement el)
        {
            throw new InvalidOperationException($"Element index {target.Index} no longer holds a live UIA reference. Refresh get_window_state.");
        }

        if (el.TryGetCurrentPattern(ValuePattern.Pattern, out var patObj) && patObj is ValuePattern valuePat)
        {
            if (valuePat.Current.IsReadOnly)
            {
                throw new InvalidOperationException($"Element [{target.Index}] '{target.Name}' is read-only.");
            }
            valuePat.SetValue(value);
            return;
        }

        throw new InvalidOperationException($"Element [{target.Index}] ({target.ControlType}) does not support ValuePattern. Click it and use type_text instead.");
    }

    public void PerformSecondaryAction(IndexedElement target, string action)
    {
        if (target.NativeElement is not AutomationElement el)
        {
            throw new InvalidOperationException($"Element index {target.Index} no longer holds a live UIA reference. Refresh get_window_state.");
        }

        string normalized = action.Trim();

        if (normalized.Equals("Expand", StringComparison.OrdinalIgnoreCase) &&
            el.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out var expObj) && expObj is ExpandCollapsePattern exp)
        {
            exp.Expand();
            return;
        }

        if (normalized.Equals("Collapse", StringComparison.OrdinalIgnoreCase) &&
            el.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out var colObj) && colObj is ExpandCollapsePattern col)
        {
            col.Collapse();
            return;
        }

        if (normalized.Equals("Toggle", StringComparison.OrdinalIgnoreCase) &&
            el.TryGetCurrentPattern(TogglePattern.Pattern, out var togObj) && togObj is TogglePattern tog)
        {
            tog.Toggle();
            return;
        }

        if (normalized.Equals("Select", StringComparison.OrdinalIgnoreCase) &&
            el.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var selObj) && selObj is SelectionItemPattern sel)
        {
            sel.Select();
            return;
        }

        if ((normalized.Equals("Invoke", StringComparison.OrdinalIgnoreCase) ||
             normalized.Equals("Raise", StringComparison.OrdinalIgnoreCase)) &&
            el.TryGetCurrentPattern(InvokePattern.Pattern, out var invObj) && invObj is InvokePattern inv)
        {
            inv.Invoke();
            return;
        }

        if (normalized.StartsWith("Scroll", StringComparison.OrdinalIgnoreCase) &&
            el.TryGetCurrentPattern(ScrollPattern.Pattern, out var scrObj) && scrObj is ScrollPattern scr)
        {
            if (normalized.Equals("Scroll Up", StringComparison.OrdinalIgnoreCase))
            {
                scr.ScrollVertical(ScrollAmount.LargeDecrement);
                return;
            }
            if (normalized.Equals("Scroll Down", StringComparison.OrdinalIgnoreCase))
            {
                scr.ScrollVertical(ScrollAmount.LargeIncrement);
                return;
            }
            if (normalized.Equals("Scroll Left", StringComparison.OrdinalIgnoreCase))
            {
                scr.ScrollHorizontal(ScrollAmount.LargeDecrement);
                return;
            }
            if (normalized.Equals("Scroll Right", StringComparison.OrdinalIgnoreCase))
            {
                scr.ScrollHorizontal(ScrollAmount.LargeIncrement);
                return;
            }
        }

        throw new InvalidOperationException(
            $"Action '{action}' is not supported on element [{target.Index}] ({target.ControlType}). Available: {string.Join(", ", target.SecondaryActions)}");
    }

    private static List<string> GetSecondaryActions(AutomationElement el)
    {
        var actions = new List<string>();
        try
        {
            if (el.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out _))
            {
                actions.Add("Expand");
                actions.Add("Collapse");
            }
            if (el.TryGetCurrentPattern(TogglePattern.Pattern, out _))
            {
                actions.Add("Toggle");
            }
            if (el.TryGetCurrentPattern(SelectionItemPattern.Pattern, out _))
            {
                actions.Add("Select");
            }
            if (el.TryGetCurrentPattern(ScrollPattern.Pattern, out var scrObj) && scrObj is ScrollPattern scr)
            {
                if (scr.Current.VerticallyScrollable)
                {
                    actions.Add("Scroll Up");
                    actions.Add("Scroll Down");
                }
                if (scr.Current.HorizontallyScrollable)
                {
                    actions.Add("Scroll Left");
                    actions.Add("Scroll Right");
                }
            }
            if (el.TryGetCurrentPattern(InvokePattern.Pattern, out _))
            {
                actions.Add("Invoke");
            }
        }
        catch
        {
            // Ignore pattern query errors
        }
        return actions;
    }

    private static string? TryGetValue(AutomationElement el)
    {
        try
        {
            if (el.TryGetCurrentPattern(ValuePattern.Pattern, out var valObj) && valObj is ValuePattern vp)
            {
                return SanitizeText(vp.Current.Value, 120);
            }
        }
        catch { }
        return null;
    }

    private static bool IsInteractiveOrInformative(string controlType, string name, string? value, bool isFocused, bool hasSecondary)
    {
        if (isFocused || hasSecondary) return true;
        if (controlType is "Button" or "Edit" or "Document" or "CheckBox" or "RadioButton" or "ComboBox"
            or "MenuItem" or "TabItem" or "ListItem" or "TreeItem" or "Hyperlink" or "Slider" or "DataItem")
        {
            return true;
        }
        return !string.IsNullOrWhiteSpace(name) || !string.IsNullOrWhiteSpace(value);
    }

    private static string FormatIndexedLine(IndexedElement el, string? valuePreview, bool isSelected)
    {
        var sb = new StringBuilder();
        sb.Append('[').Append(el.Index).Append("] ").Append(el.ControlType);
        if (!string.IsNullOrEmpty(el.Name)) sb.Append(" \"").Append(el.Name).Append('"');
        if (!string.IsNullOrEmpty(valuePreview) && valuePreview != el.Name) sb.Append(" val=\"").Append(valuePreview).Append('"');
        if (el.HasFocus) sb.Append(" [focused]");
        if (isSelected) sb.Append(" [selected]");
        if (!el.IsEnabled) sb.Append(" [disabled]");
        if (el.SecondaryActions.Count > 0) sb.Append(" actions=(").Append(string.Join(",", el.SecondaryActions)).Append(')');
        return sb.ToString();
    }

    private static string FormatElementSummary(AutomationElement el, int index)
    {
        try
        {
            var c = el.Current;
            string ct = c.ControlType?.ProgrammaticName?.Replace("ControlType.", "") ?? "Unknown";
            string name = SanitizeText(c.Name, 120);
            return index >= 0 ? $"[{index}] {ct} \"{name}\" [focused]" : $"{ct} \"{name}\" [focused]";
        }
        catch
        {
            return "Unknown [focused]";
        }
    }

    private static string SanitizeText(string? text, int maxLen)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var clean = text.Replace("\r", " ").Replace("\n", " ").Trim();
        return clean.Length > maxLen ? clean[..maxLen] + "…" : clean;
    }
}
