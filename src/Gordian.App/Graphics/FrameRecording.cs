// src/Gordian.App/Graphics/FrameRecording.cs
using Gordian.Core.Diagnostics;
using NeoVeldrid;

namespace Gordian.App.Graphics
{
    /// <summary>
    /// Begins and ends a frame's command list so that a frame which throws while it records does not stop every later
    /// frame. NeoVeldrid refuses <c>Begin</c> on a list still recording ("CommandList must be in its initial state"), so
    /// one failed draw left its renderer unable to draw again: a rig camera's viewport (2026-12-02) failed one draw on its
    /// first world frame and stayed black until the app closed. The next <see cref="Begin"/> closes what the failed frame
    /// left open first.
    /// </summary>
    internal static class FrameRecording
    {
        /// <summary>
        /// Begins <paramref name="commands"/> for a frame. <paramref name="recording"/> is the list's own flag: true from here
        /// until <see cref="End"/>, so still true when the frame before threw. That frame's commands are valid up to the call
        /// that threw (NeoVeldrid checks a call before recording it), so they are ended and run rather than dropped: a list
        /// ended but never submitted keeps its command buffer for good. The wait keeps the GPU from still reading the
        /// buffers this frame writes again (the upload ring begins a frame that never submitted in the same slot).
        /// </summary>
        public static void Begin(GraphicsDevice gd, CommandList commands, ref bool recording)
        {
            if (recording)
            {
                recording = false;
                try
                {
                    commands.End();
                    gd.SubmitCommands(commands);
                    gd.WaitForIdle();
                }
                catch (NeoVeldridException ex)
                {
                    // End marks the list ended before anything that can throw, so Begin below is valid either way.
                    GordianLog.Warn(LogCategories.Graphics, $"Could not close the commands a failed frame left recording: {ex.Message}");
                }
            }
            commands.Begin();
            recording = true;
        }

        /// <summary>Ends <paramref name="commands"/> after a frame recorded to the end.</summary>
        public static void End(CommandList commands, ref bool recording)
        {
            commands.End();
            recording = false;
        }
    }
}
