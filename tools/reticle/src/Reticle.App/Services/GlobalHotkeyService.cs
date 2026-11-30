using System.Runtime.InteropServices;
using System.Windows.Interop;
using Reticle.Core.Config;
using Reticle.Core.Hotkeys;

namespace Reticle.App.Services;

public interface IWin32HotkeyApi
{
    bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    bool UnregisterHotKey(IntPtr hWnd, int id);
}

public sealed record HotkeyRegistrationFailure(
    HotkeyAction Action,
    string DisplayName,
    HotkeyBinding? Binding,
    string RawGesture,
    string Reason);

public sealed record HotkeyRegistrationReport(
    IReadOnlyList<HotkeyAction> RegisteredActions,
    IReadOnlyList<HotkeyRegistrationFailure> Failures)
{
    public bool HasFailures => Failures.Count > 0;
}

public sealed class GlobalHotkeyService : IDisposable
{
    public const int WmHotkey = 0x0312;
    public const uint ModNoRepeat = 0x4000;

    private static readonly IntPtr HwndMessage = new(-3);

    private readonly IWin32HotkeyApi _nativeApi;
    private readonly HwndSource _hwndSource;
    private readonly HwndSourceHook _hook;
    private readonly Dictionary<int, HotkeyAction> _registeredActionsById = [];
    private int _nextHotkeyId = 0x5100;
    private bool _disposed;

    public GlobalHotkeyService(IWin32HotkeyApi? nativeApi = null)
    {
        _nativeApi = nativeApi ?? Win32HotkeyApi.Instance;
        HwndSourceParameters parameters = new("ReticleGlobalHotkeySink")
        {
            Width = 0,
            Height = 0,
            ParentWindow = HwndMessage,
        };
        _hwndSource = new HwndSource(parameters);
        _hook = WndProc;
        _hwndSource.AddHook(_hook);
    }

    public event EventHandler<HotkeyAction>? HotkeyPressed;

    public IntPtr WindowHandle => _hwndSource.Handle;

    public HotkeyRegistrationReport ApplySettings(ReticleSettings settings)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(settings);

        UnregisterAll();

        List<HotkeyAction> registered = [];
        List<HotkeyRegistrationFailure> failures = [];
        HashSet<HotkeyBinding> claimedBindings = [];

        foreach (ConfiguredHotkey item in HotkeyBinding.GetConfiguredHotkeys(settings))
        {
            if (!item.Enabled)
            {
                continue;
            }

            if (!HotkeyBinding.TryParse(item.RawGesture, out HotkeyBinding binding))
            {
                failures.Add(new HotkeyRegistrationFailure(
                    item.Action,
                    item.DisplayName,
                    null,
                    item.RawGesture,
                    $"Invalid hotkey '{item.RawGesture}'."));
                continue;
            }

            if (!claimedBindings.Add(binding))
            {
                failures.Add(new HotkeyRegistrationFailure(
                    item.Action,
                    item.DisplayName,
                    binding,
                    item.RawGesture,
                    $"Hotkey '{binding}' is assigned to multiple actions."));
                continue;
            }

            int id = _nextHotkeyId++;
            uint nativeModifiers = (uint)binding.Modifiers | ModNoRepeat;
            if (_nativeApi.RegisterHotKey(_hwndSource.Handle, id, nativeModifiers, binding.VirtualKey))
            {
                _registeredActionsById[id] = item.Action;
                registered.Add(item.Action);
            }
            else
            {
                failures.Add(new HotkeyRegistrationFailure(
                    item.Action,
                    item.DisplayName,
                    binding,
                    item.RawGesture,
                    $"Hotkey '{binding}' is already in use by another application."));
            }
        }

        return new HotkeyRegistrationReport(registered, failures);
    }

    public void UnregisterAll()
    {
        if (_registeredActionsById.Count == 0)
        {
            return;
        }

        foreach (int id in _registeredActionsById.Keys.ToArray())
        {
            _nativeApi.UnregisterHotKey(_hwndSource.Handle, id);
        }

        _registeredActionsById.Clear();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        UnregisterAll();
        _hwndSource.RemoveHook(_hook);
        _hwndSource.Dispose();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey)
        {
            long rawId = wParam.ToInt64();
            if (rawId >= int.MinValue
                && rawId <= int.MaxValue
                && _registeredActionsById.TryGetValue((int)rawId, out HotkeyAction action))
            {
                handled = true;
                HotkeyPressed?.Invoke(this, action);
            }
        }

        return IntPtr.Zero;
    }

    private sealed class Win32HotkeyApi : IWin32HotkeyApi
    {
        public static readonly Win32HotkeyApi Instance = new();

        public bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk)
        {
            return NativeRegisterHotKey(hWnd, id, fsModifiers, vk);
        }

        public bool UnregisterHotKey(IntPtr hWnd, int id)
        {
            return NativeUnregisterHotKey(hWnd, id);
        }

        [DllImport("user32.dll", EntryPoint = "RegisterHotKey", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool NativeRegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", EntryPoint = "UnregisterHotKey", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool NativeUnregisterHotKey(IntPtr hWnd, int id);
    }
}
