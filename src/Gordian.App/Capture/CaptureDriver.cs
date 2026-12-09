// src/Gordian.App/Capture/CaptureDriver.cs
using System;
using System.Diagnostics;
using System.Threading;
using Avalonia.Threading;
using Gordian.App.Audio;
using Gordian.App.Graphics;
using Gordian.Core.Config;
using Gordian.Core.Diagnostics;
using Gordian.Core.World;
using Gordian.Engine.Capture;
using Gordian.Engine.Sessions;
using NeoVeldrid;

namespace Gordian.App.Capture
{
    /// <summary>
    /// Cutscene capture mode (<c>--capture</c>, <c>docs/events/capture-mode.md</c>): the App side. One viewport, the first
    /// main viewport to render, drives the game while it runs: each of its frames waits for its 30 fps slot, steps the game
    /// clock by whole 60 Hz frames (<see cref="GameFrameClock"/>), runs exactly one game update on the UI thread (the input
    /// loop's tick, which the 16 ms timer then leaves to this), renders with the same step, and is stamped, read back and
    /// recorded (<see cref="CaptureRecorder"/>). The Engine's <see cref="CaptureTimeline"/> builds the row and presses.
    /// </summary>
    internal sealed class CaptureDriver : IDisposable
    {
        /// <summary>Frames per second while capture mode is on.</summary>
        public const int FramesPerSecond = 30;

        /// <summary>Seconds of audio the ring keeps: the pre window plus room for the encoder to lag.</summary>
        private const double AudioSlackSeconds = 8.0;

        /// <summary>The running capture mode, or null when the client was not started with <c>--capture</c>.</summary>
        public static CaptureDriver? Current { get; private set; }

        /// <summary>Turns capture mode on for this process (call once at startup).</summary>
        public static void Start(CaptureLaunchOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);
            if (!options.Enabled || Current != null) return;
            foreach (string error in options.Errors) GordianLog.Warn(LogCategories.App, $"Capture option ignored: {error}");
            Current = new CaptureDriver(options);
        }

        /// <summary>Ends capture mode, finishing any run (call at exit).</summary>
        public static void Stop()
        {
            var current = Current;
            Current = null;
            current?.Dispose();
        }

        private readonly CaptureLaunchOptions _options;
        private object? _owner;
        private CaptureRecorder? _recorder;
        private CaptureAudioRing? _audio;
        private CaptureTimeline? _timeline;
        private CaptureReadback? _readback;
        private long _scheduleStart;
        private long _slots;
        private long _lastFrameStart;
        private int _step = GameFrameClock.MinStepFrames;
        private long _frame = -1;
        private bool _armed;
        private CaptureFrameResult? _result;
        private PendingFrame? _copied;

        /// <summary>A frame copied for readback, waiting for its present time.</summary>
        private sealed class PendingFrame
        {
            public CaptureRow Row = null!;
            public long PresentTimestamp;
        }

        private CaptureDriver(CaptureLaunchOptions options)
        {
            _options = options;
            Settings = new CaptureSettings();
            options.ApplyTo(Settings);
            Clock = new GameFrameClock(Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency);
            // Actor colour fades and actor effects run on the game clock, in step with the event VM.
            ActorColorTrack.ClockOverride = () => Clock.Seconds;
            // So does the animation's frame-time claim: each frame gets exactly the game's step.
            Gordian.Core.Animation.EntityAnimationState.ClockOverride = () => Clock.Timestamp;
            OutputDirectory = options.ResolveOutputDirectory(GordianStorage.RootDataDirectory);
            GordianLog.Info(LogCategories.App, $"Capture mode on: {FramesPerSecond} fps, one game update per frame; runs go to {OutputDirectory} (encoder {options.FfmpegPath}); mode {Settings.ModeText}, {(Settings.Armed ? "armed" : "disarmed")}.");
        }

        /// <summary>The capture's settings (launch arguments, then <c>/capture</c>).</summary>
        public CaptureSettings Settings { get; }

        /// <summary>The game clock every frame steps.</summary>
        public GameFrameClock Clock { get; }

        /// <summary>Where run directories go.</summary>
        public string OutputDirectory { get; }

        /// <summary>The input loop's tick (set by the main window): runs every session's update with the given step, on the UI thread.</summary>
        public Action<TimeSpan>? GameTick { get; set; }

        /// <summary>Whether a viewport drives the game update (the input loop's timer then leaves the sessions alone).</summary>
        public bool DrivesTicks => Volatile.Read(ref _owner) != null && GameTick != null;

        /// <summary>Whether <paramref name="viewport"/> is the one driving the capture.</summary>
        public bool IsDriver(object viewport) => ReferenceEquals(Volatile.Read(ref _owner), viewport);

        /// <summary>The stamp to draw on this frame, or null.</summary>
        public string? Stamp => _result?.Stamp;

        /// <summary><c>/capture</c> for a session: the Engine's command handling with the recorder's status.</summary>
        public string HandleCommand(string args) =>
            CaptureCommands.Apply(Settings, args, () => _recorder?.Status ?? $"Capture: {(Settings.Armed ? "armed" : "disarmed")}, no frame recorded yet; mode {Settings.ModeText}.");

        /// <summary>Makes <paramref name="viewport"/> the driver if none is; true when it is the driver.</summary>
        public bool TryClaim(object viewport)
        {
            Interlocked.CompareExchange(ref _owner, viewport, null);
            return IsDriver(viewport);
        }

        /// <summary>
        /// The driver viewport's render loop stopped (call under its GPU lock, on its render thread): the run in progress is
        /// finished with the frames read back, and the timer drives the game again.
        /// </summary>
        public void Release(object viewport, GraphicsDevice? gd)
        {
            if (!IsDriver(viewport)) return;
            if (gd != null) _readback?.Drain(gd, OnFrameRead);
            _readback?.Dispose();
            _readback = null;
            _recorder?.StopRun(Stopwatch.GetTimestamp(), "the viewport closed");
            Volatile.Write(ref _owner, null);
        }

        /// <summary>
        /// Starts a frame (render thread, outside the GPU lock): waits for its 30 fps slot, steps the game clock and runs one
        /// game update on the UI thread with this frame's step, the session's capture timeline around it. Returns the step in
        /// seconds, which the frame renders with; false when the loop is being stopped.
        /// </summary>
        public bool BeginFrame(CharacterSession? session, CancellationToken token, out float deltaSeconds)
        {
            deltaSeconds = GameFrameClock.MinStepFrames / 60f;
            WaitForSlot(token);
            if (token.IsCancellationRequested) return false;
            long start = Stopwatch.GetTimestamp();
            double elapsed = _lastFrameStart == 0 ? GameFrameClock.MinStepFrames / 60.0 : (start - _lastFrameStart) / (double)Stopwatch.Frequency;
            _lastFrameStart = start;
            _step = Clock.Step(elapsed);
            deltaSeconds = _step / 60f;
            _result = null;
            EnsureAudio();
            SyncTimeline(session);
            var timeline = _timeline;
            if (timeline != null) timeline.StepFrames = _step;

            var tick = GameTick;
            if (tick == null) return true;
            var step = GameFrameClock.StepTime(_step);
            try
            {
                var update = Dispatcher.UIThread.InvokeAsync(() =>
                {
                    timeline?.BeforeTick();
                    try
                    {
                        tick(step);
                    }
                    finally
                    {
                        timeline?.AfterTick();
                    }
                }, DispatcherPriority.Send);
                update.GetTask().Wait(token);
            }
            catch (OperationCanceledException)
            {
                return false;
            }
            catch (AggregateException ex)
            {
                GordianLog.Warn(LogCategories.App, $"Capture: the game update failed: {ex.InnerException?.Message ?? ex.Message}");
            }
            return !token.IsCancellationRequested;
        }

        /// <summary>
        /// After the scene pass (render thread): the frame's row and stamp. The frame number counts from arming and never
        /// resets while armed.
        /// </summary>
        public void AfterScene()
        {
            var timeline = _timeline;
            if (timeline == null) return;
            bool armed = Settings.Armed;
            if (armed != _armed)
            {
                _armed = armed;
                _frame = -1;
                GordianLog.Info(LogCategories.App, armed ? "Capture: armed; frame numbers start at 0." : "Capture: disarmed.");
            }
            if (armed) _frame++;
            _result = timeline.EndFrame(Math.Max(0, _frame), stamped: armed && Settings.Stamp);
        }

        /// <summary>Copies the finished frame (back buffer, after the stamp) for readback; call under the GPU lock before presenting.</summary>
        public void CopyFrame(GraphicsDevice gd, Framebuffer framebuffer)
        {
            _copied = null;
            if (_result is not { } result || !_armed) return;
            _readback ??= new CaptureReadback();
            var pending = new PendingFrame { Row = result.Row };
            try
            {
                _readback.Copy(gd, framebuffer.ColorTargets[0].Target, pending, OnFrameRead);
                _copied = pending;
            }
            catch (Exception ex)
            {
                GordianLog.Warn(LogCategories.Graphics, $"Capture: frame {result.Row.Frame} could not be copied: {ex.Message}");
            }
        }

        /// <summary>The frame was presented (under the GPU lock): its present time, and the frames the GPU has finished copying go to the recorder.</summary>
        public void FramePresented(GraphicsDevice gd)
        {
            long now = Stopwatch.GetTimestamp();
            if (_copied is { } copied) copied.PresentTimestamp = now;
            _copied = null;
            NotePresent(now);
            _readback?.CollectReady(gd, OnFrameRead);
        }

        private readonly System.Collections.Generic.List<double> _eventIntervals = new();
        private long _lastPresent;

        /// <summary>
        /// The present intervals of each event, logged when it ends (armed or not), so the cost of reading frames back can be
        /// compared with capture on and off (the spec's verification asks for both).
        /// </summary>
        private void NotePresent(long now)
        {
            var row = _result?.Row;
            if (_lastPresent != 0 && row?.Event != null) _eventIntervals.Add((now - _lastPresent) * 1000.0 / Stopwatch.Frequency);
            _lastPresent = now;
            if (row?.EventEnd is not { } ended || _eventIntervals.Count == 0) return;
            _eventIntervals.Sort();
            double mean = 0;
            foreach (double interval in _eventIntervals) mean += interval;
            mean /= _eventIntervals.Count;
            int over = _eventIntervals.FindAll(i => i > 40.0).Count;
            GordianLog.Info(LogCategories.App, FormattableString.Invariant(
                $"Capture: event {ended.Id} presented {_eventIntervals.Count + 1} frames ({(_armed ? "recording" : "disarmed")}): interval ms mean {mean:0.00}, median {_eventIntervals[_eventIntervals.Count / 2]:0.00}, p95 {_eventIntervals[(int)(_eventIntervals.Count * 0.95)]:0.00}, max {_eventIntervals[^1]:0.00}, over 40 ms {over}."));
            _eventIntervals.Clear();
        }

        private void OnFrameRead(object token, ReadOnlySpan<byte> rows, int width, int height, int rowPitch, bool bgra)
        {
            if (token is not PendingFrame frame) return;
            _recorder ??= new CaptureRecorder(Settings, _audio, OutputDirectory, _options.FfmpegPath);
            _recorder.OnFrame(frame.Row, frame.PresentTimestamp, rows, width, height, rowPitch, bgra);
        }

        /// <summary>
        /// Waits for this frame's slot: slots are 1/30 s apart on a fixed schedule, so the frames average exactly 30 fps and
        /// the 60 Hz carry absorbs the jitter; a frame that misses a whole slot starts the schedule again from now.
        /// </summary>
        private void WaitForSlot(CancellationToken token)
        {
            long now = Stopwatch.GetTimestamp();
            long slot = _scheduleStart + _slots * Stopwatch.Frequency / FramesPerSecond;
            if (_scheduleStart == 0 || now - slot > Stopwatch.Frequency / FramesPerSecond)
            {
                _scheduleStart = slot = now;
                _slots = 0;
            }
            long remaining = slot - now;
            if (remaining > Stopwatch.Frequency / 500)
            {
                token.WaitHandle.WaitOne(TimeSpan.FromSeconds((remaining - Stopwatch.Frequency / 1000) / (double)Stopwatch.Frequency));
            }
            while (Stopwatch.GetTimestamp() < slot && !token.IsCancellationRequested) Thread.SpinWait(64);
            _slots++;
        }

        /// <summary>The mixer's output into the audio ring, once the audio engine runs.</summary>
        private void EnsureAudio()
        {
            if (_audio != null) return;
            var engine = GameAudioService.Instance.Engine;
            if (!engine.IsAvailable) return;
            _audio = new CaptureAudioRing(engine.Mixer.OutputRate, Settings.PreSeconds + AudioSlackSeconds);
            engine.CaptureTap = _audio;
        }

        /// <summary>Follows the viewport's session: a new timeline, on the game clock, when it changes.</summary>
        private void SyncTimeline(CharacterSession? session)
        {
            if (ReferenceEquals(_timeline?.Session, session)) return;
            _timeline?.Dispose();
            _timeline = null;
            if (session == null) return;
            session.Events.Presentation.Clock = () => Clock.Seconds;
            _timeline = CaptureTimeline.For(session, Settings);
            GordianLog.Info(LogCategories.App, $"Capture: following '{session.CharacterName}'.");
        }

        public void Dispose()
        {
            _timeline?.Dispose();
            _timeline = null;
            _recorder?.Dispose();
            if (_audio != null) GameAudioService.Instance.Engine.CaptureTap = null;
            ActorColorTrack.ClockOverride = null;
            Gordian.Core.Animation.EntityAnimationState.ClockOverride = null;
        }
    }
}
