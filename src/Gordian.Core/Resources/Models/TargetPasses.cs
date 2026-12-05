// src/Gordian.Core/Resources/Models/TargetPasses.cs
using System;
using System.Collections.Generic;
using System.Linq;

namespace Gordian.Core.Resources.Models
{
    /// <summary>
    /// An action presentation's per-target passes (#773): what its <c>main</c> starts from inside its per-target block
    /// (ops 0x31 / 0x32, <see cref="Graphics.MotionRoutineDecoder.TargetSteps"/>) plays once for each target of the action,
    /// in the S2C 0x028's target order, each pass the block's length after the one before. The flattened cues carry that
    /// length (<see cref="RoutineSoundCue.TargetStepTicks"/>, <see cref="RoutineEffectCue.TargetStepTicks"/>) for the first
    /// target only; these add the other targets' passes.
    /// </summary>
    public static class TargetPasses
    {
        /// <summary>
        /// <paramref name="cues"/> with a copy of each cue that has a per-target step for every further target: pass k
        /// (<see cref="RoutineSoundCue.TargetIndex"/>) at its tick plus k steps; by tick, stable. <paramref name="cues"/>
        /// itself for one target or when no cue has a step.
        /// </summary>
        public static IReadOnlyList<RoutineSoundCue> Of(IReadOnlyList<RoutineSoundCue> cues, int targets)
        {
            ArgumentNullException.ThrowIfNull(cues);
            if (targets <= 1 || !cues.Any(c => c.TargetStepTicks > 0)) return cues;
            var all = new List<RoutineSoundCue>(cues);
            foreach (var cue in cues)
            {
                if (cue.TargetStepTicks <= 0) continue;
                for (int k = 1; k < targets; k++) all.Add(cue with { Tick = cue.Tick + k * cue.TargetStepTicks, TargetIndex = k });
            }
            return all.OrderBy(c => c.Tick).ToArray();
        }

        /// <summary>As <see cref="Of(IReadOnlyList{RoutineSoundCue}, int)"/>, for the effects a routine starts.</summary>
        public static IReadOnlyList<RoutineEffectCue> Of(IReadOnlyList<RoutineEffectCue> cues, int targets)
        {
            ArgumentNullException.ThrowIfNull(cues);
            if (targets <= 1 || !cues.Any(c => c.TargetStepTicks > 0)) return cues;
            var all = new List<RoutineEffectCue>(cues);
            foreach (var cue in cues)
            {
                if (cue.TargetStepTicks <= 0) continue;
                for (int k = 1; k < targets; k++) all.Add(cue with { Tick = cue.Tick + k * cue.TargetStepTicks, TargetIndex = k });
            }
            return all.OrderBy(c => c.Tick).ToArray();
        }
    }
}
