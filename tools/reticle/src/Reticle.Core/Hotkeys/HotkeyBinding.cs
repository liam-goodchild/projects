using System.Windows.Forms;
using Reticle.Core.Config;

namespace Reticle.Core.Hotkeys;

[Flags]
public enum HotkeyModifiers : uint
{
    None = 0,
    Alt = 0x0001,
    Control = 0x0002,
    Shift = 0x0004,
    Win = 0x0008,
}

public enum HotkeyAction
{
    TakeScreenshot = 1,
    InstantFullscreenSave = 2,
    RecordScreen = 3,
}

public sealed record ConfiguredHotkey(
    HotkeyAction Action,
    string DisplayName,
    string RawGesture,
    bool Enabled);

public sealed record HotkeyValidationResult(
    bool IsValid,
    IReadOnlyList<string> Errors,
    IReadOnlyList<HotkeyAction> ConflictingActions);

public readonly record struct HotkeyBinding
{
    public HotkeyBinding(HotkeyModifiers modifiers, Keys key)
    {
        Keys cleanKey = key & Keys.KeyCode;
        if (IsModifierOrInvalidKey(cleanKey))
        {
            throw new ArgumentException($"'{key}' is not a valid hotkey trigger key.", nameof(key));
        }

        Modifiers = modifiers & (HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Shift | HotkeyModifiers.Win);
        Key = cleanKey;
    }

    public HotkeyModifiers Modifiers { get; }

    public Keys Key { get; }

    public uint VirtualKey => (uint)Key;

    public bool IsEmpty => Key == Keys.None;

    public static HotkeyBinding Parse(string text)
    {
        if (!TryParse(text, out HotkeyBinding binding))
        {
            throw new FormatException($"Invalid hotkey gesture: '{text}'.");
        }

        return binding;
    }

    public static bool TryParse(string? text, out HotkeyBinding binding)
    {
        binding = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string[] parts = text.Split('+');
        HotkeyModifiers modifiers = HotkeyModifiers.None;
        Keys triggerKey = Keys.None;

        foreach (string rawPart in parts)
        {
            string token = rawPart.Trim();
            if (token.Length == 0)
            {
                return false;
            }

            if (TryParseModifierToken(token, out HotkeyModifiers mod))
            {
                modifiers |= mod;
                continue;
            }

            if (triggerKey != Keys.None)
            {
                return false;
            }

            if (!TryParseKeyToken(token, out Keys parsedKey))
            {
                return false;
            }

            triggerKey = parsedKey;
        }

        if (IsModifierOrInvalidKey(triggerKey))
        {
            return false;
        }

        binding = new HotkeyBinding(modifiers, triggerKey);
        return true;
    }

    public static bool TryFromKeyData(Keys keyData, bool winPressed, out HotkeyBinding binding)
    {
        binding = default;
        Keys keyCode = keyData & Keys.KeyCode;
        if (IsModifierOrInvalidKey(keyCode))
        {
            return false;
        }

        HotkeyModifiers modifiers = HotkeyModifiers.None;
        if ((keyData & Keys.Control) != 0)
        {
            modifiers |= HotkeyModifiers.Control;
        }

        if ((keyData & Keys.Alt) != 0)
        {
            modifiers |= HotkeyModifiers.Alt;
        }

        if ((keyData & Keys.Shift) != 0)
        {
            modifiers |= HotkeyModifiers.Shift;
        }

        if (winPressed)
        {
            modifiers |= HotkeyModifiers.Win;
        }

        binding = new HotkeyBinding(modifiers, keyCode);
        return true;
    }

    public static IReadOnlyList<ConfiguredHotkey> GetConfiguredHotkeys(ReticleSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        return
        [
            new ConfiguredHotkey(
                HotkeyAction.TakeScreenshot,
                "Take Screenshot",
                settings.ScreenshotHotkey,
                settings.ScreenshotHotkeyEnabled),
            new ConfiguredHotkey(
                HotkeyAction.InstantFullscreenSave,
                "Instant Fullscreen Save",
                settings.InstantFullscreenSaveHotkey,
                settings.InstantFullscreenSaveHotkeyEnabled),
            new ConfiguredHotkey(
                HotkeyAction.RecordScreen,
                "Record Screen",
                settings.RecordScreenHotkey,
                settings.RecordScreenHotkeyEnabled),
        ];
    }

    public static HotkeyValidationResult ValidateSettings(ReticleSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return ValidateBindings(GetConfiguredHotkeys(settings));
    }

    public static HotkeyValidationResult ValidateBindings(IEnumerable<ConfiguredHotkey> configuredHotkeys)
    {
        ArgumentNullException.ThrowIfNull(configuredHotkeys);

        List<string> errors = [];
        HashSet<HotkeyAction> conflictingActions = [];
        Dictionary<HotkeyBinding, ConfiguredHotkey> seenEnabled = [];

        foreach (ConfiguredHotkey item in configuredHotkeys)
        {
            if (!item.Enabled)
            {
                continue;
            }

            if (!TryParse(item.RawGesture, out HotkeyBinding parsed))
            {
                errors.Add($"{item.DisplayName} has an invalid hotkey '{item.RawGesture}'.");
                conflictingActions.Add(item.Action);
                continue;
            }

            if (seenEnabled.TryGetValue(parsed, out ConfiguredHotkey? firstOwner))
            {
                errors.Add($"Duplicate hotkey '{parsed}' assigned to both '{firstOwner.DisplayName}' and '{item.DisplayName}'.");
                conflictingActions.Add(firstOwner.Action);
                conflictingActions.Add(item.Action);
                continue;
            }

            seenEnabled[parsed] = item;
        }

        return new HotkeyValidationResult(errors.Count == 0, errors, conflictingActions.ToArray());
    }

    public string Format()
    {
        if (IsEmpty)
        {
            return string.Empty;
        }

        List<string> tokens = new(5);
        if ((Modifiers & HotkeyModifiers.Control) != 0)
        {
            tokens.Add("Ctrl");
        }

        if ((Modifiers & HotkeyModifiers.Alt) != 0)
        {
            tokens.Add("Alt");
        }

        if ((Modifiers & HotkeyModifiers.Shift) != 0)
        {
            tokens.Add("Shift");
        }

        if ((Modifiers & HotkeyModifiers.Win) != 0)
        {
            tokens.Add("Win");
        }

        tokens.Add(FormatKey(Key));
        return string.Join("+", tokens);
    }

    public override string ToString() => Format();

    private static bool TryParseModifierToken(string token, out HotkeyModifiers modifier)
    {
        switch (token.ToLowerInvariant())
        {
            case "ctrl":
            case "control":
                modifier = HotkeyModifiers.Control;
                return true;
            case "alt":
                modifier = HotkeyModifiers.Alt;
                return true;
            case "shift":
                modifier = HotkeyModifiers.Shift;
                return true;
            case "win":
            case "windows":
                modifier = HotkeyModifiers.Win;
                return true;
            default:
                modifier = HotkeyModifiers.None;
                return false;
        }
    }

    private static bool TryParseKeyToken(string token, out Keys key)
    {
        key = Keys.None;

        if (token.Length == 1 && char.IsAsciiDigit(token[0]))
        {
            key = Keys.D0 + (token[0] - '0');
            return true;
        }

        if (int.TryParse(token, out _))
        {
            return false;
        }

        switch (token.ToLowerInvariant())
        {
            case "printscreen":
            case "prtsc":
            case "prtscn":
            case "snapshot":
                key = Keys.PrintScreen;
                return true;
            case "esc":
            case "escape":
                key = Keys.Escape;
                return true;
            case "enter":
            case "return":
                key = Keys.Return;
                return true;
            case "backspace":
            case "back":
                key = Keys.Back;
                return true;
            case "pageup":
            case "pgup":
                key = Keys.PageUp;
                return true;
            case "pagedown":
            case "pgdn":
                key = Keys.PageDown;
                return true;
        }

        if (!Enum.TryParse(token, ignoreCase: true, out Keys parsed))
        {
            return false;
        }

        if ((parsed & Keys.Modifiers) != 0 || !Enum.IsDefined(typeof(Keys), parsed))
        {
            return false;
        }

        if (IsModifierOrInvalidKey(parsed))
        {
            return false;
        }

        key = parsed;
        return true;
    }

    private static string FormatKey(Keys key)
    {
        if (key >= Keys.D0 && key <= Keys.D9)
        {
            return ((char)('0' + (key - Keys.D0))).ToString();
        }

        return key switch
        {
            Keys.PrintScreen => "PrintScreen",
            Keys.Escape => "Escape",
            Keys.Return => "Enter",
            Keys.Back => "Backspace",
            Keys.PageUp => "PageUp",
            Keys.PageDown => "PageDown",
            _ => key.ToString(),
        };
    }

    private static bool IsModifierOrInvalidKey(Keys key)
    {
        return key is Keys.None
            or Keys.ShiftKey
            or Keys.ControlKey
            or Keys.Menu
            or Keys.LShiftKey
            or Keys.RShiftKey
            or Keys.LControlKey
            or Keys.RControlKey
            or Keys.LMenu
            or Keys.RMenu
            or Keys.LWin
            or Keys.RWin;
    }
}
