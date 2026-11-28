namespace Fokusplatz.Core;

[Flags]
public enum HotkeyMods { None = 0, Alt = 1, Strg = 2, Umschalt = 4, Win = 8 }

public readonly record struct Hotkey(HotkeyMods Mods, int VirtualKey)
{
    public override string ToString() => Hotkeys.Format(Mods, VirtualKey);
}

/// <summary>Parses and formats shortcuts like "Strg+Alt+1" (virtual key codes as used by RegisterHotKey).</summary>
public static class Hotkeys
{
    public static string KeyName(int vk) => vk switch
    {
        >= 0x30 and <= 0x39 => ((char)vk).ToString(),
        >= 0x41 and <= 0x5A => ((char)vk).ToString(),
        >= 0x60 and <= 0x69 => "Num" + (vk - 0x60),
        >= 0x70 and <= 0x87 => "F" + (vk - 0x6F),
        0x20 => "Leertaste",
        0x2D => "Einfg",
        0x24 => "Pos1",
        0x23 => "Ende",
        0x21 => "BildAuf",
        0x22 => "BildAb",
        _ => "",
    };

    public static int ParseKey(string name)
    {
        name = name.Trim();
        if (name.Length == 1)
        {
            char c = char.ToUpperInvariant(name[0]);
            if (c is >= '0' and <= '9' or >= 'A' and <= 'Z') return c;
        }
        if (name.Length >= 2 && (name[0] == 'F' || name[0] == 'f') && int.TryParse(name[1..], out var f) && f is >= 1 and <= 24) return 0x6F + f;
        if (name.StartsWith("Num", StringComparison.OrdinalIgnoreCase) && int.TryParse(name[3..], out var n) && n is >= 0 and <= 9) return 0x60 + n;
        return name.ToLowerInvariant() switch
        {
            "leertaste" or "space" => 0x20,
            "einfg" or "insert" => 0x2D,
            "pos1" or "home" => 0x24,
            "ende" or "end" => 0x23,
            "bildauf" or "pageup" => 0x21,
            "bildab" or "pagedown" => 0x22,
            _ => 0,
        };
    }

    public static string Format(HotkeyMods mods, int vk)
    {
        var parts = new List<string>();
        if (mods.HasFlag(HotkeyMods.Strg)) parts.Add("Strg");
        if (mods.HasFlag(HotkeyMods.Alt)) parts.Add("Alt");
        if (mods.HasFlag(HotkeyMods.Umschalt)) parts.Add("Umschalt");
        if (mods.HasFlag(HotkeyMods.Win)) parts.Add("Win");
        parts.Add(KeyName(vk));
        return string.Join("+", parts);
    }

    /// <summary>Null if the text is no valid shortcut. At least one of Strg/Alt/Win is required (F-keys may stand alone with Umschalt).</summary>
    public static Hotkey? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var parts = text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return null;
        var mods = HotkeyMods.None;
        foreach (var p in parts[..^1])
        {
            switch (p.ToLowerInvariant())
            {
                case "strg" or "ctrl" or "control": mods |= HotkeyMods.Strg; break;
                case "alt": mods |= HotkeyMods.Alt; break;
                case "umschalt" or "shift" or "hoch": mods |= HotkeyMods.Umschalt; break;
                case "win" or "windows": mods |= HotkeyMods.Win; break;
                default: return null;
            }
        }
        int vk = ParseKey(parts[^1]);
        if (vk == 0) return null;
        bool fKey = vk is >= 0x70 and <= 0x87;
        if (!fKey && (mods & (HotkeyMods.Strg | HotkeyMods.Alt | HotkeyMods.Win)) == 0) return null;
        return new Hotkey(mods, vk);
    }

    public static string? Normalize(string? text) => Parse(text)?.ToString();
}
