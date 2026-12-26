using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.ExceptionServices;
using Reticle.Core.Capture;
using Reticle.Core.Config;

namespace Reticle.Core.Video;

public enum RecordingSessionState
{
    Ready = 0,
    Recording = 1,
    Paused = 2,
    Completed = 3,
    Cancelled = 4,
}

public sealed record RecordingCompletionResult(
    string OutputPath,
    int FramesWritten,
    TimeSpan Duration,
    Rectangle CaptureBounds);

public sealed class RecordingSessionController : IDisposable
{
    private enum TerminalAction
    {
        None = 0,
        Stop = 1,
        Cancel = 2,
    }

    private readonly object _syncRoot = new();
    private readonly IScreenBitmapCapturer _screenCapturer;
    private readonly TempCaptureStore _tempCaptureStore;
    private readonly Func<TimeSpan> _monotonicClock;
    private readonly ManualResetEventSlim _wakeSignal = new(false);

    private Mp4FrameWriter? _writer;
    private Thread? _workerThread;
    private TimeSpan _startedOrigin;
    private TimeSpan _pausedElapsedSnapshot;
    private TimeSpan _completedDuration;
    private int _completedFramesWritten;
    private Exception? _terminalException;
    private TerminalAction _terminalAction;
    private RecordingSessionState _state = RecordingSessionState.Ready;
    private bool _disposed;

    public RecordingSessionController(
        Rectangle selectedRegion,
        int fps = ReticleSettings.DefaultVideoFps,
        bool captureCursor = false,
        IScreenBitmapCapturer? screenCapturer = null,
        TempCaptureStore? tempCaptureStore = null,
        Func<TimeSpan>? monotonicClock = null)
    {
        _screenCapturer = screenCapturer ?? new ScreenBitmapCapturer();
        _tempCaptureStore = tempCaptureStore ?? new TempCaptureStore();
        _monotonicClock = monotonicClock ?? (() => Stopwatch.GetElapsedTime(0));

        Rectangle virtualBounds = _screenCapturer.GetVirtualScreenBounds();
        CaptureBounds = Mp4FrameWriter.AlignCaptureBounds(selectedRegion, virtualBounds);
        Fps = fps <= 0 ? ReticleSettings.DefaultVideoFps : Math.Clamp(fps, 1, 120);
        CaptureCursor = captureCursor;
    }

    public event EventHandler<RecordingSessionState>? StateChanged;

    public Rectangle CaptureBounds { get; }

    public int Fps { get; }

    public bool CaptureCursor { get; }

    public string? OutputPath { get; private set; }

    public RecordingSessionState State
    {
        get
        {
            lock (_syncRoot)
            {
                return _state;
            }
        }
    }

    public int FramesWritten
    {
        get
        {
            lock (_syncRoot)
            {
                return _state == RecordingSessionState.Completed
                    ? _completedFramesWritten
                    : (_writer?.FramesWritten ?? 0);
            }
        }
    }

    public TimeSpan Elapsed
    {
        get
        {
            lock (_syncRoot)
            {
                return GetElapsedLocked();
            }
        }
    }

    public string FormattedElapsed => FormatElapsed(Elapsed);

    public static string FormatElapsed(TimeSpan elapsed)
    {
        if (elapsed <= TimeSpan.Zero)
        {
            return "00:00";
        }

        int totalMinutes = (int)Math.Floor(elapsed.TotalMinutes);
        int seconds = elapsed.Seconds;
        return string.Create(CultureInfo.InvariantCulture, $"{totalMinutes:D2}:{seconds:D2}");
    }

    public void Start()
    {
        TaskCompletionSource startupSignal = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Thread worker;

        lock (_syncRoot)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_state != RecordingSessionState.Ready)
            {
                throw new InvalidOperationException($"Cannot start recording from state {_state}.");
            }

            string allocatedPath = _tempCaptureStore.AllocateCapturePath();
            OutputPath = allocatedPath;
            _terminalAction = TerminalAction.None;
            _terminalException = null;
            _wakeSignal.Reset();

            worker = new Thread(() => RunMtaEncodingWorker(allocatedPath, startupSignal))
            {
                Name = "Reticle.RecordingPump",
                IsBackground = true,
            };
            worker.SetApartmentState(ApartmentState.MTA);
            _workerThread = worker;
        }

        worker.Start();
        startupSignal.Task.GetAwaiter().GetResult();
        StateChanged?.Invoke(this, RecordingSessionState.Recording);
    }

    public void Pause()
    {
        bool changed = false;

        lock (_syncRoot)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_state == RecordingSessionState.Recording && _writer is not null && _terminalAction == TerminalAction.None)
            {
                TimeSpan wall = GetWallElapsedLocked();
                _writer.Pause(wall);
                _pausedElapsedSnapshot = _writer.GetCompensatedTimestamp(wall);
                _state = RecordingSessionState.Paused;
                _wakeSignal.Set();
                changed = true;
            }
        }

        if (changed)
        {
            StateChanged?.Invoke(this, RecordingSessionState.Paused);
        }
    }

    public void Resume()
    {
        bool changed = false;

        lock (_syncRoot)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_state == RecordingSessionState.Paused && _writer is not null && _terminalAction == TerminalAction.None)
            {
                TimeSpan wall = GetWallElapsedLocked();
                _writer.Resume(wall);
                _state = RecordingSessionState.Recording;
                _wakeSignal.Set();
                changed = true;
            }
        }

        if (changed)
        {
            StateChanged?.Invoke(this, RecordingSessionState.Recording);
        }
    }

    public RecordingCompletionResult Stop()
    {
        Thread? workerToJoin;

        lock (_syncRoot)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_state is not RecordingSessionState.Recording and not RecordingSessionState.Paused)
            {
                throw new InvalidOperationException($"Cannot stop recording from state {_state}.");
            }

            _terminalAction = TerminalAction.Stop;
            _wakeSignal.Set();
            workerToJoin = _workerThread;
        }

        workerToJoin?.Join();

        RecordingCompletionResult result;
        Exception? failure;
        lock (_syncRoot)
        {
            _workerThread = null;
            failure = _terminalException;
            if (failure is null)
            {
                string outputPath = OutputPath ?? throw new InvalidOperationException("Recording output path is missing.");
                _state = RecordingSessionState.Completed;
                _tempCaptureStore.PurgeExpiredCaptures(excludePath: outputPath);
                result = new RecordingCompletionResult(outputPath, _completedFramesWritten, _completedDuration, CaptureBounds);
            }
            else
            {
                _state = RecordingSessionState.Cancelled;
                result = null!;
            }
        }

        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }

        StateChanged?.Invoke(this, RecordingSessionState.Completed);
        return result;
    }

    public void Cancel()
    {
        Thread? workerToJoin = null;
        bool cancelledWithoutWorker = false;

        lock (_syncRoot)
        {
            if (_state is RecordingSessionState.Completed or RecordingSessionState.Cancelled)
            {
                return;
            }

            if (_state == RecordingSessionState.Ready || _workerThread is null)
            {
                OutputPath = null;
                _state = RecordingSessionState.Cancelled;
                cancelledWithoutWorker = true;
            }
            else
            {
                _terminalAction = TerminalAction.Cancel;
                _wakeSignal.Set();
                workerToJoin = _workerThread;
            }
        }

        if (cancelledWithoutWorker)
        {
            StateChanged?.Invoke(this, RecordingSessionState.Cancelled);
            return;
        }

        workerToJoin?.Join();

        bool notifyCancelled = false;
        lock (_syncRoot)
        {
            _workerThread = null;
            if (_state != RecordingSessionState.Cancelled)
            {
                OutputPath = null;
                _state = RecordingSessionState.Cancelled;
                notifyCancelled = true;
            }
        }

        if (notifyCancelled)
        {
            StateChanged?.Invoke(this, RecordingSessionState.Cancelled);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        Cancel();

        lock (_syncRoot)
        {
            _disposed = true;
            _wakeSignal.Dispose();
        }
    }

    private void RunMtaEncodingWorker(string allocatedPath, TaskCompletionSource startupSignal)
    {
        Mp4FrameWriter? writer = null;
        Bitmap? frameBuffer = null;

        try
        {
            writer = new Mp4FrameWriter(allocatedPath, CaptureBounds.Width, CaptureBounds.Height, Fps);
            frameBuffer = new Bitmap(CaptureBounds.Width, CaptureBounds.Height, PixelFormat.Format32bppRgb);

            lock (_syncRoot)
            {
                _startedOrigin = _monotonicClock();
                _screenCapturer.CaptureRegionInto(frameBuffer, CaptureBounds, CaptureCursor);
                writer.WriteFrame(frameBuffer, TimeSpan.Zero);
                _writer = writer;
                _state = RecordingSessionState.Recording;
            }

            startupSignal.TrySetResult();
        }
        catch (Exception ex)
        {
            frameBuffer?.Dispose();
            writer?.Abandon();
            writer?.Dispose();

            lock (_syncRoot)
            {
                _writer = null;
                OutputPath = null;
                _state = RecordingSessionState.Ready;
            }

            startupSignal.TrySetException(ex);
            return;
        }

        TimeSpan frameInterval = TimeSpan.FromTicks(Math.Max(1L, TimeSpan.TicksPerSecond / Fps));
        TimeSpan nextFrameWallTarget = frameInterval;

        try
        {
            while (true)
            {
                TerminalAction action;
                RecordingSessionState currentState;
                TimeSpan waitDuration;

                lock (_syncRoot)
                {
                    action = _terminalAction;
                    currentState = _state;
                    _wakeSignal.Reset();

                    if (action != TerminalAction.None)
                    {
                        break;
                    }

                    if (currentState == RecordingSessionState.Paused)
                    {
                        waitDuration = Timeout.InfiniteTimeSpan;
                    }
                    else
                    {
                        TimeSpan nowWall = GetWallElapsedLocked();
                        waitDuration = nextFrameWallTarget > nowWall
                            ? nextFrameWallTarget - nowWall
                            : TimeSpan.Zero;
                    }
                }

                if (waitDuration == Timeout.InfiniteTimeSpan)
                {
                    _wakeSignal.Wait();
                    lock (_syncRoot)
                    {
                        nextFrameWallTarget = GetWallElapsedLocked();
                    }

                    continue;
                }

                if (waitDuration > TimeSpan.Zero)
                {
                    _wakeSignal.Wait(waitDuration);
                }

                lock (_syncRoot)
                {
                    if (_terminalAction != TerminalAction.None)
                    {
                        break;
                    }

                    if (_state != RecordingSessionState.Recording)
                    {
                        continue;
                    }

                    TimeSpan wallNow = GetWallElapsedLocked();
                    if (wallNow + TimeSpan.FromMilliseconds(1) < nextFrameWallTarget)
                    {
                        continue;
                    }

                    _screenCapturer.CaptureRegionInto(frameBuffer, CaptureBounds, CaptureCursor);
                    writer.WriteFrame(frameBuffer, wallNow);
                    nextFrameWallTarget = wallNow + frameInterval;
                }
            }

            TerminalAction finalAction;
            lock (_syncRoot)
            {
                finalAction = _terminalAction;
            }

            if (finalAction == TerminalAction.Stop)
            {
                lock (_syncRoot)
                {
                    if (writer.FramesWritten == 0)
                    {
                        if (writer.IsPaused)
                        {
                            writer.Resume(GetWallElapsedLocked());
                        }

                        _screenCapturer.CaptureRegionInto(frameBuffer, CaptureBounds, CaptureCursor);
                        writer.WriteFrame(frameBuffer, GetWallElapsedLocked());
                    }

                    _completedDuration = writer.GetCompensatedTimestamp(GetWallElapsedLocked());
                    _completedFramesWritten = writer.FramesWritten;
                }

                writer.Complete();
            }
            else
            {
                writer.Abandon();
            }
        }
        catch (Exception ex)
        {
            lock (_syncRoot)
            {
                _terminalException = ex;
            }

            writer.Abandon();
        }
        finally
        {
            lock (_syncRoot)
            {
                _writer = null;
            }

            frameBuffer.Dispose();
            writer.Dispose();
        }
    }

    private TimeSpan GetWallElapsedLocked()
    {
        TimeSpan delta = _monotonicClock() - _startedOrigin;
        return delta < TimeSpan.Zero ? TimeSpan.Zero : delta;
    }

    private TimeSpan GetElapsedLocked()
    {
        return _state switch
        {
            RecordingSessionState.Recording when _writer is not null =>
                _writer.GetCompensatedTimestamp(GetWallElapsedLocked()),
            RecordingSessionState.Paused => _pausedElapsedSnapshot,
            RecordingSessionState.Completed => _completedDuration,
            _ => TimeSpan.Zero,
        };
    }
}
