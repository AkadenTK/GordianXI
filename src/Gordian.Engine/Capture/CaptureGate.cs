// src/Gordian.Engine/Capture/CaptureGate.cs
using System;
using System.Collections.Generic;
using Gordian.Engine.Events;

namespace Gordian.Engine.Capture
{
    /// <summary>The advance gate's state on a frame whose dialog waits (<c>docs/events/capture-mode.md</c>).</summary>
    public enum CaptureGateState : byte
    {
        /// <summary>Something on screen has not settled.</summary>
        Closed,

        /// <summary>Everything has settled (latched until the prompt goes).</summary>
        Open,

        /// <summary>A query is open and no answer is left: the capture waits for <c>/capture choose N</c>.</summary>
        Waiting,
    }

    /// <summary>
    /// What the gate decided on one frame: whether it was checked (the dialog was a prompt or a query), its state and what
    /// held it, whether it opened on this frame, whether the frame waits for an outside answer, and whether the next frame
    /// presses (and whether that press is forced by the timeout).
    /// </summary>
    public readonly record struct CaptureGateFrame(
        bool Checked,
        CaptureGateState State,
        IReadOnlyList<string> HeldBy,
        bool OpenedNow,
        bool Pause,
        bool PressNext,
        bool ForcedNext);

    /// <summary>
    /// The advance gate (cutscene capture spec, "The advance gate"): checked on every frame whose event dialog is a prompt or
    /// a query. It opens on the first frame nothing on screen holds it, stays open for that prompt, and the capture presses
    /// <see cref="CaptureSettings.HoldFrames"/> frames later (gated mode); <c>hold N</c> presses N frames after the prompt
    /// appears and <c>manual</c> never presses, the gate still computed. A gate closed for <see cref="TimeoutFrames"/>
    /// presses anyway, forced. A query with no answer left waits, and those frames count neither toward the hold nor the
    /// timeout.
    /// <para>
    /// The settle rules for one thing on screen are the static helpers (<see cref="IsLoopSettled"/>,
    /// <see cref="IsEffectSettled"/>); the timeline turns what it sees into the list of holds this class takes.
    /// </para>
    /// </summary>
    public sealed class CaptureGate
    {
        /// <summary>How long a gate may stay closed before the capture presses anyway: 30 s at 30 fps (spec "Timeout").</summary>
        public const int TimeoutFrames = 900;

        /// <summary>
        /// The least time, in 60 Hz ticks, a looping motion or a running effect holds the gate (2 s): a loop settles at its
        /// first loop end at or after max(one cycle, this), an effect or scheduler after running this long.
        /// </summary>
        public const int SettleTicks = 120;

        private bool _active;
        private CaptureDialogState _dialog;
        private int? _message;
        private int _promptFrames;
        private int _closedFrames;
        private int _openAt = -1;
        private bool _pressPlanned;

        /// <summary>
        /// Whether a looping motion has settled: its last completed loop ended at least max(one cycle,
        /// <see cref="SettleTicks"/>) into the motion (<paramref name="lastLoopEndTicks"/>, 0 when none has).
        /// </summary>
        public static bool IsLoopSettled(int cycleTicks, int lastLoopEndTicks) =>
            lastLoopEndTicks > 0 && lastLoopEndTicks >= Math.Max(cycleTicks, SettleTicks);

        /// <summary>Whether a scheduler or effect started during the event has settled: ended, or running for 2 s.</summary>
        public static bool IsEffectSettled(bool ended, double ageTicks) => ended || ageTicks >= SettleTicks;

        /// <summary>
        /// Takes one frame: the dialog after the frame's update, its message, what holds the gate (empty: everything has
        /// settled), the advance settings, and whether a query answer is queued.
        /// </summary>
        public CaptureGateFrame Update(CaptureDialogState dialog, int? message, IReadOnlyList<string> holds, CaptureAdvanceMode mode,
            int holdFrames, int modeHoldFrames, bool answerQueued)
        {
            ArgumentNullException.ThrowIfNull(holds);
            if (dialog is not (CaptureDialogState.Prompt or CaptureDialogState.Choice))
            {
                Reset();
                return new CaptureGateFrame(false, CaptureGateState.Closed, Array.Empty<string>(), false, false, false, false);
            }
            if (!_active || dialog != _dialog || message != _message)
            {
                Reset();
                _active = true;
                _dialog = dialog;
                _message = message;
            }
            else
            {
                _promptFrames++;
            }

            bool waiting = dialog == CaptureDialogState.Choice && !answerQueued;
            bool openedNow = false;
            if (_openAt < 0 && holds.Count == 0)
            {
                _openAt = _promptFrames;
                openedNow = true;
            }
            bool open = _openAt >= 0;
            if (!open && !waiting) _closedFrames++;

            bool press = false, forced = false;
            if (!waiting && !_pressPlanned)
            {
                int next = _promptFrames + 1;
                switch (mode)
                {
                    case CaptureAdvanceMode.Gated:
                        if (open) press = next >= _openAt + holdFrames;
                        else if (_closedFrames >= TimeoutFrames) press = forced = true;
                        break;
                    case CaptureAdvanceMode.Hold:
                        press = next >= modeHoldFrames;
                        break;
                }
                _pressPlanned = press;
            }

            var state = waiting ? CaptureGateState.Waiting : open ? CaptureGateState.Open : CaptureGateState.Closed;
            return new CaptureGateFrame(true, state, open ? Array.Empty<string>() : holds, openedNow, waiting, press, forced);
        }

        /// <summary>
        /// The press went out and the prompt is still there (a query being answered, or a press that did not take): the
        /// gate starts this prompt over, so it can press again.
        /// </summary>
        public void PressFinished()
        {
            var (dialog, message) = (_dialog, _message);
            bool active = _active;
            Reset();
            _active = active;
            _dialog = dialog;
            _message = message;
        }

        private void Reset()
        {
            _active = false;
            _promptFrames = 0;
            _closedFrames = 0;
            _openAt = -1;
            _pressPlanned = false;
        }
    }
}
