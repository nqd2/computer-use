using System.Text;

namespace ComputerUse.Core.Overlay;

public static class ActionLabelFormatter
{
    public const string ThinkingLabel = "Thinking...";
    public const int MaxLength = 34;

    public static string FormatClick(string mouseButton, int clickCount, string? elementName)
    {
        string verb = NormalizeButtonVerb(mouseButton, clickCount);
        string cleanName = CleanText(elementName);
        if (cleanName.Length == 0)
        {
            return verb;
        }

        return Truncate($"{verb} on \"{cleanName}\"");
    }

    public static string FormatHover(string? elementName)
    {
        string cleanName = CleanText(elementName);
        if (cleanName.Length == 0)
        {
            return "Move cursor";
        }

        return Truncate($"Hover over \"{cleanName}\"");
    }

    public static string FormatTypeText(string text)
    {
        string clean = CleanText(text);
        if (clean.Length == 0)
        {
            return "Type text";
        }

        return Truncate($"Type \"{clean}\"");
    }

    public static string FormatPressKey(string keyChord)
    {
        string raw = CleanText(keyChord);
        if (raw.Length == 0)
        {
            return "Press key";
        }

        var parts = raw.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            return "Press key";
        }

        for (int i = 0; i < parts.Length; i++)
        {
            parts[i] = NormalizeKeyToken(parts[i]);
        }

        return Truncate($"Press {string.Join("+", parts)}");
    }

    public static string FormatScroll(int scrollX, int scrollY)
    {
        if (Math.Abs(scrollY) >= Math.Abs(scrollX) && scrollY != 0)
        {
            return scrollY > 0 ? "Scroll down" : "Scroll up";
        }

        if (scrollX != 0)
        {
            return scrollX > 0 ? "Scroll right" : "Scroll left";
        }

        return "Scroll";
    }

    public static string FormatDrag() => "Drag";

    public static string FormatSetValue(string? elementName, string value)
    {
        string cleanName = CleanText(elementName);
        string cleanValue = CleanText(value);

        if (cleanName.Length > 0 && cleanValue.Length > 0)
        {
            return Truncate($"Set \"{cleanName}\" to \"{cleanValue}\"");
        }

        if (cleanName.Length > 0)
        {
            return Truncate($"Set \"{cleanName}\"");
        }

        if (cleanValue.Length > 0)
        {
            return Truncate($"Set value to \"{cleanValue}\"");
        }

        return "Set value";
    }

    public static string FormatSecondaryAction(string action, string? elementName)
    {
        string cleanAction = CleanText(action);
        string verb = cleanAction.Length == 0
            ? "Perform action"
            : char.ToUpperInvariant(cleanAction[0]) + cleanAction[1..].ToLowerInvariant();

        string cleanName = CleanText(elementName);
        if (cleanName.Length == 0)
        {
            return Truncate(verb);
        }

        return Truncate($"{verb} \"{cleanName}\"");
    }

    private static string NormalizeButtonVerb(string? mouseButton, int clickCount)
    {
        if (string.Equals(mouseButton, "right", StringComparison.OrdinalIgnoreCase))
        {
            return "Right-click";
        }

        if (string.Equals(mouseButton, "middle", StringComparison.OrdinalIgnoreCase))
        {
            return "Middle-click";
        }

        return clickCount >= 2 ? "Double-click" : "Click";
    }

    private static string NormalizeKeyToken(string token)
    {
        string lower = token.Trim().ToLowerInvariant();
        return lower switch
        {
            "control_l" or "control_r" or "control" or "ctrl" or "lcontrol" or "rcontrol" => "Ctrl",
            "shift_l" or "shift_r" or "shift" or "lshift" or "rshift" => "Shift",
            "alt_l" or "alt_r" or "alt" or "menu" or "lmenu" or "rmenu" => "Alt",
            "super_l" or "super_r" or "meta_l" or "meta_r" or "win" or "lwin" or "rwin" => "Win",
            "return" or "enter" => "Enter",
            "escape" or "esc" => "Esc",
            "backspace" or "back" => "Backspace",
            "delete" or "del" => "Delete",
            "tab" => "Tab",
            "space" => "Space",
            "page_up" or "pageup" or "prior" => "PageUp",
            "page_down" or "pagedown" or "next" => "PageDown",
            "up" => "Up",
            "down" => "Down",
            "left" => "Left",
            "right" => "Right",
            "home" => "Home",
            "end" => "End",
            "insert" or "ins" => "Insert",
            "period" => ".",
            "comma" => ",",
            "minus" => "-",
            "plus" => "+",
            "slash" => "/",
            "backslash" => "\\",
            _ when lower.Length == 1 => lower.ToUpperInvariant(),
            _ when lower.Length is >= 2 and <= 3 && lower[0] == 'f' && int.TryParse(lower[1..], out int fn) && fn is >= 1 and <= 24 => $"F{fn}",
            _ => char.ToUpperInvariant(token[0]) + token[1..]
        };
    }

    private static string CleanText(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(input.Length);
        bool prevWasSpace = false;
        foreach (char ch in input)
        {
            if (char.IsControl(ch) || char.IsWhiteSpace(ch))
            {
                if (sb.Length > 0 && !prevWasSpace)
                {
                    sb.Append(' ');
                    prevWasSpace = true;
                }
            }
            else
            {
                sb.Append(ch);
                prevWasSpace = false;
            }
        }

        return sb.ToString().Trim();
    }

    private static string Truncate(string text, int maxLength = MaxLength)
    {
        if (text.Length <= maxLength)
        {
            return text;
        }

        int cut = Math.Max(1, maxLength - 3);
        return text[..cut].TrimEnd() + "...";
    }
}
