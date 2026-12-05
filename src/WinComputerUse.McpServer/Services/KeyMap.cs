namespace WinComputerUse.McpServer.Services;

public static class KeyMap
{
    private static readonly Dictionary<string, (ushort Vk, bool Extended)> Map = new(StringComparer.OrdinalIgnoreCase)
    {
        // Modifiers
        ["ctrl"] = (0xA2, false),
        ["control"] = (0xA2, false),
        ["control_l"] = (0xA2, false),
        ["control_r"] = (0xA3, true),
        ["shift"] = (0xA0, false),
        ["shift_l"] = (0xA0, false),
        ["shift_r"] = (0xA1, true),
        ["alt"] = (0xA4, false),
        ["alt_l"] = (0xA4, false),
        ["alt_r"] = (0xA5, true),

        // Navigation & editing
        ["return"] = (0x0D, false),
        ["enter"] = (0x0D, false),
        ["kp_enter"] = (0x0D, true),
        ["numpad_enter"] = (0x0D, true),
        ["tab"] = (0x09, false),
        ["space"] = (0x20, false),
        ["backspace"] = (0x08, false),
        ["escape"] = (0x1B, false),
        ["esc"] = (0x1B, false),
        ["delete"] = (0x2E, true),
        ["del"] = (0x2E, true),
        ["insert"] = (0x2D, true),
        ["home"] = (0x24, true),
        ["end"] = (0x23, true),
        ["page_up"] = (0x21, true),
        ["pageup"] = (0x21, true),
        ["prior"] = (0x21, true),
        ["page_down"] = (0x22, true),
        ["pagedown"] = (0x22, true),
        ["next"] = (0x22, true),
        ["left"] = (0x25, true),
        ["up"] = (0x26, true),
        ["right"] = (0x27, true),
        ["down"] = (0x28, true),
        ["caps_lock"] = (0x14, false),
        ["capslock"] = (0x14, false),
        ["num_lock"] = (0x90, true),
        ["scroll_lock"] = (0x91, false),
        ["print"] = (0x2C, true),
        ["pause"] = (0x13, false),

        // Punctuation aliases
        ["period"] = (0xBE, false),
        ["greater"] = (0xBE, false),
        ["."] = (0xBE, false),
        ["comma"] = (0xBC, false),
        ["less"] = (0xBC, false),
        [","] = (0xBC, false),
        ["slash"] = (0xBF, false),
        ["question"] = (0xBF, false),
        ["/"] = (0xBF, false),
        ["backslash"] = (0xDC, false),
        ["bar"] = (0xDC, false),
        ["\\"] = (0xDC, false),
        ["semicolon"] = (0xBA, false),
        ["colon"] = (0xBA, false),
        [";"] = (0xBA, false),
        ["apostrophe"] = (0xDE, false),
        ["quotedbl"] = (0xDE, false),
        ["'"] = (0xDE, false),
        ["minus"] = (0xBD, false),
        ["underscore"] = (0xBD, false),
        ["-"] = (0xBD, false),
        ["equal"] = (0xBB, false),
        ["plus"] = (0xBB, false),
        ["="] = (0xBB, false),
        ["bracketleft"] = (0xDB, false),
        ["braceleft"] = (0xDB, false),
        ["["] = (0xDB, false),
        ["bracketright"] = (0xDD, false),
        ["braceright"] = (0xDD, false),
        ["]"] = (0xDD, false),
        ["grave"] = (0xC0, false),
        ["asciitilde"] = (0xC0, false),
        ["`"] = (0xC0, false),

        // Numpad
        ["kp_0"] = (0x60, false), ["numpad_0"] = (0x60, false),
        ["kp_1"] = (0x61, false), ["numpad_1"] = (0x61, false),
        ["kp_2"] = (0x62, false), ["numpad_2"] = (0x62, false),
        ["kp_3"] = (0x63, false), ["numpad_3"] = (0x63, false),
        ["kp_4"] = (0x64, false), ["numpad_4"] = (0x64, false),
        ["kp_5"] = (0x65, false), ["numpad_5"] = (0x65, false),
        ["kp_6"] = (0x66, false), ["numpad_6"] = (0x66, false),
        ["kp_7"] = (0x67, false), ["numpad_7"] = (0x67, false),
        ["kp_8"] = (0x68, false), ["numpad_8"] = (0x68, false),
        ["kp_9"] = (0x69, false), ["numpad_9"] = (0x69, false),
        ["kp_multiply"] = (0x6A, false), ["numpad_multiply"] = (0x6A, false),
        ["kp_add"] = (0x6B, false), ["numpad_add"] = (0x6B, false),
        ["kp_subtract"] = (0x6D, false), ["numpad_subtract"] = (0x6D, false),
        ["kp_decimal"] = (0x6E, false), ["numpad_decimal"] = (0x6E, false),
        ["kp_divide"] = (0x6F, true), ["numpad_divide"] = (0x6F, true),
    };

    static KeyMap()
    {
        for (int i = 1; i <= 24; i++)
        {
            Map[$"f{i}"] = ((ushort)(0x6F + i), false);
        }
    }

    public static List<(ushort Vk, bool Extended)> ParseChord(string chord)
    {
        var tokens = chord.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length == 0)
        {
            throw new ArgumentException("Key chord cannot be empty.");
        }

        var result = new List<(ushort Vk, bool Extended)>(tokens.Length);
        foreach (var token in tokens)
        {
            result.Add(ResolveSingleKey(token));
        }
        return result;
    }

    public static (ushort Vk, bool Extended) ResolveSingleKey(string token)
    {
        if (Map.TryGetValue(token, out var found))
        {
            return found;
        }

        if (token.Length == 1)
        {
            char c = char.ToUpperInvariant(token[0]);
            if (c is >= 'A' and <= 'Z') return ((ushort)c, false);
            if (c is >= '0' and <= '9') return ((ushort)c, false);
        }

        throw new ArgumentException($"Unsupported key token '{token}'. Use standard X11 keysyms or Windows key names (e.g. Return, Tab, Control_L+a, KP_0).");
    }
}
