// src/Gordian.Engine/Ui/StockUiRecordsOfEminence.cs
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Gordian.Core.Resources.Tables;
using Gordian.Core.Resources.Ui;

namespace Gordian.Engine.Ui
{
    /// <summary>One objective S2C 0x111 lists: its slot (0-29 taken, 63 LandSandBoat's time-limited one), id and progress.</summary>
    public readonly record struct StockUiRoeSlot(int Slot, int ObjectiveId, int Progress);

    /// <summary>The Records of Eminence log as the server left it: the objectives taken (S2C 0x111) and the completed bits (S2C 0x112).</summary>
    public sealed record StockUiRoeState(IReadOnlyList<StockUiRoeSlot> Slots, Func<int, bool> Completed)
    {
        /// <summary>Whether a zone has been visited (S2C 0x008); null when not known, and every zone counts.</summary>
        public Func<int, bool>? ZoneVisited { get; init; }

        /// <summary>The character's Unity leader (S2C 0x061 <c>unity_info</c>, 1-11, 0 none).</summary>
        public int UnityLeader { get; init; }

        /// <summary>The rotation of the Unity (Shared) and Unity (leader) objectives (S2C 0x110); -1 before the first, and any counts.</summary>
        public int UnitySharedRotation { get; init; } = -1;

        /// <inheritdoc cref="UnitySharedRotation"/>
        public int UnityLeaderRotation { get; init; } = -1;

        public StockUiRoeSlot? SlotOf(int objectiveId)
        {
            foreach (var s in Slots)
            {
                if (s.ObjectiveId == objectiveId) return s;
            }
            return null;
        }
    }

    /// <summary>
    /// What an objective's detail page shows: the objective, its progress, and whether it is taken, done for good, the
    /// time-limited record (LandSandBoat's slot 63, which cannot be removed), or was ever completed (S2C 0x112).
    /// </summary>
    public sealed record StockUiRoeDetail(RoeObjective Objective, int Progress, bool Taken, bool Done, bool LimitedTime, bool EverCompleted = false)
    {
        /// <summary>Whether the ball stands before the name, else the small bullet (<see cref="StockUiRecordsOfEminence.HasBall"/>).</summary>
        public bool Marked => StockUiRecordsOfEminence.HasBall(EverCompleted || Done, Finished);

        /// <summary>Taken and at its number, the reward still to come (#1525).</summary>
        public bool Finished => Taken && StockUiRecordsOfEminence.IsFinished(Progress, Objective.Required);

        /// <summary>The name's colour, or null for white.</summary>
        public UiColor? NameColor => StockUiRecordsOfEminence.NameColor(Taken, Finished, Done, LimitedTime);
    }

    /// <summary>The figures of the Quests window's foot (image-34): objectives taken, S2C 0x110's sparks, deeds and plaudits, Unity accolades, S2C 0x112's count.</summary>
    public readonly record struct StockUiRoeTotals(int Active, long Sparks, long Accolades, int Deeds, int Plaudits, int Completed);

    /// <summary>
    /// The Records of Eminence windows (#493), from the client's objective and category tables
    /// (<see cref="RecordsOfEminenceTables"/>), the short strings (ROM/165/77 108-135: 108 "Records of Eminence", 109 "Current",
    /// 110 "Objective List", 111 "Set objective?", 112 "This objective cannot be undertaken again.", 114 "No current objectives.",
    /// 135 "No objectives are available at this time.",
    /// 115 "Remove objective?", 116 "Your progress will be reset if you cancel this objective. Are you sure?", 129 / 130 "Number
    /// Required" / "Number Completed", 131 "Rewards:", 123 / 124 / 121 " Spa." / " EXP" / "Unity Accolades", 520 "Vana・Bout")
    /// and XiPackets (C2S 0x10C / 0x10D carry the objective id; C2S 0x117 is sent as Current and Objective List open):
    /// <list type="bullet">
    /// <item>Main menu Quests (<c>quest00</c>; retail image-34) shows, under Current and Completed, the heading "Records of
    /// Eminence" over its Current ("11/30" objectives taken) and Objective List, then Vana'Bout, greyed (it is not active in
    /// retail, no packet for it is known), and the Plaudits, Sparks, Unity Accolades, Deeds and Number Completed figures.</item>
    /// <item>The lists, as the retail client draws them on local LandSandBoat (2026-11-06; Retail Captures, <c>RoE_*</c>; the
    /// progress is LSB's): <c>quest00</c>'s frame, a title between red arrows ("Current" and "2/30", "Objective List", the category's
    /// name), eight rows of 25 px. Objective List walks the category tree; Left / Right steps to the category beside it. A
    /// category has a small bullet; an objective a yellow ball with a green goblet, its name and a gauge with "progress/needed"
    /// over its right end, mint when taken, blue for the time-limited record; one taken and finished a small bullet and a pale yellow name, one completed a small
    /// bullet and a grey name, both with a full pink gauge.</item>
    /// <item>Confirm on an objective opens its detail page in the same frame (the name, the text, "Number Required :", "Rewards:",
    /// "(Not Repeatable)"), with the question under it when there is one: 111 "Set objective?", the cursor on Yes, then C2S
    /// 0x10C; 115 "Remove objective?", the cursor on No, then C2S 0x10D; on a finished one, the time-limited record too, 117
    /// "Receive rewards?", the cursor on Yes, then C2S 0x10E. A completed objective, a taken one opened from a category, and the time-limited record until it is
    /// finished ask nothing. Answering No leaves the page up.</item>
    /// <item>Current lists the time-limited record, then S2C 0x111's other objectives in slot order.</item>
    /// <item>The server sends no list of what is on offer (S2C 0x112 carries only the completed bits): as retail must, the
    /// client decides from the category table's conditions (<see cref="RoeCondition"/>). A child shows when its own conditions
    /// all hold, a category too when nothing under it shows yet: with no objective done, the Objective List has Tutorial and
    /// Other, and Other, opened, writes 135 "No objectives are available at this time." on its first row's line, 20 px in, with no
    /// cursor; a subcategory the same (Combat (Region) &gt; Combat (Original Areas 1) with none of its zones visited; the retail
    /// client on local LandSandBoat, 2026-12-20, #1516).</item>
    /// <item>PROVISIONAL: 116, the warning on removing, is added when the objective has progress (seen only at 0, where it does
    /// not show), and the page closing after Yes (Yes was not pressed).</item>
    /// </list>
    /// </summary>
    public static class StockUiRecordsOfEminence
    {
        public const string ListMenu = "quest00";

        /// <summary>ROM/165/77 ids.</summary>
        public const int TitleText = 108, CurrentText = 109, ObjectiveListText = 110, SetPromptText = 111, NotAgainText = 112,
            NoCurrentText = 114, NoObjectivesText = 135, RemovePromptText = 115, ClaimPromptText = 117, RemoveWarningText = 116, RequiredText = 129, CompletedText = 130,
            RewardsText = 131, SparksText = 123, ExpText = 124, AccoladesText = 121, HelpTitleText = 133, VanaBoutText = 520;

        public const string Title = "Records of Eminence", VanaBoutTitle = "Vana'Bout";

        /// <summary>What an empty category's list writes (ROM/165/77 135).</summary>
        public const string NoObjectives = "No objectives are available at this time.";

        /// <summary>Where an empty category's list writes <see cref="NoObjectives"/>: 20 px in, on the first row's line (retail client, 2026-12-20).</summary>
        public const int EmptyTextX = 20;

        /// <summary>The help bar's title over the RoE windows: ROM/165/77 133 "RoE" (the full name does not fit the title box).</summary>
        public const string HelpTitle = "RoE";

        /// <summary><c>quest00</c>'s Records of Eminence rows.</summary>
        public const int CurrentButton = 3, ObjectiveListButton = 4;

        /// <summary>The most objectives taken at once (LandSandBoat; retail image-34's "11/30").</summary>
        public const int ActiveLimit = 30;

        /// <summary>ROM/165/77 ids of the Quests window's foot.</summary>
        public const int SparksLabel = 120, AccoladesLabel = 121, DeedsLabel = 122, PlauditsLabel = 521;

        /// <summary>Current's figure: the objectives taken of the most, the time-limited record among them (retail client: "2/30" with one of each).</summary>
        public static int ActiveCount(StockUiRoeState? state) => state?.Slots.Count ?? 0;

        /// <summary><see cref="ActiveCount"/> of the most, as the Quests window and Current's title show it ("2/30").</summary>
        public static string CountText(StockUiRoeState? state) => string.Create(CultureInfo.InvariantCulture, $"{ActiveCount(state)}/{ActiveLimit}");

        /// <summary>The lists' eight rows in <c>quest00</c>'s frame (retail client, 2026-11-06).</summary>
        public const int ListRows = 8, ListRowY = 39, ListRowPitch = 25;

        /// <summary>Where the question stands: <c>comyn</c>, 2 px under the detail page's foot (retail client, 2026-11-06; the 2 px 2026-12-22, #1525).</summary>
        public const int PromptX = 130, PromptY = 298;

        /// <summary>The detail page's labels.</summary>
        public const string NumberRequiredLabel = "Number Required :", NotRepeatableLabel = "(Not Repeatable)", LimitedTimeLabel = "[Limited-time Challenge]";

        /// <summary>The rewards line ("300 Spa.  1500 EXP  300 Acc."; retail client, 2026-11-06).</summary>
        public static string RewardLine(RoeObjective objective, Func<int, string?>? text)
        {
            string T(int id, string fallback) => text?.Invoke(id) is { Length: > 0 } s ? s : fallback;
            var parts = new List<string>(3);
            string N(int value) => value.ToString(CultureInfo.InvariantCulture);
            if (objective.Sparks > 0) parts.Add(N(objective.Sparks) + T(SparksText, " Spa."));
            if (objective.Experience > 0) parts.Add(N(objective.Experience) + T(ExpText, " EXP"));
            if (objective.Accolades > 0) parts.Add(N(objective.Accolades) + " Acc.");
            return string.Join("  ", parts);
        }

        private static bool Holds(RoeCondition c, StockUiRoeState state) => c.Kind switch
        {
            RoeCondition.ObjectiveCompleted => state.Completed(c.Value),
            RoeCondition.ZoneVisited => state.ZoneVisited?.Invoke(c.Value) != false,
            RoeCondition.UnityLeader => state.UnityLeader == c.Value,
            RoeCondition.UnityRotation when c.Value >= RoeCondition.LeaderRotationBase =>
                state.UnityLeaderRotation < 0 || state.UnityLeaderRotation == c.Value - RoeCondition.LeaderRotationBase,
            RoeCondition.UnityRotation => state.UnitySharedRotation < 0 || state.UnitySharedRotation == c.Value,
            _ => true,
        };

        /// <summary>Whether <paramref name="child"/> of a category shows: its conditions hold.</summary>
        public static bool IsVisible(RoeChild child, StockUiRoeState? state)
        {
            if (state == null) return true;
            foreach (var c in child.Conditions)
            {
                if (!Holds(c, state)) return false;
            }
            return true;
        }

        /// <summary>
        /// A taken objective's name, half scale: mint, the time-limited record's blue, pale yellow once it is at its number with
        /// its reward still to come (the retail client on local LandSandBoat, 2026-12-22, #1525: (181, 255, 214), (182, 180, 255)
        /// and (255, 255, 186) on the window). Retail adds its text onto the window (#1118); without the window behind them they
        /// are about (160, 255, 162), (160, 160, 255) and (255, 255, 134).
        /// </summary>
        public static readonly UiColor TakenColor = new(0x5A, 0x80, 0x6B, 0x80), LimitedTimeColor = new(0x5B, 0x5A, 0x80, 0x80),
            FinishedColor = new(0x80, 0x80, 0x5D, 0x80);

        /// <summary>An objective's name colour in the lists and on its detail page; null for white (not taken).</summary>
        public static UiColor? NameColor(bool taken, bool finished, bool done, bool limitedTime) =>
            done ? StockUiProgression.Greyed : finished ? FinishedColor : limitedTime ? LimitedTimeColor : taken ? TakenColor : null;

        /// <summary>
        /// Whether an objective has the ball, not the small bullet: it was never completed, not even once for a repeatable one
        /// taken again or the time-limited record, and is not finished (retail client on local LandSandBoat, 2026-12-22, #1525).
        /// </summary>
        public static bool HasBall(bool everCompleted, bool finished) => !everCompleted && !finished;

        /// <summary>Whether a taken objective has reached the number it needs.</summary>
        public static bool IsFinished(int progress, int required) => required > 0 && progress >= required;

        /// <summary>
        /// The rows of a category's list and the record id each stands for: subcategories by name, whether or not anything under
        /// them shows yet, objectives by name with their progress when taken, greyed when completed and not repeatable. Unknown
        /// records are left out.
        /// </summary>
        public static (IReadOnlyList<StockUiListRow> Rows, IReadOnlyList<int> Keys) CategoryRows(RecordsOfEminenceTables tables, int categoryRecord,
            StockUiRoeState? state)
        {
            var rows = new List<StockUiListRow>();
            var keys = new List<int>();
            foreach (var child in tables.Category(categoryRecord)?.Children ?? (IEnumerable<RoeChild>)Array.Empty<RoeChild>())
            {
                if (!IsVisible(child, state)) continue;
                if (child.IsObjective)
                {
                    if (tables.Objective(child.ObjectiveId) is not { } o) continue;
                    rows.Add(ObjectiveRow(rows.Count + 1, o, state));
                    keys.Add(child.RecordId);
                }
                else if (tables.Category(child.RecordId) is { Name.Length: > 0 } c)
                {
                    rows.Add(new StockUiListRow(rows.Count + 1, c.Name, false));
                    keys.Add(child.RecordId);
                }
            }
            return (rows, keys);
        }

        /// <summary>An objective's row: its name and "progress/required" (full when completed), in its state's colour (<see cref="NameColor"/>), marked (the goblet ball) until it is finished or completed.</summary>
        public static StockUiListRow ObjectiveRow(int buttonId, RoeObjective objective, StockUiRoeState? state)
        {
            var slot = state?.SlotOf(objective.Id);
            bool completed = state?.Completed(objective.Id) == true;
            bool done = completed && !objective.Repeatable && slot == null;
            int progress = done ? objective.Required : slot?.Progress ?? 0;
            bool finished = slot != null && IsFinished(progress, objective.Required);
            return new StockUiListRow(buttonId, objective.Name, HasBall(completed, finished), NameColor(slot != null, finished, done, slot is { Slot: >= ActiveLimit }),
                string.Create(CultureInfo.InvariantCulture, $"{progress}/{objective.Required}"));
        }

        /// <summary>
        /// Current's rows and each one's record id: the time-limited record first, then the objectives taken in S2C 0x111's slot
        /// order (the retail client on local LandSandBoat, 2026-12-22, #1525).
        /// </summary>
        public static (IReadOnlyList<StockUiListRow> Rows, IReadOnlyList<int> Keys) CurrentRows(RecordsOfEminenceTables tables, StockUiRoeState? state)
        {
            var rows = new List<StockUiListRow>();
            var keys = new List<int>();
            if (state == null) return (rows, keys);
            foreach (var slot in state.Slots.OrderBy(slot => slot.Slot < ActiveLimit))
            {
                string name = tables.Objective(slot.ObjectiveId)?.Name ?? string.Create(CultureInfo.InvariantCulture, $"Objective {slot.ObjectiveId}");
                int required = tables.Objective(slot.ObjectiveId)?.Required ?? 1;
                bool finished = IsFinished(slot.Progress, required);
                rows.Add(new StockUiListRow(rows.Count + 1, name, HasBall(state.Completed(slot.ObjectiveId), finished), NameColor(taken: true, finished, done: false, slot.Slot >= ActiveLimit), Value: string.Create(CultureInfo.InvariantCulture, $"{slot.Progress}/{required}")));
                keys.Add(RecordsOfEminenceTables.FirstObjectiveRecord + slot.ObjectiveId);
            }
            return (rows, keys);
        }

    }
}
