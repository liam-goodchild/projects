using System.Drawing;
using System.Windows.Forms;
using Reticle.App.Overlay;
using Reticle.App.Services;
using Reticle.Core.Annotations;
using Reticle.Core.Capture;
using Reticle.Core.Config;
using Reticle.Core.Export;
using Xunit;

namespace Reticle.Tests.Overlay;

public sealed class CaptureOverlayStateTests : IDisposable
{
    private static readonly Rectangle MultiMonitorBounds = new(-1920, -120, 3840, 1200);
    private readonly string _tempDir;

    public CaptureOverlayStateTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"Reticle.OverlayTests.{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public void Initialization_RestoresSavedSelectionOnlyWhenKeepSelectionEnabled()
    {
        ReticleSettings withoutKeep = new()
        {
            KeepSelection = false,
            LastSelection = new SavedSelectionBounds(100, 150, 400, 300),
        };

        CaptureOverlayState freshState = new(MultiMonitorBounds, withoutKeep);
        Assert.False(freshState.HasSelection);
        Assert.Null(freshState.Selection);
        Assert.Equal(OverlayMode.Screenshot, freshState.Mode);
        Assert.Equal(string.Empty, freshState.DimensionBadgeText);

        ReticleSettings withKeep = new()
        {
            KeepSelection = true,
            LastSelection = new SavedSelectionBounds(1700, 950, 400, 300),
        };

        CaptureOverlayState restoredState = new(MultiMonitorBounds, withKeep);
        Assert.True(restoredState.HasSelection);
        Assert.Equal(new Rectangle(1520, 780, 400, 300), restoredState.Selection);
        Assert.Equal("400 \u00D7 300", restoredState.DimensionBadgeText);
    }

    [Fact]
    public void DragMoveAndResizeSelection_OperateInPhysicalVirtualCoordinatesAndPersistKeepSelection()
    {
        ReticleSettings settings = new()
        {
            KeepSelection = true,
        };

        CaptureOverlayState state = new(MultiMonitorBounds, settings);

        state.PointerDown(new Point(-500, 100));
        Assert.True(state.IsInteractingWithSelection);
        state.PointerMove(new Point(-100, 350));
        Assert.Equal(new Rectangle(-500, 100, 400, 250), state.Selection);
        Assert.Equal("400 \u00D7 250", state.DimensionBadgeText);
        state.PointerUp(new Point(-100, 350));

        Assert.False(state.IsInteractingWithSelection);
        Assert.Equal(new SavedSelectionBounds(-500, 100, 400, 250), settings.LastSelection);

        state.PointerDown(new Point(-300, 200));
        state.PointerMove(new Point(-200, 240));
        state.PointerUp(new Point(-200, 240));
        Assert.Equal(new Rectangle(-400, 140, 400, 250), state.Selection);
        Assert.Equal(new SavedSelectionBounds(-400, 140, 400, 250), settings.LastSelection);

        state.PointerDown(new Point(0, 390));
        state.PointerMove(new Point(80, 430));
        state.PointerUp(new Point(80, 430));
        Assert.Equal(new Rectangle(-400, 140, 480, 290), state.Selection);
        Assert.Equal("480 \u00D7 290", state.DimensionBadgeText);
        Assert.Equal(new SavedSelectionBounds(-400, 140, 480, 290), settings.LastSelection);
    }

    [Fact]
    public void ModeToggle_SwitchesBetweenFrozenScreenshotAndLiveVideoPreservingSelectionAndConfirmingVideoRegion()
    {
        ReticleSettings settings = new();
        CaptureOverlayState state = new(MultiMonitorBounds, settings);

        state.PointerDown(new Point(200, 150));
        state.PointerMove(new Point(840, 630));
        state.PointerUp(new Point(840, 630));

        Assert.True(state.ShowFrozenDesktop);
        Assert.True(state.ShowAnnotationToolbar);
        Assert.True(state.ShowScreenshotActionToolbar);
        Assert.False(state.ShowVideoActionToolbar);

        state.SelectTool(AnnotationTool.Pen);
        state.PointerDown(new Point(250, 200));
        state.PointerMove(new Point(320, 260));

        state.SetMode(OverlayMode.Video);

        Assert.Equal(OverlayMode.Video, state.Mode);
        Assert.False(state.ShowFrozenDesktop);
        Assert.False(state.ShowAnnotationToolbar);
        Assert.False(state.ShowScreenshotActionToolbar);
        Assert.True(state.ShowVideoActionToolbar);
        Assert.False(state.Annotations.IsDrawing);
        Assert.Equal(new Rectangle(200, 150, 640, 480), state.Selection);

        Assert.True(state.ConfirmVideoSelection());
        CaptureOverlayResult regionResult = state.BuildResult();
        Assert.Equal(OverlayOutcome.StartVideoRecording, regionResult.Outcome);
        Assert.Equal(OverlayMode.Video, regionResult.Mode);
        Assert.Equal(new Rectangle(200, 150, 640, 480), regionResult.SelectedRegion);
        Assert.False(regionResult.IsFullscreen);

        CaptureOverlayState fullscreenVideoState = new(MultiMonitorBounds, settings, OverlayMode.Video);
        Assert.True(fullscreenVideoState.ConfirmVideoFullscreen());
        CaptureOverlayResult fullscreenResult = fullscreenVideoState.BuildResult();
        Assert.Equal(OverlayOutcome.StartVideoRecording, fullscreenResult.Outcome);
        Assert.Equal(MultiMonitorBounds, fullscreenResult.SelectedRegion);
        Assert.True(fullscreenResult.IsFullscreen);
    }

    [Fact]
    public void AnnotationsInlineTextWheelColorAndKeyboardShortcuts_ExecuteExpectedActions()
    {
        string settingsPath = Path.Combine(_tempDir, "settings.json");
        SettingsStore store = new(settingsPath, startupRegistrar: null);
        ReticleSettings settings = new();
        FakePlatform platform = new()
        {
            NextSaveResult = new SaveDialogSelection(
                Path.Combine(_tempDir, "saved_overlay.png"),
                ScreenshotImageFormat.Png),
            PrintResult = true,
        };
        ScreenshotActionService actionService = new(store, platform);

        using Bitmap desktop = new(MultiMonitorBounds.Width, MultiMonitorBounds.Height);
        using (Graphics g = Graphics.FromImage(desktop))
        {
            g.Clear(Color.FromArgb(255, 30, 45, 70));
        }

        CaptureOverlayState state = new(MultiMonitorBounds, settings);

        Assert.True(state.HandleKeyDown(Keys.A, control: true, shift: false, alt: false, desktop, actionService));
        Assert.Equal(MultiMonitorBounds, state.Selection);

        state.SetSelection(new Rectangle(100, 100, 300, 200));
        Color pickedColor = Color.FromArgb(255, 12, 220, 140);
        state.SetAnnotationColor(pickedColor);
        Assert.Equal(pickedColor.ToArgb(), settings.LastAnnotationColorArgb);

        state.SelectTool(AnnotationTool.Rectangle);
        state.HandleMouseWheel(240);
        Assert.True(state.Annotations.StrokeWidth > AnnotationSession.DefaultStrokeWidth);

        state.PointerDown(new Point(120, 120));
        state.PointerMove(new Point(220, 190));
        state.PointerUp(new Point(220, 190));
        Assert.Single(state.Annotations.Items);

        state.SelectTool(AnnotationTool.Text);
        state.PointerDown(new Point(140, 150));
        Assert.Equal(new Point(140, 150), state.ActiveTextPosition);
        Assert.True(state.CommitInlineText("Overlay Label"));
        Assert.Null(state.ActiveTextPosition);
        Assert.Equal(2, state.Annotations.Items.Count);

        Assert.True(state.HandleKeyDown(Keys.Z, control: true, shift: false, alt: false, desktop, actionService));
        Assert.Single(state.Annotations.Items);

        Assert.True(state.HandleKeyDown(Keys.C, control: true, shift: false, alt: false, desktop, actionService));
        Assert.Equal(OverlayOutcome.CopiedScreenshot, state.Outcome);
        Assert.Equal(1, platform.CopyCount);

        CaptureOverlayState saveState = new(MultiMonitorBounds, settings);
        saveState.SetSelection(new Rectangle(50, 60, 180, 120));
        platform.NextSaveResult = null;
        Assert.True(saveState.HandleKeyDown(Keys.S, control: true, shift: false, alt: false, desktop, actionService));
        Assert.Equal(OverlayOutcome.None, saveState.Outcome);

        string expectedSavePath = Path.Combine(_tempDir, "saved_overlay.png");
        platform.NextSaveResult = new SaveDialogSelection(expectedSavePath, ScreenshotImageFormat.Png);
        Assert.True(saveState.HandleKeyDown(Keys.S, control: true, shift: false, alt: false, desktop, actionService));
        Assert.Equal(OverlayOutcome.SavedScreenshot, saveState.Outcome);
        Assert.Equal(Path.GetFullPath(expectedSavePath), saveState.BuildResult().SavedFilePath);

        CaptureOverlayState printState = new(MultiMonitorBounds, settings);
        printState.SetSelection(new Rectangle(50, 60, 180, 120));
        Assert.True(printState.HandleKeyDown(Keys.P, control: true, shift: false, alt: false, desktop, actionService));
        Assert.Equal(OverlayOutcome.PrintedScreenshot, printState.Outcome);

        CaptureOverlayState cancelState = new(MultiMonitorBounds, settings);
        cancelState.SetSelection(new Rectangle(50, 60, 180, 120));
        Assert.True(cancelState.HandleKeyDown(Keys.Escape, control: false, shift: false, alt: false, desktop, actionService));
        Assert.Equal(OverlayOutcome.Cancelled, cancelState.Outcome);
    }

    [Fact]
    public void OverlayToolbarBuilder_ProducesCompleteDescriptorsAndWpfVisuals()
    {
        AnnotationSession session = new();
        session.ActiveTool = AnnotationTool.BlurPixelate;
        session.Add(new RectangleAnnotation(new Rectangle(0, 0, 20, 20), Color.Red, 2f));

        IReadOnlyList<OverlayToolbarItemDescriptor> modeItems = OverlayToolbarBuilder.BuildModePillDescriptors(OverlayMode.Video);
        Assert.Equal(2, modeItems.Count);
        Assert.False(modeItems[0].IsActive);
        Assert.True(modeItems[1].IsActive);

        IReadOnlyList<OverlayToolbarItemDescriptor> annotationItems = OverlayToolbarBuilder.BuildAnnotationToolbarDescriptors(session);
        Assert.Equal(9, annotationItems.Count);
        Assert.Contains(annotationItems, item => item.Id == "BlurPixelate" && item.IsActive);
        Assert.Contains(annotationItems, item => item.Id == "Undo" && item.IsEnabled);

        IReadOnlyList<OverlayToolbarItemDescriptor> screenshotActions = OverlayToolbarBuilder.BuildScreenshotActionDescriptors(hasSelection: true);
        Assert.Equal(5, screenshotActions.Count);
        Assert.All(screenshotActions, item => Assert.True(item.IsEnabled));

        IReadOnlyList<OverlayToolbarItemDescriptor> videoActionsNoSelection = OverlayToolbarBuilder.BuildVideoActionDescriptors(hasSelection: false);
        Assert.Equal(3, videoActionsNoSelection.Count);
        Assert.False(videoActionsNoSelection.Single(item => item.Id == "Record").IsEnabled);
        Assert.True(videoActionsNoSelection.Single(item => item.Id == "Fullscreen").IsEnabled);

        RunOnStaThread(() =>
        {
            var pill = OverlayToolbarBuilder.CreateModePill(OverlayMode.Screenshot, _ => { });
            var annotBar = OverlayToolbarBuilder.CreateAnnotationToolbar(
                session,
                _ => { },
                () => { },
                () => { });
            var actionBar = OverlayToolbarBuilder.CreateScreenshotActionToolbar(
                hasSelection: true,
                () => { },
                () => { },
                () => { },
                () => { },
                () => { });
            var videoBar = OverlayToolbarBuilder.CreateVideoActionToolbar(
                hasSelection: true,
                () => { },
                () => { },
                () => { });

            Assert.NotNull(pill);
            Assert.NotNull(annotBar);
            Assert.NotNull(actionBar);
            Assert.NotNull(videoBar);
        });
    }

    [Fact]
    public void HandleRightClickAndEscape_CancelActiveStrokeOrInlineTextBeforeCancellingOverlay()
    {
        string settingsPath = Path.Combine(_tempDir, "cancel_settings.json");
        SettingsStore store = new(settingsPath, startupRegistrar: null);
        ReticleSettings settings = new();
        ScreenshotActionService actionService = new(store, new FakePlatform());
        using Bitmap desktop = new(400, 300);

        CaptureOverlayState rightClickState = new(new Rectangle(0, 0, 400, 300), settings);
        rightClickState.SetSelection(new Rectangle(20, 20, 200, 150));

        rightClickState.SelectTool(AnnotationTool.Pen);
        rightClickState.PointerDown(new Point(40, 40));
        rightClickState.PointerMove(new Point(100, 80));
        Assert.True(rightClickState.Annotations.IsDrawing);
        Assert.Equal(SelectionInteractionKind.Annotating, rightClickState.Interaction);

        rightClickState.HandleRightClick();
        Assert.False(rightClickState.Annotations.IsDrawing);
        Assert.Equal(SelectionInteractionKind.None, rightClickState.Interaction);
        Assert.Equal(OverlayOutcome.None, rightClickState.Outcome);

        rightClickState.SelectTool(AnnotationTool.Text);
        rightClickState.PointerDown(new Point(50, 60));
        Assert.NotNull(rightClickState.ActiveTextPosition);

        rightClickState.HandleRightClick();
        Assert.Null(rightClickState.ActiveTextPosition);
        Assert.Equal(OverlayOutcome.None, rightClickState.Outcome);

        rightClickState.HandleRightClick();
        Assert.Equal(OverlayOutcome.Cancelled, rightClickState.Outcome);

        CaptureOverlayState escapeState = new(new Rectangle(0, 0, 400, 300), settings);
        escapeState.SetSelection(new Rectangle(20, 20, 200, 150));

        escapeState.SelectTool(AnnotationTool.Line);
        escapeState.PointerDown(new Point(30, 30));
        escapeState.PointerMove(new Point(90, 90));
        Assert.True(escapeState.HandleKeyDown(Keys.Escape, control: false, shift: false, alt: false, desktop, actionService));
        Assert.False(escapeState.Annotations.IsDrawing);
        Assert.Equal(OverlayOutcome.None, escapeState.Outcome);

        escapeState.SelectTool(AnnotationTool.Text);
        escapeState.PointerDown(new Point(60, 60));
        Assert.NotNull(escapeState.ActiveTextPosition);
        Assert.True(escapeState.HandleKeyDown(Keys.Escape, control: false, shift: false, alt: false, desktop, actionService));
        Assert.Null(escapeState.ActiveTextPosition);
        Assert.Equal(OverlayOutcome.None, escapeState.Outcome);

        Assert.True(escapeState.HandleKeyDown(Keys.Escape, control: false, shift: false, alt: false, desktop, actionService));
        Assert.Equal(OverlayOutcome.Cancelled, escapeState.Outcome);
    }

    [Fact]
    public void CaptureOverlayWindow_FullscreenVideoModeKeepsVideoToolbarClearOfTopModePill()
    {
        RunOnStaThread(() =>
        {
            Rectangle bounds = new(0, 0, 800, 600);
            using Bitmap desktop = new(bounds.Width, bounds.Height);
            SettingsStore store = new(Path.Combine(_tempDir, "video_pill_settings.json"), startupRegistrar: null);
            ReticleSettings settings = new();
            ScreenshotActionService actionService = new(store, new FakePlatform());

            CaptureOverlayWindow window = new(
                desktop,
                bounds,
                settings,
                store,
                actionService,
                OverlayMode.Video)
            {
                Opacity = 0,
                ShowActivated = false,
            };

            try
            {
                window.Show();
                System.Windows.Controls.Canvas canvas = Assert.IsType<System.Windows.Controls.Canvas>(window.Content);

                System.Windows.Controls.Button fullscreenButton = FindToolbarButton(canvas, "Fullscreen");
                fullscreenButton.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

                Assert.Equal(bounds, window.State.Selection);

                System.Windows.Controls.Border modePill = FindToolbarBorderContainingButton(canvas, "Screenshot");
                System.Windows.Controls.Border videoToolbar = FindToolbarBorderContainingButton(canvas, "Record");

                System.Windows.Rect modePillBounds = GetCanvasElementBounds(modePill);
                System.Windows.Rect videoToolbarBounds = GetCanvasElementBounds(videoToolbar);

                Assert.False(modePillBounds.IntersectsWith(videoToolbarBounds));
                Assert.True(videoToolbarBounds.Top >= modePillBounds.Bottom);
                Assert.True(videoToolbarBounds.Bottom <= canvas.Height);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void CaptureOverlayWindow_CopySaveAndPrintCommitPendingInlineTextBeforeExport()
    {
        RunOnStaThread(() =>
        {
            Rectangle bounds = new(0, 0, 640, 480);
            using Bitmap desktop = new(bounds.Width, bounds.Height);
            SettingsStore store = new(Path.Combine(_tempDir, "inline_commit_settings.json"), startupRegistrar: null);
            ReticleSettings settings = new()
            {
                KeepSelection = true,
                LastSelection = new SavedSelectionBounds(40, 40, 300, 200),
            };

            foreach (string actionLabel in new[] { "Copy", "Save", "Print" })
            {
                FakePlatform platform = new()
                {
                    NextSaveResult = new SaveDialogSelection(
                        Path.Combine(_tempDir, $"inline_{actionLabel}.png"),
                        ScreenshotImageFormat.Png),
                    PrintResult = true,
                };
                ScreenshotActionService actionService = new(store, platform);

                CaptureOverlayWindow window = new(
                    desktop,
                    bounds,
                    settings,
                    store,
                    actionService,
                    OverlayMode.Screenshot)
                {
                    Opacity = 0,
                    ShowActivated = false,
                };

                try
                {
                    window.Show();
                    System.Windows.Controls.Canvas canvas = Assert.IsType<System.Windows.Controls.Canvas>(window.Content);

                    window.State.SelectTool(AnnotationTool.Text);
                    window.State.BeginInlineText(new Point(80, 90));

                    System.Windows.Controls.TextBox inlineBox = canvas.Children
                        .OfType<System.Windows.Controls.TextBox>()
                        .Single();
                    inlineBox.Text = $"Typed before {actionLabel}";

                    System.Windows.Controls.Button actionButton = FindToolbarButton(canvas, actionLabel);
                    actionButton.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

                    TextAnnotation committed = Assert.Single(window.State.Annotations.Items.OfType<TextAnnotation>());
                    Assert.Equal($"Typed before {actionLabel}", committed.Text);
                    Assert.Null(window.State.ActiveTextPosition);
                }
                finally
                {
                    window.Close();
                }
            }

            List<string> reportedErrors = [];
            FakePlatform failingPlatform = new()
            {
                ThrowOnCopy = true,
            };
            CaptureOverlayWindow errorWindow = new(
                desktop,
                bounds,
                settings,
                store,
                new ScreenshotActionService(store, failingPlatform),
                OverlayMode.Screenshot,
                errorReporter: (_, message) => reportedErrors.Add(message))
            {
                Opacity = 0,
                ShowActivated = false,
            };

            try
            {
                errorWindow.Show();
                System.Windows.Controls.Canvas canvas = Assert.IsType<System.Windows.Controls.Canvas>(errorWindow.Content);
                errorWindow.State.SelectTool(AnnotationTool.Text);
                errorWindow.State.BeginInlineText(new Point(75, 85));
                canvas.Children.OfType<System.Windows.Controls.TextBox>().Single().Text = "Survives error";

                Assert.False(errorWindow.ExecuteCopyScreenshot());
                Assert.Single(reportedErrors);
                Assert.Equal(OverlayOutcome.None, errorWindow.State.Outcome);
                Assert.Equal("Survives error", Assert.Single(errorWindow.State.Annotations.Items.OfType<TextAnnotation>()).Text);
            }
            finally
            {
                errorWindow.Close();
            }
        });
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
        }
    }

    private static void RunOnStaThread(Action action)
    {
        StaTestRunner.Run(action);
    }

    private static System.Windows.Controls.Button FindToolbarButton(
        System.Windows.Controls.Canvas canvas,
        string labelSubstring)
    {
        foreach (System.Windows.Controls.Border border in canvas.Children.OfType<System.Windows.Controls.Border>())
        {
            if (border.Child is System.Windows.Controls.StackPanel panel)
            {
                foreach (System.Windows.Controls.Button button in panel.Children.OfType<System.Windows.Controls.Button>())
                {
                    if (button.Content is string text && text.Contains(labelSubstring, StringComparison.Ordinal))
                    {
                        return button;
                    }
                }
            }
        }

        throw new InvalidOperationException($"Toolbar button containing '{labelSubstring}' was not found.");
    }

    private static System.Windows.Controls.Border FindToolbarBorderContainingButton(
        System.Windows.Controls.Canvas canvas,
        string labelSubstring)
    {
        foreach (System.Windows.Controls.Border border in canvas.Children.OfType<System.Windows.Controls.Border>())
        {
            if (border.Child is System.Windows.Controls.StackPanel panel
                && panel.Children.OfType<System.Windows.Controls.Button>().Any(
                    b => b.Content is string text && text.Contains(labelSubstring, StringComparison.Ordinal)))
            {
                return border;
            }
        }

        throw new InvalidOperationException($"Toolbar border containing '{labelSubstring}' was not found.");
    }

    private static System.Windows.Rect GetCanvasElementBounds(System.Windows.FrameworkElement element)
    {
        element.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        double left = System.Windows.Controls.Canvas.GetLeft(element);
        double top = System.Windows.Controls.Canvas.GetTop(element);
        return new System.Windows.Rect(left, top, element.DesiredSize.Width, element.DesiredSize.Height);
    }

    private sealed class FakePlatform : IScreenshotPlatformAdapter
    {
        public int CopyCount { get; private set; }

        public bool ThrowOnCopy { get; set; }

        public SaveDialogSelection? NextSaveResult { get; set; }

        public bool PrintResult { get; set; }

        public void SetClipboardBitmap(Bitmap bitmap)
        {
            if (ThrowOnCopy)
            {
                throw new IOException("Simulated clipboard lock.");
            }

            CopyCount++;
        }

        public SaveDialogSelection? PromptSaveFile(SaveDialogRequest request)
        {
            return NextSaveResult;
        }

        public bool PrintBitmap(Bitmap bitmap, string documentTitle)
        {
            return PrintResult;
        }

        public void LaunchExplorerSelect(string fullFilePath)
        {
        }
    }
}
