namespace ComputerUse.Core.Services;

public readonly record struct KeyInfo(ushort WindowsVk, bool WindowsExtended, string X11Keysym, int LinuxEvdevCode);

public static class KeyMap
{
    // Linux input-event-codes.h keycode mappings alongside Windows VK + X11 keysyms
    private static readonly Dictionary<string, KeyInfo> Map = new(StringComparer.OrdinalIgnoreCase)
    {
        // Modifiers
        ["ctrl"] = new(0xA2, false, "Control_L", 29),
        ["control"] = new(0xA2, false, "Control_L", 29),
        ["control_l"] = new(0xA2, false, "Control_L", 29),
        ["control_r"] = new(0xA3, true, "Control_R", 97),
        ["shift"] = new(0xA0, false, "Shift_L", 42),
        ["shift_l"] = new(0xA0, false, "Shift_L", 42),
        ["shift_r"] = new(0xA1, true, "Shift_R", 54),
        ["alt"] = new(0xA4, false, "Alt_L", 56),
        ["alt_l"] = new(0xA4, false, "Alt_L", 56),
        ["alt_r"] = new(0xA5, true, "Alt_R", 100),

        // Navigation & editing
        ["return"] = new(0x0D, false, "Return", 28),
        ["enter"] = new(0x0D, false, "Return", 28),
        ["kp_enter"] = new(0x0D, true, "KP_Enter", 96),
        ["numpad_enter"] = new(0x0D, true, "KP_Enter", 96),
        ["tab"] = new(0x09, false, "Tab", 15),
        ["space"] = new(0x20, false, "space", 57),
        ["backspace"] = new(0x08, false, "BackSpace", 14),
        ["escape"] = new(0x1B, false, "Escape", 1),
        ["esc"] = new(0x1B, false, "Escape", 1),
        ["delete"] = new(0x2E, true, "Delete", 111),
        ["del"] = new(0x2E, true, "Delete", 111),
        ["insert"] = new(0x2D, true, "Insert", 110),
        ["home"] = new(0x24, true, "Home", 102),
        ["end"] = new(0x23, true, "End", 107),
        ["page_up"] = new(0x21, true, "Page_Up", 104),
        ["pageup"] = new(0x21, true, "Page_Up", 104),
        ["prior"] = new(0x21, true, "Page_Up", 104),
        ["page_down"] = new(0x22, true, "Page_Down", 109),
        ["pagedown"] = new(0x22, true, "Page_Down", 109),
        ["next"] = new(0x22, true, "Page_Down", 109),
        ["left"] = new(0x25, true, "Left", 105),
        ["up"] = new(0x26, true, "Up", 103),
        ["right"] = new(0x27, true, "Right", 106),
        ["down"] = new(0x28, true, "Down", 108),
        ["caps_lock"] = new(0x14, false, "Caps_Lock", 58),
        ["capslock"] = new(0x14, false, "Caps_Lock", 58),
        ["num_lock"] = new(0x90, true, "Num_Lock", 69),
        ["scroll_lock"] = new(0x91, false, "Scroll_Lock", 70),
        ["print"] = new(0x2C, true, "Print", 99),
        ["pause"] = new(0x13, false, "Pause", 119),

        // Punctuation aliases
        ["period"] = new(0xBE, false, "period", 52),
        ["greater"] = new(0xBE, false, "greater", 52),
        ["."] = new(0xBE, false, "period", 52),
        ["comma"] = new(0xBC, false, "comma", 51),
        ["less"] = new(0xBC, false, "less", 51),
        [","] = new(0xBC, false, "comma", 51),
        ["slash"] = new(0xBF, false, "slash", 53),
        ["question"] = new(0xBF, false, "question", 53),
        ["/"] = new(0xBF, false, "slash", 53),
        ["backslash"] = new(0xDC, false, "backslash", 43),
        ["bar"] = new(0xDC, false, "bar", 43),
        ["\\"] = new(0xDC, false, "backslash", 43),
        ["semicolon"] = new(0xBA, false, "semicolon", 39),
        ["colon"] = new(0xBA, false, "colon", 39),
        [";"] = new(0xBA, false, "semicolon", 39),
        ["apostrophe"] = new(0xDE, false, "apostrophe", 40),
        ["quotedbl"] = new(0xDE, false, "quotedbl", 40),
        ["'"] = new(0xDE, false, "apostrophe", 40),
        ["minus"] = new(0xBD, false, "minus", 12),
        ["underscore"] = new(0xBD, false, "underscore", 12),
        ["-"] = new(0xBD, false, "minus", 12),
        ["equal"] = new(0xBB, false, "equal", 13),
        ["plus"] = new(0xBB, false, "plus", 13),
        ["="] = new(0xBB, false, "equal", 13),
        ["bracketleft"] = new(0xDB, false, "bracketleft", 26),
        ["braceleft"] = new(0xDB, false, "braceleft", 26),
        ["["] = new(0xDB, false, "bracketleft", 26),
        ["bracketright"] = new(0xDD, false, "bracketright", 27),
        ["braceright"] = new(0xDD, false, "braceright", 27),
        ["]"] = new(0xDD, false, "bracketright", 27),
        ["grave"] = new(0xC0, false, "grave", 41),
        ["asciitilde"] = new(0xC0, false, "asciitilde", 41),
        ["`"] = new(0xC0, false, "grave", 41),

        // Numpad
        ["kp_0"] = new(0x60, false, "KP_0", 82), ["numpad_0"] = new(0x60, false, "KP_0", 82),
        ["kp_1"] = new(0x61, false, "KP_1", 79), ["numpad_1"] = new(0x61, false, "KP_1", 79),
        ["kp_2"] = new(0x62, false, "KP_2", 80), ["numpad_2"] = new(0x62, false, "KP_2", 80),
        ["kp_3"] = new(0x63, false, "KP_3", 81), ["numpad_3"] = new(0x63, false, "KP_3", 81),
        ["kp_4"] = new(0x64, false, "KP_4", 75), ["numpad_4"] = new(0x64, false, "KP_4", 75),
        ["kp_5"] = new(0x65, false, "KP_5", 76), ["numpad_5"] = new(0x65, false, "KP_5", 76),
        ["kp_6"] = new(0x66, false, "KP_6", 77), ["numpad_6"] = new(0x66, false, "KP_6", 77),
        ["kp_7"] = new(0x67, false, "KP_7", 71), ["numpad_7"] = new(0x67, false, "KP_7", 71),
        ["kp_8"] = new(0x68, false, "KP_8", 72), ["numpad_8"] = new(0x68, false, "KP_8", 72),
        ["kp_9"] = new(0x69, false, "KP_9", 73), ["numpad_9"] = new(0x69, false, "KP_9", 73),
        ["kp_multiply"] = new(0x6A, false, "KP_Multiply", 55), ["numpad_multiply"] = new(0x6A, false, "KP_Multiply", 55),
        ["kp_add"] = new(0x6B, false, "KP_Add", 78), ["numpad_add"] = new(0x6B, false, "KP_Add", 78),
        ["kp_subtract"] = new(0x6D, false, "KP_Subtract", 74), ["numpad_subtract"] = new(0x6D, false, "KP_Subtract", 74),
        ["kp_decimal"] = new(0x6E, false, "KP_Decimal", 83), ["numpad_decimal"] = new(0x6E, false, "KP_Decimal", 83),
        ["kp_divide"] = new(0x6F, true, "KP_Divide", 98), ["numpad_divide"] = new(0x6F, true, "KP_Divide", 98),
    };

    private static readonly Dictionary<char, int> AlphaNumericEvdev = new()
    {
        ['1'] = 2, ['2'] = 3, ['3'] = 4, ['4'] = 5, ['5'] = 6,
        ['6'] = 7, ['7'] = 8, ['8'] = 9, ['9'] = 10, ['0'] = 11,
        ['Q'] = 16, ['W'] = 17, ['E'] = 18, ['R'] = 19, ['T'] = 20, ['Y'] = 21, ['U'] = 22, ['I'] = 23, ['O'] = 24, ['P'] = 25,
        ['A'] = 30, ['S'] = 31, ['D'] = 32, ['F'] = 33, ['G'] = 34, ['H'] = 35, ['J'] = 36, ['K'] = 37, ['L'] = 38,
        ['Z'] = 44, ['X'] = 45, ['C'] = 46, ['V'] = 47, ['B'] = 48, ['N'] = 49, ['M'] = 50
    };

    private static readonly int[] FunctionKeyEvdev =
    {
        0,
        59, 60, 61, 62, 63, 64, 65, 66, 67, 68, // F1..F10
        87, 88,                                  // F11..F12
        183, 184, 185, 186, 187, 188, 189, 190, 191, 192, 193, 194 // F13..F24
    };

    static KeyMap()
    {
        for (int i = 1; i <= 24; i++)
        {
            Map[$"f{i}"] = new((ushort)(0x6F + i), false, $"F{i}", FunctionKeyEvdev[i]);
        }
    }

    public static List<(ushort Vk, bool Extended)> ParseChord(string chord)
    {
        var infos = ParseChordInfo(chord);
        var result = new List<(ushort Vk, bool Extended)>(infos.Count);
        foreach (var info in infos)
        {
            result.Add((info.WindowsVk, info.WindowsExtended));
        }
        return result;
    }

    public static (ushort Vk, bool Extended) ResolveSingleKey(string token)
    {
        var info = ResolveKeyInfo(token);
        return (info.WindowsVk, info.WindowsExtended);
    }

    public static List<KeyInfo> ParseChordInfo(string chord)
    {
        var tokens = chord.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length == 0)
        {
            throw new ArgumentException("Key chord cannot be empty.");
        }

        var result = new List<KeyInfo>(tokens.Length);
        foreach (var token in tokens)
        {
            result.Add(ResolveKeyInfo(token));
        }
        return result;
    }

    public static KeyInfo ResolveKeyInfo(string token)
    {
        if (Map.TryGetValue(token, out var found))
        {
            return found;
        }

        if (token.Length == 1)
        {
            char upper = char.ToUpperInvariant(token[0]);
            if (upper is >= 'A' and <= 'Z' && AlphaNumericEvdev.TryGetValue(upper, out int letterEvdev))
            {
                return new KeyInfo((ushort)upper, false, char.ToLowerInvariant(token[0]).ToString(), letterEvdev);
            }
            if (upper is >= '0' and <= '9' && AlphaNumericEvdev.TryGetValue(upper, out int digitEvdev))
            {
                return new KeyInfo((ushort)upper, false, upper.ToString(), digitEvdev);
            }
        }

        throw new ArgumentException($"Unsupported key token '{token}'. Use standard X11 keysyms or Windows key names (e.g. Return, Tab, Control_L+a, KP_0).");
    }

    public static string ToX11Chord(string chord)
    {
        var infos = ParseChordInfo(chord);
        return string.Join("+", infos.Select(k => k.X11Keysym));
    }

    public static List<int> ToEvdevCodes(string chord)
    {
        var infos = ParseChordInfo(chord);
        return infos.Select(k => k.LinuxEvdevCode).ToList();
    }
}
