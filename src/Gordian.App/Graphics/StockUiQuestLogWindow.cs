// src/Gordian.App/Graphics/StockUiQuestLogWindow.cs
using System;
using System.Numerics;
using Gordian.Core.Resources.Ui;
using Gordian.Engine.Ui;

namespace Gordian.App.Graphics
{
    /// <summary>
    /// Draws the client content of the Missions, Quests and Region Info windows (#488) over their DAT frames (see
    /// <see cref="StockUiQuestLog"/> and <see cref="StockUiConquest"/>):
    /// <list type="bullet">
    /// <item>The help bar: "Missions" or "Quests" and an empty line; "Region Info" and the region's name.</item>
    /// <item>The paging window (<c>miss00</c>, <c>quest01</c>; retail image-11): the page title after the DAT's left red
    /// arrow; "Current:" and "Completed:" at the window's left; each quest or mission behind a bullet on its 320 x 18 row, a
    /// completed mission one step in per level of its chapter, white, pink under the cursor; a note ("Not allowed under
    /// current allegiance.") where a bullet goes, an empty quest page's text at the window's left.</item>
    /// <item><c>quest00</c> (retail image-34): Current and Completed behind bullets, the "Records of Eminence" heading over its
    /// Current ("11/30") and Objective List, Vana'Bout greyed beside Plaudits, and the figures at the foot.</item>
    /// <item>The description page, the Key Items window's (<see cref="StockUiKeyItemWindow.DrawDescriptionPage"/>).</item>
    /// <item>The Conquest map's windows: the values under <c>conquer1</c>'s baked-in headings (Regional Control, Next tally
    /// in, Regional Influence as four bars), or <c>conq6sta</c>'s Balance of Power; Conquest Points are drawn by the HUD in
    /// the target window's place (<see cref="DrawConquestPoints"/>).</item>
    /// </list>
    /// The Missions and Quests places are the retail client's on local LandSandBoat (2026-12-20, 1920 x 1080, UI scale 1,
    /// #1486). PROVISIONAL: the Conquest windows' places and bars are our reading of the round 1 screenshots.
    /// </summary>
    public static class StockUiQuestLogWindow
    {
        private static readonly UiColor White = new(0x80, 0x80, 0x80, 0x80);
        private static readonly UiColor SelectedTint = new(0x80, 0x41, 0x64, 0x80);

        /// <summary>The influence bars: San d'Oria red, Bastok blue, Windurst green, the beastmen grey; the track dark.</summary>
        private static readonly UiColor[] BarColors =
        {
            new(0x70, 0x20, 0x20, 0x80), new(0x20, 0x38, 0x78, 0x80), new(0x30, 0x68, 0x28, 0x80), new(0x50, 0x50, 0x50, 0x80),
        };
        private static readonly UiColor TrackColor = new(0x10, 0x10, 0x18, 0x60);
        private const string SolidTexture = "gauge";

        /// <summary>
        /// The paging window (retail client on local LandSandBoat, 2026-12-20, UI scale 1, #1486): the title from (60, 10), the
        /// headings at x 24, the notes at x 42, an empty Quests page's text at x 20; in its row an entry's bullet 4 px in and
        /// its name 18 px in, a completed mission 12 px further per level.
        /// </summary>
        private const float TitleX = 60, TitleY = 10, HeadingX = 24, NoteX = 42, EmptyPageX = 20, BulletInset = 4, EntryTextInset = 18, LevelIndent = 12;

        /// <summary>How far (layout px) the tally's right end sits inside the window's right edge (image-55).</summary>
        private const float TallyRightPad = 8;

        /// <summary>The influence bars: 88 px wide, 4 px tall, under each side's name and share.</summary>
        private const float BarWidth = 88, BarHeight = 4, BarOffsetY = 15;

        public static void Draw(StockUiRenderer renderer, UiResourceLibrary library, UiFont font, StockUiLogFont? logFont, StockUiOpenMenu menu,
            StockUiPlacement placement, long timestamp, StockUiScreen screen)
        {
            float s = placement.Scale;
            if (screen.Width > 0 && screen.Height > 0)
            {
                StockUiHelpBar.DrawOnScreen(renderer, library, font, logFont, menu.QuestLogTitle, null, s, (uint)screen.Width, (uint)screen.Height);
            }
            switch (menu.QuestLogView)
            {
                case StockUiQuestLogView.RoeDetail:
                    DrawRoeDetail(renderer, library, font, logFont, menu, placement);
                    break;
                case StockUiQuestLogView.Description:
                    DrawDescription(renderer, library, font, logFont, menu, placement);
                    break;
                case StockUiQuestLogView.QuestKind:
                    DrawQuestKind(renderer, library, font, logFont, menu, placement);
                    break;
                case StockUiQuestLogView.Pages:
                    DrawPage(renderer, library, font, logFont, menu, placement, timestamp);
                    break;
            }
        }

        private static void Text(StockUiRenderer renderer, UiFont font, StockUiLogFont? logFont, string text, float x, float y, float s, UiColor color) =>
            StockUiTextBoxes.DrawLine(renderer, font, logFont, text, x, y, s, color);

        /// <summary>The Key Items window's small bullet, <paramref name="inset"/> px into a row and centred on its height.</summary>
        private static void Bullet(StockUiRenderer renderer, UiResourceLibrary library, float rowX, float rowY, float rowHeight, float s, float inset = BulletInset) =>
            StockUiKeyItemWindow.DrawSmallBullet(renderer, library, rowX + inset * s, rowY + (rowHeight - StockUiKeyItemWindow.SmallBulletSize) * 0.5f * s, s);

        /// <summary>A row's text, centred on its height.</summary>
        private static float RowTextY(UiFont font, StockUiLogFont? logFont, float rowY, float rowHeight, float s) =>
            rowY + Math.Max(0, (rowHeight - StockUiTextBoxes.LinePitch(font, logFont)) * 0.5f) * s;

        private static void DrawQuestKind(StockUiRenderer renderer, UiResourceLibrary library, UiFont font, StockUiLogFont? logFont, StockUiOpenMenu menu,
            StockUiPlacement placement)
        {
            float s = placement.Scale;
            foreach (var row in menu.Rows)
            {
                if (menu.Menu.FindButton(row.ButtonId) is not { } button) continue;
                float bx = placement.X + button.X * s, by = placement.Y + button.Y * s;
                Bullet(renderer, library, bx, by, button.Height, s, KindBulletInset);
                float ty = RowTextY(font, logFont, by, button.Height, s);
                var tint = row.ButtonId == menu.SelectedButtonId ? SelectedTint : White;
                Text(renderer, font, logFont, row.Text, bx + KindTextInset * s, ty, s, tint);
                if (row.Value is { Length: > 0 } value) Text(renderer, font, logFont, value, placement.X + KindValueX * s, ty, s, tint);
            }
            if (menu.Controller is { } menus) DrawRoeFigures(renderer, library, font, logFont, menus, placement);
        }

        /// <summary>The Records of Eminence lists' and detail page's places (retail client on local LandSandBoat, 2026-11-06, UI 1:1).</summary>
        private const float RoeTitleX = 60, RoeTitleY = 10, RoeArrowLeft = 9, RoeArrowRight = 343, RoeArrowY = 11, RoeNameInset = 18,
            RoeDetailBallX = 32, RoeDetailNameX = 51, RoeDetailNameY = 21, RoeDetailTextX = 40, RoeDetailTextY = 50,
            RoeDetailRightPad = 12, RoeFootX = 20, RoeRequiredY = 181, RoeRequiredValueX = 181, RoeRewardsY = 201, RoeRewardLineY = 221, RoeNotRepeatableRight = 354;

        /// <summary>
        /// A list row's gauge and count (retail client on local LandSandBoat, 2026-12-22, 1920 x 1080, UI scale 1, #1525): the
        /// shared gauge (<see cref="StockUiPartyWindow.DrawGauge"/>) from x 284 of the window, 19 px down its row; the count over
        /// its right end, ending 67 px from its left; and where Current's title has its own count.
        /// </summary>
        private const float RoeBarX = 284, RoeBarY = 19, RoeBarBodyX = 4, RoeBarCountRight = 67, RoeCountX = 187;

        /// <summary>How far (layout px) a row's gauge reaches below its 25 px row; the rows' clip moves down as much.</summary>
        internal const float RoeGaugeOverhang = 2;

        /// <summary>
        /// The gauge's fill: the bar's rows 1-6 squeezed into the progress's share of the width and added onto the body, graded
        /// from top to bottom. Measured at 7, 13 and 20 of 20 (as above): each channel's sum less the empty gauge's is the texel
        /// times these to within two levels. The menu DAT's <c>windowps</c> #97 is the same strip in much the same colours,
        /// graded the other way up.
        /// </summary>
        private static readonly UiColor RoeFillTop = new(0x62, 0x21, 0x21, 0x80), RoeFillBottom = new(0x62, 0x19, 0x19, 0x80);
        private static readonly UiSpritePart RoeFill = new()
        {
            TopLeft = new UiPoint(0, 0), TopRight = new UiPoint(64, 0), BottomLeft = new UiPoint(0, 6), BottomRight = new UiPoint(64, 6),
            SourceX = 0, SourceY = 1, SourceWidth = 64, SourceHeight = 6,
            ColorTopLeft = RoeFillTop, ColorTopRight = RoeFillTop, ColorBottomLeft = RoeFillBottom, ColorBottomRight = RoeFillBottom,
            TextureName = "menu    gauge", TextureAttributes = (uint)UiBlendMode.Add << 8,
        };

        /// <summary>
        /// The title arrows of the Records of Eminence lists Left / Right does nothing on (Objective List, Current): drawn at
        /// about 0x47 of 0x80 over the window (the retail client on local LandSandBoat, 2026-12-20, #1516: the arrow's brightest
        /// red 207 on a category's list, 130 on these over a red of 33).
        /// </summary>
        private static readonly UiColor DimArrowTint = new(0x80, 0x80, 0x80, 0x47);

        /// <summary>
        /// A Records of Eminence list's or Unity window's title: between the DAT's red arrows on the RoE lists and the Unity
        /// rankings, further in and lower without them on Unity Info and Ranking Info (retail client, 2026-11-07; the heights
        /// 2026-12-20, #1486). The arrows are dim on Objective List and Current, where Left / Right steps nowhere (retail client,
        /// 2026-12-20, #1516). Current's count ("1/30") has its own column (2026-12-22, #1525).
        /// </summary>
        public static void DrawRoeTitle(StockUiRenderer renderer, UiResourceLibrary library, UiFont font, StockUiLogFont? logFont, StockUiOpenMenu menu, StockUiPlacement at)
        {
            float s = at.Scale;
            Text(renderer, font, logFont, menu.RoeListTitle, at.X + (menu.ListTitleArrows ? RoeTitleX : PlainTitleX) * s, at.Y + (menu.ListTitleArrows ? RoeTitleY : PlainTitleY) * s, s, White);
            if (menu.RoeListCount is { } count) Text(renderer, font, logFont, count, at.X + RoeCountX * s, at.Y + RoeTitleY * s, s, White);
            if (menu.ListTitleArrows && library.TryGetGroup("frames", out var frames) && frames.Images.Count > 26)
            {
                UiColor? tint = menu.ProgressionList is StockUiProgressionList.RoeCategories or StockUiProgressionList.RoeCurrent ? DimArrowTint : null;
                renderer.DrawImage(frames.Images[25], at.X + RoeArrowLeft * s, at.Y + RoeArrowY * s, s, tint);
                renderer.DrawImage(frames.Images[26], at.X + RoeArrowRight * s, at.Y + RoeArrowY * s, s, tint);
            }
        }

        /// <summary>
        /// An empty Records of Eminence list's text ("No objectives are available at this time."), in white on the first row's
        /// line, <see cref="StockUiRecordsOfEminence.EmptyTextX"/> px in, with no bullet (retail client, 2026-12-20, #1516).
        /// </summary>
        public static void DrawRoeEmpty(StockUiRenderer renderer, UiFont font, StockUiLogFont? logFont, string text, StockUiPlacement at)
        {
            float s = at.Scale;
            Text(renderer, font, logFont, text, at.X + StockUiRecordsOfEminence.EmptyTextX * s,
                RowTextY(font, logFont, at.Y + StockUiRecordsOfEminence.ListRowY * s, StockUiQuestLog.PickerRowHeight, s), s, White);
        }

        /// <summary>
        /// A Records of Eminence row: a category behind a bullet; an objective behind the goblet ball until it is finished or
        /// completed, its name in its state's colour (<see cref="StockUiRecordsOfEminence.NameColor"/>), with a gauge and
        /// "progress/needed" over its right end.
        /// </summary>
        public static void DrawRoeRow(StockUiRenderer renderer, UiResourceLibrary library, UiFont font, StockUiLogFont? logFont, StockUiListRow row, bool selected, StockUiPlacement at, float y, float height)
        {
            float s = at.Scale, x = at.X + StockUiQuestLog.KindRowX * s;
            if (row.Marked) Ball(renderer, library, x, y + (height - StockUiKeyItemWindow.GobletBallSize) * 0.5f * s, s);
            else Bullet(renderer, library, x, y, height, s);
            var tint = selected ? SelectedTint : row.Color ?? White;
            Text(renderer, font, logFont, row.Text, x + RoeNameInset * s, RowTextY(font, logFont, y, height, s), s, tint);
            if (row.Value is not { } value) return;
            float bx = at.X + RoeBarX * s, by = y + RoeBarY * s;
            StockUiPartyWindow.DrawGauge(renderer, bx, by, StockUiPartyWindow.NoGaugeLayer, 0, s);
            var parts = value.Split('/');
            if (parts.Length == 2 && int.TryParse(parts[0], out int have) && int.TryParse(parts[1], out int need) && need > 0 && have > 0)
            {
                renderer.DrawPart(RoeFill, Matrix3x2.CreateScale(s * Math.Min(1f, have / (float)need), s) * Matrix3x2.CreateTranslation(bx + RoeBarBodyX * s, by));
            }
            float ts = s * StockUiPartyWindow.TextScale;
            renderer.DrawText(font, value, bx + RoeBarCountRight * s - font.MeasureWidth(value) * ts, by - 3 * s, ts, White);
        }

        /// <summary>The Unity windows' places (retail client on local LandSandBoat, 2026-11-07, UI 1:1).</summary>
        private const float PlainTitleX = 80, PlainTitleY = 15, UnityLabelX = 20, UnityLeaderValueX = 180, UnityValueX = 220, UnityChoiceBallX = 36, UnityChoiceBulletRowX = 41,
            UnityChoiceTextX = 62, UnityRankBulletRowX = 39, UnityRankX = 56, UnityRankNameX = 96, UnityRankPointsX = 290;

        /// <summary>
        /// A Unity window's row (retail client, 2026-11-07). Unity Info: the labels and their values, then Active and Inactive, the
        /// setting in effect behind the goblet ball and the other behind a bullet. A ranking: a bullet, the rank, the leader and "0pt".
        /// </summary>
        public static void DrawUnityRow(StockUiRenderer renderer, UiResourceLibrary library, UiFont font, StockUiLogFont? logFont, StockUiProgressionList list, StockUiListRow row, bool selected,
            StockUiPlacement at, float y, float height)
        {
            float s = at.Scale, ty = RowTextY(font, logFont, y, height, s);
            var tint = selected ? SelectedTint : White;
            if (list == StockUiProgressionList.UnityRankingList)
            {
                Bullet(renderer, library, at.X + UnityRankBulletRowX * s, y, height, s);
                if (row.Note is { } rank) Text(renderer, font, logFont, rank, at.X + UnityRankX * s, ty, s, tint);
                Text(renderer, font, logFont, row.Text, at.X + UnityRankNameX * s, ty, s, tint);
                if (row.Value is { } points) Text(renderer, font, logFont, points, at.X + UnityRankPointsX * s, ty, s, tint);
                return;
            }
            if (row.ButtonId >= StockUiProgression.UnityChatActiveRow)
            {
                if (row.Marked) Ball(renderer, library, at.X + UnityChoiceBallX * s, y + (height - StockUiKeyItemWindow.GobletBallSize) * 0.5f * s, s);
                else Bullet(renderer, library, at.X + UnityChoiceBulletRowX * s, y, height, s);
                Text(renderer, font, logFont, row.Text, at.X + UnityChoiceTextX * s, ty, s, tint);
                return;
            }
            Text(renderer, font, logFont, row.Text, at.X + UnityLabelX * s, ty, s, White);
            if (row.Value is { Length: > 0 } value)
                Text(renderer, font, logFont, value, at.X + (row.ButtonId == 1 ? UnityLeaderValueX : UnityValueX) * s, ty, s, White);
        }

        /// <summary>An objective's ball, the unread key items' (retail client, 2026-12-22, #1525).</summary>
        private static void Ball(StockUiRenderer renderer, UiResourceLibrary library, float x, float y, float s) =>
            StockUiKeyItemWindow.DrawGobletBall(renderer, library, x, y, s);

        /// <summary>An objective's detail page.</summary>
        private static void DrawRoeDetail(StockUiRenderer renderer, UiResourceLibrary library, UiFont font, StockUiLogFont? logFont, StockUiOpenMenu menu, StockUiPlacement at)
        {
            if (menu.RoeDetail is not { } d) return;
            float s = at.Scale;
            var frame = menu.Menu.Frame;
            var nameTint = d.NameColor ?? White;
            if (d.Marked) Ball(renderer, library, at.X + RoeDetailBallX * s, at.Y + (RoeDetailNameY + 2) * s, s);
            else Bullet(renderer, library, at.X + RoeDetailBallX * s, at.Y + RoeDetailNameY * s, StockUiQuestLog.PickerRowHeight, s);
            Text(renderer, font, logFont, d.Objective.Name, at.X + RoeDetailNameX * s, at.Y + RoeDetailNameY * s, s, nameTint);
            string body = d.LimitedTime && !d.Objective.Description.StartsWith('[') ? StockUiRecordsOfEminence.LimitedTimeLabel + "\n" + d.Objective.Description : d.Objective.Description;
            StockUiTextBoxes.DrawWrapped(renderer, font, logFont, body, at.X + RoeDetailTextX * s, at.Y + RoeDetailTextY * s,
                frame.Width - RoeDetailTextX - RoeDetailRightPad, RoeRequiredY - RoeDetailTextY, s, White, keepBlankLines: true);
            string progress = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{d.Progress}/{d.Objective.Required}");
            Text(renderer, font, logFont, StockUiRecordsOfEminence.NumberRequiredLabel, at.X + RoeFootX * s, at.Y + RoeRequiredY * s, s, White);
            Text(renderer, font, logFont, progress, at.X + RoeRequiredValueX * s, at.Y + RoeRequiredY * s, s, d.Done ? StockUiProgression.AtMost : White);
            string rewards = menu.Controller?.MenuStringText?.Invoke(StockUiRecordsOfEminence.RewardsText) is { Length: > 0 } label ? label : "Rewards:";
            Text(renderer, font, logFont, rewards, at.X + RoeFootX * s, at.Y + RoeRewardsY * s, s, White);
            if (!d.Objective.Repeatable)
            {
                string once = StockUiRecordsOfEminence.NotRepeatableLabel;
                Text(renderer, font, logFont, once, at.X + RoeNotRepeatableRight * s - StockUiTextBoxes.MeasureLine(font, logFont, once) * s, at.Y + RoeRewardsY * s, s, SelectedTint);
            }
            Text(renderer, font, logFont, StockUiRecordsOfEminence.RewardLine(d.Objective, menu.Controller?.MenuStringText), at.X + RoeFootX * s, at.Y + RoeRewardLineY * s, s, White);
        }

        /// <summary>
        /// Where <c>quest00</c>'s content stands (retail client on local LandSandBoat, 2026-12-20, UI scale 1, #1486): a row's
        /// bullet and text in from its left, the heading, the row figure, the left and right figure columns.
        /// </summary>
        private const float KindBulletInset = 3, KindTextInset = 15, KindHeadingX = 20, KindValueX = 180, KindLeftLabelX = 20, KindLeftValueRight = 160, KindRightLabelX = 168, KindRightValueRight = 350;

        /// <summary><c>quest00</c>'s heading, Vana'Bout row and figures. The labels are the client's (ROM/165/77), with " :" after each.</summary>
        private static void DrawRoeFigures(StockUiRenderer renderer, UiResourceLibrary library, UiFont font, StockUiLogFont? logFont, StockUiMenuController menus, StockUiPlacement placement)
        {
            float s = placement.Scale;
            string T(int id, string fallback) => menus.MenuStringText?.Invoke(id) is { Length: > 0 } t ? t : fallback;
            float Y(float top) => RowTextY(font, logFont, placement.Y + top * s, StockUiQuestLog.PickerRowHeight, s);
            void Figure(string label, long value, float labelX, float valueRight, float y)
            {
                Text(renderer, font, logFont, label, placement.X + labelX * s, y, s, White);
                string number = value.ToString(System.Globalization.CultureInfo.InvariantCulture);
                Text(renderer, font, logFont, number, placement.X + valueRight * s - StockUiTextBoxes.MeasureLine(font, logFont, number) * s, y, s, White);
            }
            Text(renderer, font, logFont, T(StockUiRecordsOfEminence.TitleText, StockUiRecordsOfEminence.Title), placement.X + KindHeadingX * s,
                Y(StockUiQuestLog.KindHeadingY), s, White);
            float vanaBout = placement.Y + StockUiQuestLog.KindVanaBoutY * s, bulletX = placement.X + StockUiQuestLog.KindRowX * s;
            Bullet(renderer, library, bulletX, vanaBout, StockUiQuestLog.PickerRowHeight, s, KindBulletInset);
            Text(renderer, font, logFont, StockUiRecordsOfEminence.VanaBoutTitle, bulletX + KindTextInset * s, Y(StockUiQuestLog.KindVanaBoutY), s, StockUiProgression.Greyed);
            var totals = menus.RoeTotals?.Invoke() ?? default;
            Figure(T(StockUiRecordsOfEminence.PlauditsLabel, "Plaudits") + " :", totals.Plaudits, KindValueX, KindRightValueRight, Y(StockUiQuestLog.KindVanaBoutY));
            float first = Y(StockUiQuestLog.KindFiguresY), second = Y(StockUiQuestLog.KindFiguresY + StockUiQuestLog.KindFiguresPitch);
            Figure(T(StockUiRecordsOfEminence.SparksLabel, "Sparks") + " :", totals.Sparks, KindLeftLabelX, KindLeftValueRight, first);
            Figure(T(StockUiRecordsOfEminence.AccoladesLabel, "Unity Accolades") + " :", totals.Accolades, KindRightLabelX, KindRightValueRight, first);
            Figure(T(StockUiRecordsOfEminence.DeedsLabel, "Deeds") + " :", totals.Deeds, KindLeftLabelX, KindLeftValueRight, second);
            Figure(T(StockUiRecordsOfEminence.CompletedText, "Number Completed") + " :", totals.Completed, KindRightLabelX, KindRightValueRight, second);
        }

        private static void DrawPage(StockUiRenderer renderer, UiResourceLibrary library, UiFont font, StockUiLogFont? logFont, StockUiOpenMenu menu,
            StockUiPlacement placement, long timestamp)
        {
            float s = placement.Scale;
            var definition = menu.Menu;
            var frame = definition.Frame;
            if (menu.QuestLogHeading is { Length: > 0 } title)
            {
                Text(renderer, font, logFont, title, placement.X + TitleX * s, placement.Y + TitleY * s, s, White);
            }
            if (definition.FindButton(1) is not { } firstRow) return;
            float pitch = definition.FindButton(2) is { } second ? second.Y - firstRow.Y : firstRow.Height;
            float first = StockUiMenuWindow.ScrolledFirstRow(menu, timestamp);
            float areaY = placement.Y + firstRow.Y * s;
            renderer.SetClip(placement.X, areaY, frame.Width * s, menu.VisibleRows * pitch * s);
            int selected = menu.EntryIndex(menu.SelectedButtonId);
            var lines = menu.QuestLogLines;
            int from = Math.Max(0, (int)Math.Floor(first) - 1), to = Math.Min(lines.Count - 1, (int)Math.Ceiling(first) + menu.VisibleRows);
            float bx = placement.X + firstRow.X * s;
            for (int i = from; i <= to; i++)
            {
                var line = lines[i];
                float by = placement.Y + (firstRow.Y + (i - first) * pitch) * s;
                var tint = i == selected ? SelectedTint : White;
                switch (line.Kind)
                {
                    case StockUiQuestLogLineKind.Heading:
                        Text(renderer, font, logFont, line.Text, placement.X + HeadingX * s, by, s, White);
                        break;
                    case StockUiQuestLogLineKind.Note:
                        Text(renderer, font, logFont, line.Text, placement.X + NoteX * s, by, s, tint);
                        break;
                    case StockUiQuestLogLineKind.EmptyPage:
                        Text(renderer, font, logFont, line.Text, placement.X + EmptyPageX * s, by, s, White);
                        break;
                    default:
                        float ex = bx + (line.Row is { Status: StockUiQuestLogStatus.Completed } row ? row.Entry.Depth * LevelIndent * s : 0);
                        Bullet(renderer, library, ex, by, firstRow.Height, s);
                        Text(renderer, font, logFont, line.Text, ex + EntryTextInset * s, by, s, tint);
                        break;
                }
            }
            renderer.ClearClip();
            if (menu.CanScroll) StockUiMenuWindow.DrawScrollbar(renderer, library, placement, frame, first, lines.Count, menu.VisibleRows);
        }

        private static void DrawDescription(StockUiRenderer renderer, UiResourceLibrary library, UiFont font, StockUiLogFont? logFont, StockUiOpenMenu menu,
            StockUiPlacement placement)
        {
            if (menu.QuestLogShown is { } shown)
                StockUiKeyItemWindow.DrawDescriptionPage(renderer, library, font, logFont, menu.Menu.Frame, shown.Entry.Name, shown.Entry.Description, placement);
        }

        /// <summary>
        /// The conquest map's page (#488): the help bar ("Conquest" and the region's control text, retail image-49), and the
        /// window for the region under the map's cursor, <c>conquer1</c>, or <c>conq6sta</c>'s Balance of Power between
        /// regions and on a city (image-51), at its DAT place top right. The region window moves to the top left while the
        /// cursor is in the screen's right half (round 3: image-57, image-61, image-64, image-67, image-68, image-71 and
        /// image-73 show it there, the others on the right); the Balance of Power was seen on the right only.
        /// </summary>
        public static void DrawConquestPage(StockUiRenderer renderer, UiResourceLibrary library, UiFont font, StockUiLogFont? logFont, StockUiOpenMenu menu,
            StockUiPlacement placement, StockUiScreen screen)
        {
            if (menu.ConquestView is not { } view) return;
            float s = placement.Scale;
            if (screen.Width > 0 && screen.Height > 0)
            {
                StockUiHelpBar.DrawOnScreen(renderer, library, font, logFont, menu.QuestLogTitle, view.InConquestRegion ? view.Control : null, s,
                    (uint)screen.Width, (uint)screen.Height);
            }
            if (!library.TryGetMenu(view.InConquestRegion ? StockUiConquest.ControlWindow : StockUiConquest.BalanceWindow, out var window)) return;
            var frame = window.Frame;
            var at = placement with
            {
                X = placement.X + (frame.X - menu.Menu.Frame.X) * s,
                Y = placement.Y + (frame.Y - menu.Menu.Frame.Y) * s,
            };
            if (view.InConquestRegion && screen.Width > 0 && screen.Height > 0)
            {
                var (mx, _, mw, _) = StockUiMapWindow.Placement(menu, (int)StockUiConquest.MapSize, (int)StockUiConquest.MapSize, (uint)screen.Width, (uint)screen.Height);
                if (mx + menu.MapCursorX * mw > screen.Width * 0.5f) at = at with { X = screen.Width - at.X - frame.Width * s };
            }
            renderer.DrawMenu(window, at, includeButtons: false, opaqueBody: true);
            DrawConquest(renderer, font, logFont, frame, view, at);
        }

        private static void DrawConquest(StockUiRenderer renderer, UiFont font, StockUiLogFont? logFont, UiMenuFrame frame,
            StockUiConquestView view, StockUiPlacement placement)
        {
            float s = placement.Scale;
            // The frames are 112 px wide: the values are drawn smaller than the log font so a nation's name and share fit.
            float ts = s * StockUiConquest.ValueScale;
            float x = placement.X + StockUiConquest.ValueX * s;
            float width = (frame.Width - StockUiConquest.ValueX - 4) / StockUiConquest.ValueScale;
            if (view.InConquestRegion)
            {
                // The owner in a word and the tally right-aligned under their headings (retail image-55); the help bar has
                // the control sentence.
                StockUiTextBoxes.DrawWrapped(renderer, font, logFont, view.Owner, x, placement.Y + StockUiConquest.ControlY * s,
                    width, (StockUiConquest.TallyY - StockUiConquest.ControlY - 12) / StockUiConquest.ValueScale, ts, White);
                string tally = StockUiConquest.TallyText(view.NextTally);
                float tallyX = logFont != null ? placement.X + (frame.Width - TallyRightPad) * s - logFont.MeasureWidth(tally) * ts : x;
                Text(renderer, font, logFont, tally, tallyX, placement.Y + StockUiConquest.TallyY * s, ts, White);
                // Only the character's own region has shares (S2C 0x05E); retail writes the others' levels as words.
                for (int i = 0; view.HasInfluence && i < view.Influence.Count; i++)
                {
                    var bar = view.Influence[i];
                    float y = placement.Y + (StockUiConquest.InfluenceY + i * StockUiConquest.InfluencePitch) * s;
                    Text(renderer, font, logFont, $"{bar.Side} {bar.Percent}%", x, y, ts, White);
                    float barY = y + BarOffsetY * s;
                    renderer.DrawTextureRect(SolidTexture, 1, 1, 1, 1, x, barY, BarWidth * s, BarHeight * s, TrackColor);
                    float fill = Math.Clamp(bar.Percent, 0, 100) / 100f * BarWidth;
                    renderer.DrawTextureRect(SolidTexture, 1, 1, 1, 1, x, barY, fill * s, BarHeight * s, BarColors[i % BarColors.Length]);
                }
            }
            else
            {
                for (int i = 0; i < view.Balance.Count; i++)
                {
                    Text(renderer, font, logFont, view.Balance[i], x, placement.Y + (StockUiConquest.BalanceY + i * StockUiConquest.BalancePitch) * s, ts, White);
                }
            }
        }

        /// <summary>
        /// <c>conq3pts</c>'s Conquest Points in the target window's place (round 1 of #488: retail's region maps put their own
        /// box there): right- and bottom-aligned with <paramref name="target"/>'s frame (<paramref name="targetWidth"/> x
        /// <paramref name="targetHeight"/> layout px).
        /// </summary>
        public static void DrawConquestPoints(StockUiRenderer renderer, UiResourceLibrary library, UiFont font, StockUiLogFont? logFont, StockUiConquestView view,
            StockUiPlacement target, float targetWidth, float targetHeight)
        {
            if (!library.TryGetMenu(StockUiConquest.PointsWindow, out var points)) return;
            float s = target.Scale;
            var frame = points.Frame;
            var at = target with { X = target.X + (targetWidth - frame.Width) * s, Y = target.Y + (targetHeight - frame.Height) * s };
            renderer.DrawMenu(points, at, includeButtons: false, opaqueBody: true);
            Text(renderer, font, logFont, view.ConquestPoints.ToString("N0", System.Globalization.CultureInfo.InvariantCulture),
                at.X + StockUiConquest.ValueX * s, at.Y + StockUiConquest.PointsY * s, s * StockUiConquest.ValueScale, White);
        }
    }
}
