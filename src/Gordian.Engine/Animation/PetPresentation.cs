// src/Gordian.Engine/Animation/PetPresentation.cs
using System;
using System.Diagnostics;
using Gordian.Core.Animation;
using Gordian.Core.Diagnostics;
using Gordian.Core.Network.Packets;
using Gordian.Core.World;

namespace Gordian.Engine.Animation
{
    /// <summary>
    /// What a spell presentation that a pet's or Trust's appearance (<c>spop</c>) or departure (<c>sdep</c>) plays with op
    /// 0x19 does to the pet itself (#889), beside the effects and sounds the trackers play from that routine: its colour
    /// commands go on the pet's colour track, as the level change effects' do (<see cref="LevelChangeEffectController"/>),
    /// and its clips play on the pet's body. Each avatar's presentation hides it at tick 0 (0x29 to alpha 0) and brings it
    /// in white (Carbuncle, file 3400: <c>FFFFFF80</c> at tick 54; Garuda, 3405: <c>FFFFFF7F</c> over ticks 30-90) while
    /// its clips <c>pp00</c> / <c>pp10</c>, stored in the presentation file on the avatar's own skeleton, leap it out of the
    /// pillar or bring it down from above. A departure (Carbuncle 608, file 3408) rises with <c>gh00</c> / <c>gh10</c> and
    /// fades to alpha 0. A Trust's (921 / 922, files 3721 / 3722) only fade it in and out: they have no clip.
    /// Read from the retail DATs (2026-12-07); retail recordings of the summons and of Release on LandSandBoat in the issue.
    /// </summary>
    public static class PetPresentation
    {
        /// <summary>
        /// Plays <paramref name="presentation"/>'s colour commands on <paramref name="pet"/> from
        /// <paramref name="startSeconds"/> (<see cref="ActorColorTrack.Now"/>) and queues its clips on its body.
        /// </summary>
        public static void Start(WorldEntity pet, ActionAsset presentation, double startSeconds)
        {
            ArgumentNullException.ThrowIfNull(pet);
            ArgumentNullException.ThrowIfNull(presentation);
            bool colour = presentation.Effects is { } effects && effects.TryGetRoutine(ActionAsset.MainRoutine, out var main)
                && pet.ActorColor.Schedule(main, startSeconds, name => effects.TryGetRoutine(name, out var linked) ? linked : null);
            if (presentation.Motion != null)
            {
                pet.Animation.EnqueueAction(new ActionRequest
                {
                    ActorId = pet.ServerId,
                    Category = ActionCategory.MagicFinish,
                    Motion = ActionMotion.None,
                    Asset = presentation,
                    TargetId = pet.ServerId,
                    IsPetPresentation = true,
                    ReceivedTimestamp = Stopwatch.GetTimestamp(),
                });
            }
            GordianLog.Debug(LogCategories.Anim, $"Pet presentation {presentation} on {pet.ServerId:X8}: colour {(colour ? "scheduled" : "none")}, body {(presentation.Motion != null ? "queued" : "none")}.");
        }
    }
}
