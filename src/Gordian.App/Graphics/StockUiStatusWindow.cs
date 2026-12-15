// src/Gordian.App/Graphics/StockUiStatusWindow.cs
using System;
using System.Collections.Generic;
using System.Globalization;
using Gordian.Core.Resources.Ui;
using Gordian.Engine.Ui;

namespace Gordian.App.Graphics
{
    /// <summary>
    /// Draws the Status window (#23, <see cref="StockUiStatus"/>) as the maintainer's retail capture
    /// (<c>Main_Menu_Page1.mp4</c>, 0:00-0:20, 2550 x 1434, UI 1:1) lays it out:
    /// <list type="bullet">
    /// <item>the stats side <c>statuswi</c> (the Equipment window's stats layout) and the level box <c>level</c> under it:
    /// "Level 99" and the EXP section ("EXP", "NEXT Level" and the comma-separated numbers right-aligned under them) blue and
    /// grey while experience is capped or limit points are earned, white otherwise (#1170), and the EXP gauge filled pink;</item>
    /// <item>the help bar without its title box: the list entry's help line ("View all job levels achieved so far."), and
    /// "Title: New Adventurer" while Profile is open;</item>
    /// <item>the pages in <c>fontshp</c> at 7/8: Job Levels (each job's name and level in two columns, the main job yellow, the
    /// support job light blue; no cursor), Combat / Magic Skills (two columns, the levels blue when capped), Craft Skills (one
    /// column: craft, rank and "(level)", round 1 capture image-2) and Profile (the nation's emblem and name, race, home
    /// point, rank, mastery rank and the mentor flag, the Gladiator rank and prestige after the baked labels, the Rank
    /// Points strip; round 1 capture image.png, 2026-10-25).</item>
    /// </list>
    /// </summary>
    public static class StockUiStatusWindow
    {
        private static readonly UiColor White = new(0x80, 0x80, 0x80, 0x80);

        /// <summary>
        /// "Level 99" while the capped-or-merit-mode bit is set: the stats side's main job blue (#1170, #1114: retail under Ashita
        /// on local LSB, 2026-12-13, level 50 under a cap of 50, peaks (66, 162, 214) for "Level 50" and (66, 168, 219) for
        /// "Lv50 Warrior"; the old tint, (76, 162, 208) against white text at 220, drew it brighter than the job line).
        /// </summary>
        private static readonly UiColor LevelTint = StockUiItemWindow.MainJobTint;

        /// <summary>"EXP", "NEXT Level" and their numbers (108, 105, 113).</summary>
        private static readonly UiColor GreyTint = new(0x3F, 0x3D, 0x42, 0x80);

        /// <summary>A capped skill's level (71-98, 147-170, 201-215: the capture shows every listed level in this blue).</summary>
        private static readonly UiColor CappedTint = new(0x2C, 0x58, 0x77, 0x80);

        /// <summary>The main job's row in Job Levels (210, 208, 136) and the support job's (134, 185, 216).</summary>
        private static readonly UiColor MainJobRowTint = new(0x7A, 0x79, 0x4F, 0x80), SubJobRowTint = new(0x4E, 0x6B, 0x7D, 0x80);

        /// <summary>
        /// The EXP gauge's pink: (255, 157, 157) on the bar's white fourth row (#734: retail under Ashita on LSB, 2026-12-06,
        /// EXP 25,999 of 56,000), the HP gauge's colour within two levels.
        /// </summary>
        private static readonly UiColor ExpGaugeColor = new(0x9C, 0x4E, 0x4E, 0x80);

        // The level box (112 x 88): text tops and the gauge, measured from the capture against the box's top-left; the gauge's
        // y from the retail capture of 2026-12-06 (#734: its body on screen rows 280-287, its knob from x 38).
        private const float LevelX = 9, LevelY = 6, LabelX = 16, ExpLabelY = 22, ExpValueY = 36, NextLabelY = 47, NextValueY = 57, ValueRight = 89;
        private const float GaugeX = 22, GaugeY = 72;

        // The pages: rows of 14 px from y 19 (joblevel's buttons), two columns at x 8 and 134; text 4 px in, levels right-aligned.
        private const float RowTop = 19, RowPitch = 14, LeftColumn = 8, RightColumn = 134, TextInset = 4, JobLevelRight = 101, SkillLevelRight = 114;
        // Craft Skills (round 1 capture image-2): the rank at x 112, the level in brackets ending at 238.
        private const float CraftRankX = 112, CraftLevelRight = 238;

        // Profile: value x after each baked label, and the label rows' centres (from the DAT frame image; the emblem, the
        // flag, the Gladiator rank and prestige from the round 1 capture image.png, the window at 1:1).
        private const float NationX = 69, RaceX = 52, HomePointX = 96, RankX = 60, MasteryX = 114, GladiatorX = 143, PrestigeX = 96;
        private const float NationRow = 26, RaceRow = 42, HomePointRow = 58, RankRow = 74, MasteryRow = 112, GladiatorRow = 150, PrestigeRow = 166;
        private const float RankGaugeX = 92, RankGaugeY = 86, EmblemX = 52, EmblemY = 18, EmblemSize = 15, FlagX = 214, FlagY = 104;

        /// <summary>
        /// The nations' emblems: <c>keytops3</c> #110 San d'Oria, #111 Bastok, #112 Windurst (the crests <c>scre</c>, <c>bcre</c>,
        /// <c>wcre</c> at full alpha; <c>pname</c> #27-29 draw the same crests at alpha 32 for the search list).
        /// </summary>
        private const string EmblemGroup = "keytops3";
        private const int FirstEmblemImage = 110;

        /// <summary>
        /// The mentor flags: <c>usgaiji</c> #16, #26, #36 are the bronze, silver and gold flags numbered 1 (the assist channel's
        /// flag with the mastery rank); the Profile draws the flag without its number.
        /// </summary>
        private const string FlagGroup = "usgaiji";
        private const int BronzeFlagImage = 16, FlagStride = 10;

        /// <summary>The stats side, the level box and the help bar, at their authored places (top left), while the Status window is up.</summary>
        public static void DrawPanels(StockUiRenderer renderer, UiResourceLibrary library, UiFont font, StockUiLogFont? logFont,
            StockUiMenuController menus, float scale, uint width, uint height, StockUiPlacement? party = null)
        {
            var info = menus.StatusInfo?.Invoke();
            var points = menus.StatusPoints?.Invoke();
            var open = menus.OpenMenus;
            // The Currencies, Job Points and Alter Ego Points lists (16,48) stand where the stats side and level box are (#487).
            var topList = StockUiStatusPagesWindow.TopList(open);
            bool list = topList != null;
            string? box = StockUiStatusPagesWindow.BoxOf(open);
            if (!list && library.TryGetMenu(StockUiStatus.WindowMenu, out var window))
            {
                var f = window.Frame;
                StockUiItemWindow.DrawStatsSide(renderer, font, window, StockUiLayout.Place(f.Anchor, f.X, f.Y, f.Width, f.Height, scale, width, height), info?.Stats);
            }
            if (!list && !StockUiStatusPagesWindow.ReplacesLevelBox(box) && library.TryGetMenu(StockUiStatus.LevelMenu, out var level))
            {
                var f = level.Frame;
                var at = StockUiLayout.Place(f.Anchor, f.X, f.Y, f.Width, f.Height, scale, width, height);
                renderer.DrawMenu(level, at, includeButtons: false, opaqueBody: true);
                if (info != null) DrawLevel(renderer, font, info, at);
            }
            if (box != null) StockUiStatusPagesWindow.DrawBox(renderer, library, font, box, open, points, scale, width, height, party, menus);
            if (topList != null) StockUiStatusPagesWindow.DrawInfo(renderer, library, font, logFont, topList, menus, scale, width, height);

            string? help = null, title = null;
            if (open.Count > 0 && open[^1].StatusPage == StockUiStatusPage.Profile)
            {
                help = info is { Title.Length: > 0 } ? "Title: " + info.Title : null;
            }
            else if (list && open[^1] == topList)
            {
                var top = topList;
                help = top.SelectedStatusRowHelp is >= 0 and var id ? menus.MenuHelpText?.Invoke(id) : null;
                title = StockUiStatusPagesWindow.TitleOf(top);
            }
            else
            {
                for (int i = open.Count - 1; i >= 0; i--)
                {
                    if (!StockUiStatusPagesWindow.ShowsHelp(open[i])) continue;
                    if (open[i].SelectedButton is { } button && open[i].HelpTextIdOf(button) >= 0) help = menus.MenuHelpText?.Invoke(open[i].HelpTextIdOf(button));
                    break;
                }
            }
            StockUiHelpBar.DrawOnScreen(renderer, library, font, logFont, title, help, scale, width, height);
        }

        /// <summary>
        /// The level box's colours, both on S2C 0x063 type 0x02's capped-or-merit-mode bit alone
        /// (<see cref="StockUiCharacterStats.XpCappedOrMeritMode"/>): "Level NN" blue and the EXP section grey while it is
        /// set, both white otherwise (#1170, #1114: retail keeps level 45 at 7,299 / 7,300 white, and level 50 at 7,799 / 7,800
        /// white under a cap of 99 but blue and grey under a cap of 50).
        /// </summary>
        public static (UiColor Level, UiColor Exp) LevelBoxTints(StockUiStatusInfo info) =>
            info.Stats.XpCappedOrMeritMode ? (LevelTint, GreyTint) : (White, White);

        private static void DrawLevel(StockUiRenderer renderer, UiFont font, StockUiStatusInfo info, StockUiPlacement at)
        {
            float s = at.Scale, ts = s * StockUiPartyWindow.TextScale;
            var inv = CultureInfo.InvariantCulture;
            var (levelTint, tint) = LevelBoxTints(info);
            renderer.DrawText(font, string.Create(inv, $"Level {info.Level}"), at.X + LevelX * s, at.Y + LevelY * s, ts, levelTint);
            renderer.DrawText(font, "EXP", at.X + LabelX * s, at.Y + ExpLabelY * s, ts, tint);
            renderer.DrawText(font, "NEXT Level", at.X + LabelX * s, at.Y + NextLabelY * s, ts, tint);
            void Right(string text, float y) => renderer.DrawText(font, text, at.X + ValueRight * s - font.MeasureWidth(text) * ts, at.Y + y * s, ts, tint);
            Right(StockUiStatus.Number(info.ExpNow), ExpValueY);
            Right(StockUiStatus.Number(info.ExpNext), NextValueY);
            int percent = info.ExpNext > 0 ? (int)((long)info.ExpNow * 100 / info.ExpNext) : 0;
            StockUiPartyWindow.DrawGauge(renderer, at.X + GaugeX * s, at.Y + GaugeY * s, ExpGaugeColor, percent, s);
        }

        /// <summary>A Status page's content over its DAT window (drawn by <see cref="StockUiMenuWindow"/>).</summary>
        public static void DrawPage(StockUiRenderer renderer, UiResourceLibrary library, UiFont font, StockUiLogFont? logFont, StockUiOpenMenu menu,
            StockUiPlacement placement)
        {
            if (menu.StatusInfoNow is not { } info) return;
            switch (menu.StatusPage)
            {
                case StockUiStatusPage.Profile:
                    DrawProfile(renderer, library, font, logFont, info, placement);
                    break;
                case StockUiStatusPage.JobLevels:
                    DrawJobLevels(renderer, font, logFont, info, placement,
                        job => (job < info.JobLevels.Count ? info.JobLevels[job] : 0).ToString(CultureInfo.InvariantCulture));
                    break;
                case StockUiStatusPage.MasterLevels:
                    DrawJobLevels(renderer, font, logFont, info, placement, job => StockUiStatusPages.MasterLevelText(info, job));
                    break;
                case StockUiStatusPage.CombatSkills:
                    DrawSkills(renderer, font, logFont, info.CombatSkills, placement);
                    break;
                case StockUiStatusPage.MagicSkills:
                    DrawSkills(renderer, font, logFont, info.MagicSkills, placement);
                    break;
                case StockUiStatusPage.CraftSkills:
                    DrawCrafts(renderer, font, logFont, info.CraftSkills, placement);
                    break;
            }
        }

        /// <summary>Page text in <c>fontshp</c> at 7/8, as the stats side (the capture's "Beastmaster" is 68 px wide; the log font's would be ~90).</summary>
        private static void Text(StockUiRenderer renderer, UiFont font, StockUiLogFont? logFont, string text, float x, float y, float s, UiColor color) =>
            renderer.DrawText(font, text, x, y, s * StockUiPartyWindow.TextScale, color);

        private static void RightText(StockUiRenderer renderer, UiFont font, StockUiLogFont? logFont, string text, float right, float y, float s, UiColor color) =>
            Text(renderer, font, logFont, text, right - font.MeasureWidth(text) * s * StockUiPartyWindow.TextScale, y, s, color);

        /// <summary>The room a row keeps for its level: three digits and a gap.</summary>
        private const float LevelRoom = 26;

        /// <summary>A row's name, squeezed into <paramref name="room"/> when longer ("Puppetmaster" before its 99).</summary>
        private static void Name(StockUiRenderer renderer, UiFont font, string text, float x, float y, float room, float s, UiColor color)
        {
            float ts = s * StockUiPartyWindow.TextScale;
            StockUiTextBoxes.DrawFitted(renderer, font, text, x, y, ts, room, font.LineHeight * ts, color);
        }

        /// <summary>The top of a page row's text: centred on the 14 px row.</summary>
        private static float RowTextY(StockUiPlacement p, int row) => p.Y + (RowTop + row * RowPitch + RowPitch * 0.5f - TextHalfHeight) * p.Scale;

        /// <summary>The top of a line centred on a baked label's row centre (<c>fontshp</c> glyphs are drawn from 6 px above their centre, as the stats side's lines).</summary>
        private static float CentredY(StockUiPlacement p, float centre) => p.Y + (centre - TextHalfHeight) * p.Scale;

        private const float TextHalfHeight = 6;

        /// <summary>Job Levels and Master Levels (#487, the same 22 rows in <c>masterle</c>): each job's name and its level as <paramref name="levelText"/> writes it.</summary>
        private static void DrawJobLevels(StockUiRenderer renderer, UiFont font, StockUiLogFont? logFont, StockUiStatusInfo info,
            StockUiPlacement p, Func<byte, string> levelText)
        {
            float s = p.Scale;
            for (int button = 1; button <= StockUiStatus.JobRowsPerColumn * 2; button++)
            {
                byte job = StockUiStatus.JobOfRow(button);
                bool right = button > StockUiStatus.JobRowsPerColumn;
                int row = right ? button - StockUiStatus.JobRowsPerColumn - 1 : button - 1;
                float column = right ? RightColumn : LeftColumn;
                var tint = job == info.MainJob ? MainJobRowTint : job == info.SubJob ? SubJobRowTint : White;
                float y = RowTextY(p, row);
                Name(renderer, font, StockUiCheck.JobName(job), p.X + (column + TextInset) * s, y, (JobLevelRight - TextInset - LevelRoom + 8) * s, s, tint);
                RightText(renderer, font, logFont, levelText(job), p.X + (column + JobLevelRight) * s, y, s, tint);
            }
        }

        /// <summary>Two columns filled across, left then right (the capture's Hand-to-Hand, Dagger / Sword, Great Sword ...).</summary>
        private static void DrawSkills(StockUiRenderer renderer, UiFont font, StockUiLogFont? logFont, IReadOnlyList<StockUiSkillLine> lines, StockUiPlacement p)
        {
            float s = p.Scale;
            var inv = CultureInfo.InvariantCulture;
            for (int i = 0; i < lines.Count; i++)
            {
                var line = lines[i];
                float column = i % 2 == 0 ? LeftColumn : RightColumn;
                float y = RowTextY(p, i / 2);
                Name(renderer, font, line.Name, p.X + (column + TextInset) * s, y, (SkillLevelRight - TextInset - LevelRoom) * s, s, White);
                RightText(renderer, font, logFont, line.Level.ToString(inv), p.X + (column + SkillLevelRight) * s, y, s, line.Capped ? CappedTint : White);
            }
        }

        private static void DrawCrafts(StockUiRenderer renderer, UiFont font, StockUiLogFont? logFont, IReadOnlyList<StockUiSkillLine> lines, StockUiPlacement p)
        {
            float s = p.Scale;
            var inv = CultureInfo.InvariantCulture;
            for (int i = 0; i < lines.Count; i++)
            {
                var line = lines[i];
                float y = RowTextY(p, i);
                Text(renderer, font, logFont, line.Name, p.X + (LeftColumn + TextInset) * s, y, s, White);
                if (line.Rank is { } rank) Text(renderer, font, logFont, rank, p.X + CraftRankX * s, y, s, White);
                RightText(renderer, font, logFont, "(" + line.Level.ToString(inv) + ")", p.X + CraftLevelRight * s, y, s, line.Capped ? CappedTint : White);
            }
        }

        /// <summary>
        /// A nation's emblem (0 San d'Oria, 1 Bastok, 2 Windurst) scaled into a <paramref name="box"/>-px square at
        /// (<paramref name="x"/>, <paramref name="y"/>): the Profile's and the people rows' (#489 round 4). The crest's quad is
        /// bigger than that box, so it is scaled down; false when the emblem is not loaded.
        /// </summary>
        internal static bool DrawNationEmblem(StockUiRenderer renderer, UiResourceLibrary library, int nation, float x, float y, float box, float s,
            UiColor? tint = null, UiBlendMode? blend = null) =>
            nation >= 0 && StockUiMenuWindow.DrawImageInBox(renderer, library, EmblemGroup, FirstEmblemImage + nation, x, y, box, s, tint, blend);

        private static void DrawProfile(StockUiRenderer renderer, UiResourceLibrary library, UiFont font, StockUiLogFont? logFont, StockUiStatusInfo info,
            StockUiPlacement p)
        {
            float s = p.Scale;
            var inv = CultureInfo.InvariantCulture;
            DrawNationEmblem(renderer, library, info.NationId, p.X + EmblemX * s, p.Y + EmblemY * s, EmblemSize, s);
            Text(renderer, font, logFont, info.Nation, p.X + NationX * s, CentredY(p, NationRow), s, White);
            Text(renderer, font, logFont, info.Race, p.X + RaceX * s, CentredY(p, RaceRow), s, White);
            Text(renderer, font, logFont, info.HomePoint, p.X + HomePointX * s, CentredY(p, HomePointRow), s, White);
            Text(renderer, font, logFont, info.Rank.ToString(inv), p.X + RankX * s, CentredY(p, RankRow), s, White);
            Text(renderer, font, logFont, info.MasteryRank.ToString(inv), p.X + MasteryX * s, CentredY(p, MasteryRow), s, White);
            if (info.MentorRank is >= 1 and <= 3 && library.TryGetGroup(FlagGroup, out var flags)
                && BronzeFlagImage + (info.MentorRank - 1) * FlagStride is var flagImage && flagImage < flags.Images.Count)
            {
                // The flag is the image's first part; the rest is its number.
                var flag = flags.Images[flagImage];
                if (flag.Parts.Length > 0) renderer.DrawPart(flag.Parts[0], p.X + FlagX * s, p.Y + FlagY * s, s);
            }
            Text(renderer, font, logFont, info.GladiatorRank, p.X + GladiatorX * s, CentredY(p, GladiatorRow), s, White);
            Text(renderer, font, logFont, info.Prestige.ToString(inv), p.X + PrestigeX * s, CentredY(p, PrestigeRow), s, White);
            if (library.TryGetGroup(StockUiStatus.CraftFrameGroup, out var frames) && StockUiStatus.RankGaugeImage < frames.Images.Count)
            {
                renderer.DrawImage(frames.Images[StockUiStatus.RankGaugeImage], p.X + RankGaugeX * s, p.Y + RankGaugeY * s, s);
            }
        }
    }
}
