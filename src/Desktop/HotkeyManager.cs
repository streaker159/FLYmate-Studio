using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace FlightStudio.Desktop;

/// <summary>
/// Registers system-wide hotkeys for soundboard pads. Works while FLYmate Studio
/// is in the background — which is exactly how Stream Deck's built-in "Hotkey"
/// action triggers pads (assign the same combo on a Stream Deck key).
/// </summary>
public sealed class HotkeyManager : IDisposable
{
    private const int WmHotkey = 0x0312;

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private readonly Window _window;
    private readonly Action<string> _onHotkey; // pad id
    private readonly Dictionary<int, string> _registrations = [];
    private HwndSource? _source;
    private int _nextId = 1;

    public HotkeyManager(Window window, Action<string> onHotkey)
    {
        _window = window;
        _onHotkey = onHotkey;
    }

    private IntPtr EnsureHooked()
    {
        if (_source is null)
        {
            var helper = new WindowInteropHelper(_window);
            _source = HwndSource.FromHwnd(helper.EnsureHandle());
            _source?.AddHook(WndProc);
        }

        return new WindowInteropHelper(_window).Handle;
    }

    /// <summary>Replaces all registered hotkeys with the given pad/hotkey pairs.</summary>
    public void ReplaceAll(IEnumerable<(string PadId, string Hotkey)> bindings)
    {
        var hwnd = EnsureHooked();

        foreach (var id in _registrations.Keys)
        {
            UnregisterHotKey(hwnd, id);
        }

        _registrations.Clear();

        foreach (var (padId, hotkey) in bindings)
        {
            if (!TryParse(hotkey, out uint mods, out uint vk))
            {
                continue;
            }

            int id = _nextId++;
            if (RegisterHotKey(hwnd, id, mods, vk))
            {
                _registrations[id] = padId;
            }
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey && _registrations.TryGetValue(wParam.ToInt32(), out var padId))
        {
            _onHotkey(padId);
            handled = true;
        }

        return IntPtr.Zero;
    }

    /// <summary>Parses "Ctrl+Alt+F5" style strings. MOD_ALT=1, MOD_CONTROL=2, MOD_SHIFT=4, MOD_WIN=8.</summary>
    public static bool TryParse(string? hotkey, out uint modifiers, out uint virtualKey)
    {
        modifiers = 0;
        virtualKey = 0;

        if (string.IsNullOrWhiteSpace(hotkey))
        {
            return false;
        }

        foreach (var raw in hotkey.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (raw.ToUpperInvariant())
            {
                case "CTRL" or "CONTROL": modifiers |= 2; break;
                case "ALT": modifiers |= 1; break;
                case "SHIFT": modifiers |= 4; break;
                case "WIN": modifiers |= 8; break;
                default:
                    if (Enum.TryParse<Key>(raw, ignoreCase: true, out var key))
                    {
                        virtualKey = (uint)KeyInterop.VirtualKeyFromKey(key);
                    }

                    break;
            }
        }

        return virtualKey != 0;
    }

    /// <summary>Formats the currently pressed key combination, or null for modifier-only presses.</summary>
    public static string? FormatKeyGesture(Key key, ModifierKeys modifiers)
    {
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.System)
        {
            return null;
        }

        var parts = new List<string>();
        if (modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        parts.Add(key.ToString());
        return string.Join("+", parts);
    }

    public void Dispose()
    {
        if (_source is not null)
        {
            var hwnd = new WindowInteropHelper(_window).Handle;
            foreach (var id in _registrations.Keys)
            {
                UnregisterHotKey(hwnd, id);
            }

            _registrations.Clear();
            _source.RemoveHook(WndProc);
            _source = null;
        }
    }
}
