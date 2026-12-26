using System.Runtime.InteropServices;
using System.Windows.Forms;
using Reticle.App.Services;
using Reticle.Core.Config;
using Reticle.Core.Hotkeys;
using Xunit;

namespace Reticle.Tests.Hotkeys;

public sealed class HotkeyBindingTests
{
    private const int WmHotkey = 0x0312;

    [Theory]
    [InlineData("Shift+P", HotkeyModifiers.Shift, Keys.P, "Shift+P")]
    [InlineData("shift + ctrl + r", HotkeyModifiers.Control | HotkeyModifiers.Shift, Keys.R, "Ctrl+Shift+R")]
    [InlineData("PrintScreen", HotkeyModifiers.None, Keys.PrintScreen, "PrintScreen")]
    [InlineData("PrtSc", HotkeyModifiers.None, Keys.PrintScreen, "PrintScreen")]
    [InlineData("Ctrl+Alt+5", HotkeyModifiers.Control | HotkeyModifiers.Alt, Keys.D5, "Ctrl+Alt+5")]
    [InlineData("Win+Shift+F12", HotkeyModifiers.Win | HotkeyModifiers.Shift, Keys.F12, "Shift+Win+F12")]
    public void TryParse_ParsesAndFormatsCanonicalHotkeyGestures(
        string raw,
        HotkeyModifiers expectedModifiers,
        Keys expectedKey,
        string expectedFormatted)
    {
        bool ok = HotkeyBinding.TryParse(raw, out HotkeyBinding binding);

        Assert.True(ok);
        Assert.Equal(expectedModifiers, binding.Modifiers);
        Assert.Equal(expectedKey, binding.Key);
        Assert.Equal((uint)expectedKey, binding.VirtualKey);
        Assert.Equal(expectedFormatted, binding.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Ctrl")]
    [InlineData("Ctrl+Shift")]
    [InlineData("Shift+ShiftKey")]
    [InlineData("Ctrl+NotARealKey")]
    [InlineData("Ctrl+65")]
    [InlineData("Shift+")]
    public void TryParse_RejectsModifierOnlyEmptyOrUnknownBindings(string invalid)
    {
        Assert.False(HotkeyBinding.TryParse(invalid, out _));
    }

    [Fact]
    public void ValidateSettings_DetectsDuplicateEnabledBindingsAndAllowsDistinctOrDisabledReuse()
    {
        ReticleSettings defaults = new();
        HotkeyValidationResult defaultResult = HotkeyBinding.ValidateSettings(defaults);
        Assert.True(defaultResult.IsValid);
        Assert.Empty(defaultResult.Errors);

        ReticleSettings duplicateEnabled = new()
        {
            ScreenshotHotkey = "Shift+P",
            ScreenshotHotkeyEnabled = true,
            RecordScreenHotkey = "shift + p",
            RecordScreenHotkeyEnabled = true,
        };

        HotkeyValidationResult conflictResult = HotkeyBinding.ValidateSettings(duplicateEnabled);
        Assert.False(conflictResult.IsValid);
        Assert.NotEmpty(conflictResult.Errors);
        Assert.Contains(HotkeyAction.TakeScreenshot, conflictResult.ConflictingActions);
        Assert.Contains(HotkeyAction.RecordScreen, conflictResult.ConflictingActions);

        ReticleSettings reusedDisabled = new()
        {
            ScreenshotHotkey = "Ctrl+Shift+R",
            ScreenshotHotkeyEnabled = true,
            RecordScreenHotkey = "Ctrl+Shift+R",
            RecordScreenHotkeyEnabled = false,
        };

        HotkeyValidationResult disabledReuseResult = HotkeyBinding.ValidateSettings(reusedDisabled);
        Assert.True(disabledReuseResult.IsValid);
    }

    [Fact]
    public void GlobalHotkeyService_RegistersEnabledBindingsReportsConflictsDispatchesMessagesAndUnregisters()
    {
        RunOnStaThread(() =>
        {
            FakeWin32HotkeyApi fakeApi = new();
            fakeApi.BlockedVirtualKeys.Add((uint)Keys.R);

            List<HotkeyAction> triggered = [];

            using (GlobalHotkeyService service = new(fakeApi))
            {
                service.HotkeyPressed += (_, action) => triggered.Add(action);

                ReticleSettings settings = new()
                {
                    ScreenshotHotkey = "Shift+P",
                    ScreenshotHotkeyEnabled = true,
                    InstantFullscreenSaveHotkey = "PrintScreen",
                    InstantFullscreenSaveHotkeyEnabled = false,
                    RecordScreenHotkey = "Ctrl+Shift+R",
                    RecordScreenHotkeyEnabled = true,
                };

                HotkeyRegistrationReport report = service.ApplySettings(settings);

                Assert.True(report.HasFailures);
                Assert.Single(report.RegisteredActions);
                Assert.Contains(HotkeyAction.TakeScreenshot, report.RegisteredActions);
                Assert.Single(report.Failures);
                Assert.Equal(HotkeyAction.RecordScreen, report.Failures[0].Action);

                Assert.Single(fakeApi.ActiveRegistrations);
                FakeWin32HotkeyApi.RegisteredEntry screenshotReg = fakeApi.ActiveRegistrations.Values.Single();
                Assert.Equal((uint)(HotkeyModifiers.Shift) | GlobalHotkeyService.ModNoRepeat, screenshotReg.Modifiers);
                Assert.Equal((uint)Keys.P, screenshotReg.VirtualKey);

                SendMessage(service.WindowHandle, WmHotkey, new IntPtr(screenshotReg.Id), IntPtr.Zero);
                Assert.Equal([HotkeyAction.TakeScreenshot], triggered);

                fakeApi.BlockedVirtualKeys.Clear();
                HotkeyRegistrationReport retryReport = service.ApplySettings(settings);
                Assert.False(retryReport.HasFailures);
                Assert.Equal(2, retryReport.RegisteredActions.Count);
                Assert.Equal(2, fakeApi.ActiveRegistrations.Count);
            }

            Assert.Empty(fakeApi.ActiveRegistrations);
        });
    }

    private static void RunOnStaThread(Action action)
    {
        Exception? captured = null;
        Thread thread = new(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                captured = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (captured is not null)
        {
            throw new InvalidOperationException("STA hotkey test failed.", captured);
        }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    private sealed class FakeWin32HotkeyApi : IWin32HotkeyApi
    {
        public HashSet<uint> BlockedVirtualKeys { get; } = [];

        public Dictionary<int, RegisteredEntry> ActiveRegistrations { get; } = [];

        public bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk)
        {
            if (BlockedVirtualKeys.Contains(vk) || ActiveRegistrations.ContainsKey(id))
            {
                return false;
            }

            ActiveRegistrations[id] = new RegisteredEntry(hWnd, id, fsModifiers, vk);
            return true;
        }

        public bool UnregisterHotKey(IntPtr hWnd, int id)
        {
            return ActiveRegistrations.Remove(id);
        }

        public sealed record RegisteredEntry(IntPtr WindowHandle, int Id, uint Modifiers, uint VirtualKey);
    }
}
