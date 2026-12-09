// src/Gordian.App/Graphics/CaptureReadback.cs
using System;
using NeoVeldrid;

namespace Gordian.App.Graphics
{
    /// <summary>
    /// Reads the capture's frames back from the GPU without waiting for them (<c>docs/events/capture-mode.md</c>): each
    /// frame's back buffer is copied, before it is presented, into one of a ring of staging textures with a fence, and read
    /// <see cref="Slots"/> - 1 frames later, when the GPU has long finished the copy. Only a ring that comes round to a copy
    /// the GPU has still not finished waits. Call under the GPU lock on the render thread.
    /// </summary>
    internal sealed class CaptureReadback : IDisposable
    {
        /// <summary>Staging textures in the ring.</summary>
        public const int Slots = 3;

        private sealed class Slot
        {
            public Texture? Staging;
            public Fence? Fence;
            public CommandList? Commands;
            public bool Recording;
            public object? Token;
        }

        private readonly Slot[] _slots = new Slot[Slots];
        private int _next;

        public CaptureReadback()
        {
            for (int i = 0; i < Slots; i++) _slots[i] = new Slot();
        }

        /// <summary>
        /// A frame read back: <paramref name="token"/> (what <see cref="Copy"/> was given), its rows (each
        /// <paramref name="rowPitch"/> bytes apart, <paramref name="width"/> x <paramref name="height"/> 32-bit pixels) and
        /// whether its bytes are blue-green-red-alpha (else red-green-blue-alpha).
        /// </summary>
        public delegate void FrameRead(object token, ReadOnlySpan<byte> rows, int width, int height, int rowPitch, bool bgra);

        /// <summary>
        /// Copies <paramref name="source"/> (the back buffer, before present) into the next slot, tagged with
        /// <paramref name="token"/>. A slot still holding an unread frame is read first (<paramref name="read"/>).
        /// </summary>
        public void Copy(GraphicsDevice gd, Texture source, object token, FrameRead read)
        {
            var slot = _slots[_next];
            _next = (_next + 1) % Slots;
            if (slot.Token != null) ReadSlot(gd, slot, read, wait: true);
            if (slot.Staging is not { } staging || staging.Width != source.Width || staging.Height != source.Height || staging.Format != source.Format)
            {
                slot.Staging?.Dispose();
                slot.Staging = gd.ResourceFactory.CreateTexture(TextureDescription.Texture2D(
                    source.Width, source.Height, 1, 1, source.Format, TextureUsage.Staging));
            }
            slot.Fence ??= gd.ResourceFactory.CreateFence(signaled: false);
            slot.Commands ??= gd.ResourceFactory.CreateCommandList();
            gd.ResetFence(slot.Fence);
            FrameRecording.Begin(gd, slot.Commands, ref slot.Recording);
            slot.Commands.CopyTexture(source, slot.Staging);
            FrameRecording.End(slot.Commands, ref slot.Recording);
            gd.SubmitCommands(slot.Commands, slot.Fence);
            slot.Token = token;
        }

        /// <summary>Reads every slot whose copy the GPU has finished, oldest first.</summary>
        public void CollectReady(GraphicsDevice gd, FrameRead read)
        {
            for (int i = 0; i < Slots; i++)
            {
                var slot = _slots[(_next + i) % Slots];
                if (slot.Token != null && slot.Fence is { Signaled: true }) ReadSlot(gd, slot, read, wait: false);
            }
        }

        /// <summary>Reads every frame still in the ring, waiting for the GPU (the capture stopping).</summary>
        public void Drain(GraphicsDevice gd, FrameRead read)
        {
            for (int i = 0; i < Slots; i++)
            {
                var slot = _slots[(_next + i) % Slots];
                if (slot.Token != null) ReadSlot(gd, slot, read, wait: true);
            }
        }

        private static void ReadSlot(GraphicsDevice gd, Slot slot, FrameRead read, bool wait)
        {
            if (slot.Staging is not { } staging || slot.Fence is not { } fence || slot.Token is not { } token) return;
            if (!fence.Signaled)
            {
                if (!wait) return;
                gd.WaitForFence(fence);
            }
            slot.Token = null;
            var mapped = gd.Map(staging, MapMode.Read, 0);
            try
            {
                unsafe
                {
                    var rows = new ReadOnlySpan<byte>((void*)mapped.Data, (int)mapped.SizeInBytes);
                    read(token, rows, (int)staging.Width, (int)staging.Height, (int)mapped.RowPitch, IsBgra(staging.Format));
                }
            }
            finally
            {
                gd.Unmap(staging, 0);
            }
        }

        private static bool IsBgra(PixelFormat format) => format switch
        {
            PixelFormat.B8_G8_R8_A8_UNorm or PixelFormat.B8_G8_R8_A8_UNorm_SRgb => true,
            PixelFormat.R8_G8_B8_A8_UNorm or PixelFormat.R8_G8_B8_A8_UNorm_SRgb => false,
            _ => throw new NotSupportedException($"Unsupported frame format {format}."),
        };

        /// <summary>Call under the GPU lock.</summary>
        public void Dispose()
        {
            foreach (var slot in _slots)
            {
                slot.Staging?.Dispose();
                slot.Fence?.Dispose();
                slot.Commands?.Dispose();
                slot.Staging = null;
                slot.Fence = null;
                slot.Commands = null;
                slot.Token = null;
            }
        }
    }
}
