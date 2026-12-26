using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Reticle.App.Services;
using Reticle.Core.Config;
using Reticle.Core.Video;
using MediaColor = System.Windows.Media.Color;
using WpfButton = System.Windows.Controls.Button;
using WpfCursors = System.Windows.Input.Cursors;

namespace Reticle.App.Recording;

public sealed record VideoPreviewOutcome(
    bool CopiedToClipboard,
    string? SavedFilePath);

public sealed class VideoPreviewWindow : Window
{
    private static readonly SolidColorBrush WindowSurface = CreateFrozenBrush(18, 20, 26, 255);
    private static readonly SolidColorBrush CardSurface = CreateFrozenBrush(26, 30, 38, 255);
    private static readonly SolidColorBrush VideoStageSurface = CreateFrozenBrush(10, 12, 16, 255);
    private static readonly SolidColorBrush BorderStroke = CreateFrozenBrush(58, 66, 82, 255);
    private static readonly SolidColorBrush PrimaryAccent = CreateFrozenBrush(59, 130, 246, 255);
    private static readonly SolidColorBrush SecondaryButton = CreateFrozenBrush(42, 47, 58, 255);
    private static readonly SolidColorBrush TextPrimary = CreateFrozenBrush(244, 246, 250, 255);
    private static readonly SolidColorBrush TextSecondary = CreateFrozenBrush(156, 163, 175, 255);
    private static readonly SolidColorBrush StatusSuccess = CreateFrozenBrush(52, 211, 153, 255);
    private static readonly SolidColorBrush StatusError = CreateFrozenBrush(248, 113, 113, 255);

    private readonly ReticleSettings _settings;
    private readonly TempCaptureStore _tempCaptureStore;
    private readonly VideoClipboardService _clipboardService;
    private readonly bool _enableMediaElementLoad;
    private readonly Action<string, string> _errorReporter;

    private readonly MediaElement _mediaElement;
    private readonly WpfButton _playPauseButton;
    private readonly Slider _scrubSlider;
    private readonly TextBlock _metadataText;
    private readonly TextBlock _positionText;
    private readonly TextBlock _statusText;
    private readonly DispatcherTimer _playbackTimer;

    private TimeSpan _totalDuration;
    private bool _isPlaying;
    private bool _isSuppressingSliderCallback;
    private bool _isDraggingThumb;

    public VideoPreviewWindow(
        RecordingCompletionResult completion,
        ReticleSettings settings,
        SettingsStore settingsStore,
        TempCaptureStore? tempCaptureStore = null,
        VideoClipboardService? clipboardService = null,
        bool enableMediaElementLoad = true,
        Action<string, string>? errorReporter = null)
    {
        ArgumentNullException.ThrowIfNull(completion);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(settingsStore);

        if (string.IsNullOrWhiteSpace(completion.OutputPath))
        {
            throw new ArgumentException("Completion output path is required.", nameof(completion));
        }

        VideoFilePath = Path.GetFullPath(completion.OutputPath);
        if (!File.Exists(VideoFilePath))
        {
            throw new FileNotFoundException("Recorded MP4 file does not exist.", VideoFilePath);
        }

        _settings = settings;
        _tempCaptureStore = tempCaptureStore ?? new TempCaptureStore();
        _clipboardService = clipboardService ?? new VideoClipboardService(settingsStore);
        _enableMediaElementLoad = enableMediaElementLoad;
        _errorReporter = errorReporter ?? ShowErrorDialog;
        _totalDuration = completion.Duration > TimeSpan.Zero ? completion.Duration : TimeSpan.FromSeconds(1);

        Title = $"Reticle Recording Preview - {Path.GetFileName(VideoFilePath)}";
        Width = 820;
        Height = 560;
        MinWidth = 580;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = WindowSurface;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;

        Grid rootGrid = new()
        {
            Margin = new Thickness(14),
        };
        rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        _metadataText = new TextBlock
        {
            Text = string.Create(
                CultureInfo.InvariantCulture,
                $"{Path.GetFileName(VideoFilePath)}   \u2022   {completion.CaptureBounds.Width} \u00D7 {completion.CaptureBounds.Height} px   \u2022   {RecordingSessionController.FormatElapsed(completion.Duration)}"),
            Foreground = TextSecondary,
            FontSize = 12.5,
            Margin = new Thickness(2, 0, 2, 10),
        };
        Grid.SetRow(_metadataText, 0);
        rootGrid.Children.Add(_metadataText);

        _mediaElement = new MediaElement
        {
            LoadedBehavior = MediaState.Manual,
            UnloadedBehavior = MediaState.Close,
            ScrubbingEnabled = true,
            Stretch = Stretch.Uniform,
        };
        _mediaElement.MediaOpened += OnMediaOpened;
        _mediaElement.MediaEnded += OnMediaEnded;

        Border videoStage = new()
        {
            Background = VideoStageSurface,
            BorderBrush = BorderStroke,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(6),
            Child = _mediaElement,
        };
        Grid.SetRow(videoStage, 1);
        rootGrid.Children.Add(videoStage);

        Grid transportGrid = new()
        {
            Margin = new Thickness(0, 12, 0, 12),
            VerticalAlignment = VerticalAlignment.Center,
        };
        transportGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        transportGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        transportGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _playPauseButton = CreateButton("\u25B6 Play", "Play or pause video (Space)", SecondaryButton, minWidth: 86);
        _playPauseButton.Click += (_, _) => TogglePlayPause();
        Grid.SetColumn(_playPauseButton, 0);
        transportGrid.Children.Add(_playPauseButton);

        _scrubSlider = new Slider
        {
            Minimum = 0,
            Maximum = Math.Max(0.1, _totalDuration.TotalSeconds),
            Value = 0,
            IsMoveToPointEnabled = true,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 12, 0),
        };
        _scrubSlider.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler(OnSliderDragStarted));
        _scrubSlider.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler(OnSliderDragCompleted));
        _scrubSlider.ValueChanged += OnScrubSliderValueChanged;
        Grid.SetColumn(_scrubSlider, 1);
        transportGrid.Children.Add(_scrubSlider);

        _positionText = new TextBlock
        {
            Foreground = TextPrimary,
            FontFamily = new System.Windows.Media.FontFamily("Consolas, Segoe UI"),
            FontSize = 12.5,
            VerticalAlignment = VerticalAlignment.Center,
            MinWidth = 96,
            TextAlignment = TextAlignment.Right,
        };
        Grid.SetColumn(_positionText, 2);
        transportGrid.Children.Add(_positionText);

        Border transportCard = new()
        {
            Background = CardSurface,
            BorderBrush = BorderStroke,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 8, 10, 8),
            Margin = new Thickness(0, 10, 0, 10),
            Child = transportGrid,
        };
        Grid.SetRow(transportCard, 2);
        rootGrid.Children.Add(transportCard);

        DockPanel actionDock = new()
        {
            LastChildFill = false,
        };

        _statusText = new TextBlock
        {
            Text = "Ready \u2014 Copy pastes directly into Teams, Slack, Outlook, or Explorer.",
            Foreground = TextSecondary,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
        };
        DockPanel.SetDock(_statusText, Dock.Left);
        actionDock.Children.Add(_statusText);

        WpfButton closeButton = CreateButton("Close", "Close preview (Esc)", SecondaryButton, minWidth: 80);
        closeButton.Margin = new Thickness(8, 0, 0, 0);
        closeButton.Click += (_, _) => Close();

        WpfButton saveAsButton = CreateButton("\uD83D\uDCBE Save As...", "Export MP4 to a chosen folder (Ctrl+S)", SecondaryButton, minWidth: 110);
        saveAsButton.Margin = new Thickness(8, 0, 0, 0);
        saveAsButton.Click += (_, _) => TriggerSaveAs();

        WpfButton copyButton = CreateButton("\u2398 Copy to Clipboard", "Copy MP4 file drop to clipboard (Ctrl+C)", PrimaryAccent, minWidth: 152);
        copyButton.Click += (_, _) => TriggerCopyToClipboard();

        StackPanel buttonGroup = new()
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
        };
        buttonGroup.Children.Add(copyButton);
        buttonGroup.Children.Add(saveAsButton);
        buttonGroup.Children.Add(closeButton);
        DockPanel.SetDock(buttonGroup, Dock.Right);
        actionDock.Children.Add(buttonGroup);

        Grid.SetRow(actionDock, 3);
        rootGrid.Children.Add(actionDock);

        Content = rootGrid;

        _playbackTimer = new DispatcherTimer(DispatcherPriority.Render, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(100),
        };
        _playbackTimer.Tick += OnPlaybackTimerTick;

        UpdatePositionDisplay(TimeSpan.Zero);

        Loaded += OnWindowLoaded;
        PreviewKeyDown += OnWindowPreviewKeyDown;
        Closed += OnWindowClosed;
    }

    public string VideoFilePath { get; }

    public bool WasCopiedToClipboard { get; private set; }

    public string? LastSavedFilePath { get; private set; }

    public string? LastErrorMessage { get; private set; }

    public string MetadataSummary => _metadataText.Text;

    public string PositionSummary => _positionText.Text;

    public double CurrentScrubSeconds => _scrubSlider.Value;

    public VideoPreviewOutcome BuildOutcome()
    {
        return new VideoPreviewOutcome(WasCopiedToClipboard, LastSavedFilePath);
    }

    public void TogglePlayPause()
    {
        if (_isPlaying)
        {
            PausePlayback();
        }
        else
        {
            StartPlayback();
        }
    }

    public void SeekToSeconds(double seconds)
    {
        double clamped = Math.Clamp(seconds, 0, _scrubSlider.Maximum);
        _isSuppressingSliderCallback = true;
        try
        {
            _scrubSlider.Value = clamped;
        }
        finally
        {
            _isSuppressingSliderCallback = false;
        }

        TimeSpan target = TimeSpan.FromSeconds(clamped);
        if (_enableMediaElementLoad && _mediaElement.Source is not null)
        {
            _mediaElement.Position = target;
        }

        UpdatePositionDisplay(target);
    }

    public void TriggerCopyToClipboard()
    {
        try
        {
            _clipboardService.CopyVideoFileToClipboard(VideoFilePath);
            WasCopiedToClipboard = true;
            LastErrorMessage = null;
            _statusText.Text = "Copied MP4 file to clipboard (ready to paste).";
            _statusText.Foreground = StatusSuccess;
        }
        catch (Exception ex)
        {
            LastErrorMessage = ex.Message;
            _statusText.Text = $"Clipboard copy failed: {ex.Message}";
            _statusText.Foreground = StatusError;
            _errorReporter("Reticle Preview", $"Unable to copy video to clipboard: {ex.Message}");
        }
    }

    public string? TriggerSaveAs()
    {
        try
        {
            string? saved = _clipboardService.SaveVideoWithDialog(VideoFilePath, _settings, _tempCaptureStore);
            if (!string.IsNullOrWhiteSpace(saved))
            {
                LastSavedFilePath = saved;
                LastErrorMessage = null;
                _statusText.Text = $"Saved to {Path.GetFileName(saved)}";
                _statusText.Foreground = StatusSuccess;
            }

            return saved;
        }
        catch (Exception ex)
        {
            LastErrorMessage = ex.Message;
            _statusText.Text = $"Save failed: {ex.Message}";
            _statusText.Foreground = StatusError;
            _errorReporter("Reticle Preview", $"Unable to save video: {ex.Message}");
            return null;
        }
    }

    private void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        if (!_enableMediaElementLoad)
        {
            return;
        }

        try
        {
            _mediaElement.Source = new Uri(VideoFilePath, UriKind.Absolute);
            _mediaElement.Play();
            _mediaElement.Pause();
            _mediaElement.Position = TimeSpan.Zero;
        }
        catch (Exception ex)
        {
            LastErrorMessage = ex.Message;
            _statusText.Text = $"Video playback unavailable: {ex.Message}";
            _statusText.Foreground = StatusError;
        }
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _playbackTimer.Stop();
        if (_enableMediaElementLoad)
        {
            _mediaElement.Stop();
            _mediaElement.Close();
            _mediaElement.Source = null;
        }
    }

    private void OnMediaOpened(object sender, RoutedEventArgs e)
    {
        if (_mediaElement.NaturalDuration.HasTimeSpan && _mediaElement.NaturalDuration.TimeSpan > TimeSpan.Zero)
        {
            _totalDuration = _mediaElement.NaturalDuration.TimeSpan;
            _scrubSlider.Maximum = Math.Max(0.1, _totalDuration.TotalSeconds);
            UpdatePositionDisplay(_mediaElement.Position);
        }
    }

    private void OnMediaEnded(object sender, RoutedEventArgs e)
    {
        PausePlayback();
        SeekToSeconds(0);
    }

    private void StartPlayback()
    {
        if (_enableMediaElementLoad && _mediaElement.Source is not null)
        {
            if (_scrubSlider.Value >= _scrubSlider.Maximum - 0.05)
            {
                SeekToSeconds(0);
            }

            _mediaElement.Play();
        }

        _isPlaying = true;
        _playPauseButton.Content = "\u23F8 Pause";
        _playbackTimer.Start();
    }

    private void PausePlayback()
    {
        if (_enableMediaElementLoad && _mediaElement.Source is not null)
        {
            _mediaElement.Pause();
        }

        _isPlaying = false;
        _playPauseButton.Content = "\u25B6 Play";
        _playbackTimer.Stop();
    }

    private void OnPlaybackTimerTick(object? sender, EventArgs e)
    {
        if (_isDraggingThumb || !_enableMediaElementLoad || _mediaElement.Source is null)
        {
            return;
        }

        TimeSpan position = _mediaElement.Position;
        _isSuppressingSliderCallback = true;
        try
        {
            _scrubSlider.Value = Math.Clamp(position.TotalSeconds, 0, _scrubSlider.Maximum);
        }
        finally
        {
            _isSuppressingSliderCallback = false;
        }

        UpdatePositionDisplay(position);
    }

    private void OnSliderDragStarted(object sender, DragStartedEventArgs e)
    {
        _isDraggingThumb = true;
    }

    private void OnSliderDragCompleted(object sender, DragCompletedEventArgs e)
    {
        _isDraggingThumb = false;
        SeekToSeconds(_scrubSlider.Value);
    }

    private void OnScrubSliderValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isSuppressingSliderCallback)
        {
            return;
        }

        TimeSpan target = TimeSpan.FromSeconds(e.NewValue);
        if (_enableMediaElementLoad && _mediaElement.Source is not null)
        {
            _mediaElement.Position = target;
        }

        UpdatePositionDisplay(target);
    }

    private void OnWindowPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        ModifierKeys modifiers = Keyboard.Modifiers;
        if (modifiers == ModifierKeys.Control && e.Key == Key.C)
        {
            e.Handled = true;
            TriggerCopyToClipboard();
        }
        else if (modifiers == ModifierKeys.Control && e.Key == Key.S)
        {
            e.Handled = true;
            TriggerSaveAs();
        }
        else if (modifiers == ModifierKeys.None && e.Key == Key.Space)
        {
            e.Handled = true;
            TogglePlayPause();
        }
        else if (modifiers == ModifierKeys.None && e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
        }
    }

    private void UpdatePositionDisplay(TimeSpan current)
    {
        string left = RecordingSessionController.FormatElapsed(current);
        string right = RecordingSessionController.FormatElapsed(_totalDuration);
        _positionText.Text = $"{left} / {right}";
    }

    private void ShowErrorDialog(string title, string message)
    {
        System.Windows.MessageBox.Show(
            this,
            message,
            title,
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
    }

    private static WpfButton CreateButton(
        string text,
        string tooltip,
        SolidColorBrush background,
        double minWidth)
    {
        return new WpfButton
        {
            Content = text,
            ToolTip = tooltip,
            MinWidth = minWidth,
            Height = 32,
            Padding = new Thickness(12, 4, 12, 4),
            Background = background,
            Foreground = TextPrimary,
            BorderBrush = BorderStroke,
            BorderThickness = new Thickness(1),
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Focusable = false,
            Cursor = WpfCursors.Hand,
        };
    }

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b, byte a)
    {
        SolidColorBrush brush = new(MediaColor.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }
}
