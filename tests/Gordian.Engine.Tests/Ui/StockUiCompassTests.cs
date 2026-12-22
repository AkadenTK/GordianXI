// tests/Gordian.Engine.Tests/Ui/StockUiCompassTests.cs
using System.Collections.Generic;
using System;
using System.Linq;
using System.Numerics;
using Gordian.Core.Network.Packets;
using Gordian.Core.Resources;
using Gordian.Core.Resources.Tables;
using Gordian.Core.World;
using Gordian.Core.World.Collision;
using Gordian.Engine.Ui;
using Xunit;

namespace Gordian.Engine.Tests.Ui
{
    /// <summary>The compass above the log (#485): its maths against the maintainer's retail captures of 2026-10-31.</summary>
    public class StockUiCompassTests
    {
        [Theory]
        [InlineData(0, null, 0)]  // none
        [InlineData(1, null, 0)]  // Sunshine: no icon (retail 2026-11-20)
        [InlineData(3, null, 0)]  // Fog
        [InlineData(4, 0, 1)]     // Hot Spell: one fire (retail)
        [InlineData(5, 0, 2)]     // Heat Wave: two fire (retail)
        [InlineData(7, 5, 2)]     // Squall: water
        [InlineData(8, 3, 1)]     // Dust Storm: earth
        [InlineData(11, 2, 2)]    // Gales: wind
        [InlineData(12, 1, 1)]    // Snow: ice
        [InlineData(15, 4, 2)]    // Thunderstorms
        [InlineData(16, 6, 1)]    // Auroras: light
        [InlineData(18, 7, 1)]    // Gloom: dark (retail)
        [InlineData(19, 7, 2)]    // Darkness
        [InlineData(20, null, 0)]
        public void WeatherIcons_AreTheWeathersElement_TwiceForDoubleWeather(int weather, int? element, int count)
        {
            var icons = StockUiCompass.WeatherIcons(weather);
            Assert.Equal(element, icons?.Element);
            Assert.Equal(count, icons?.Count ?? 0);
        }

        [Fact]
        public void WeatherIcons_SitAtTheTopLeft_AndTheBoundsReachThem()
        {
            // Retail (604-compass-weather-heat-wave.png): x 20 and 36, 78 px above the line's bottom.
            Assert.Equal((20f, 1252f - 78f), StockUiCompass.WeatherIconAt(0, 1252f, 1));
            Assert.Equal((36f, 1252f - 78f), StockUiCompass.WeatherIconAt(1, 1252f, 1));
            Assert.Equal(1252f - 78f, StockUiCompass.Bounds(1252f, 1, weatherIcons: true).Y);
            Assert.True(StockUiCompass.Bounds(1252f, 1).Y > 1252f - 78f);
        }

        [Theory]
        [InlineData(0f, 1f, 0f)]
        [InlineData(1f, 0f, 90f)]
        [InlineData(0f, -1f, 180f)]
        [InlineData(-1f, 0f, 270f)]
        [InlineData(1f, 1f, 45f)]
        public void BearingOf_IsClockwiseFromNorth(float east, float north, float expected) =>
            Assert.Equal(expected, StockUiCompass.BearingOf(east, north), 3);

        [Fact]
        public void Letters_SitWhereTheTurnedCaptureShowsThem()
        {
            // image-2: the camera looks about 123 degrees (east-south-east); N is down and left, E up and left, S up and
            // right, W down and right, at about (-38, 11), (-25, -15), (36, -11), (23, 15) px from the centre.
            const float camera = 123.3f;
            AssertNear(new Vector2(-38, 11), StockUiCompass.Project(0, StockUiCompass.LetterRadius, camera));
            AssertNear(new Vector2(-25, -15.5f), StockUiCompass.Project(90, StockUiCompass.LetterRadius, camera));
            AssertNear(new Vector2(36, -11.5f), StockUiCompass.Project(180, StockUiCompass.LetterRadius, camera));
            AssertNear(new Vector2(23, 15.5f), StockUiCompass.Project(270, StockUiCompass.LetterRadius, camera));
        }

        [Fact]
        public void Letters_TurnWithTheCamera()
        {
            // image (the standard view): the camera looks about south-west; N is down and right, E down and left.
            const float camera = 221f;
            var n = StockUiCompass.Project(0, StockUiCompass.LetterRadius, camera);
            var e = StockUiCompass.Project(90, StockUiCompass.LetterRadius, camera);
            Assert.True(n.X > 20 && n.Y > 5, $"N {n}");
            Assert.True(e.X < -20 && e.Y > 5, $"E {e}");
            // What the camera looks at is the far side of the ring (up), what is behind it the near side (down).
            Assert.True(StockUiCompass.Project(camera, 10, camera).Y < -4);
            Assert.True(StockUiCompass.Project(camera + 180, 10, camera).Y > 4);
            Assert.True(StockUiCompass.Project(camera + 90, 10, camera).X > 9);
        }

        [Fact]
        public void Dots_FillTheRingOutToSixteenYalms()
        {
            Assert.Equal(Vector2.Zero, StockUiCompass.DotOffset(0, 0, 0));
            // Straight ahead at the range is the ring's far edge.
            var ahead = StockUiCompass.DotOffset(0, StockUiCompass.RangeYalms, 0)!.Value;
            Assert.Equal(0, ahead.X, 3);
            Assert.Equal(-StockUiCompass.RingRadius * StockUiCompass.Squash, ahead.Y, 3);
            var half = StockUiCompass.DotOffset(8, 0, 0)!.Value; // east, half way, with the camera looking north: right
            Assert.Equal(StockUiCompass.RingRadius / 2, half.X, 3);
            Assert.Null(StockUiCompass.DotOffset(12, 12, 0));
        }

        [Theory]
        [InlineData(EntityType.Npc, false, StockUiCompass.DotKind.Npc)]
        [InlineData(EntityType.Door, false, StockUiCompass.DotKind.Npc)]
        [InlineData(EntityType.Monster, false, StockUiCompass.DotKind.None)]       // retail draws no monster (#925)
        [InlineData(EntityType.Player, false, StockUiCompass.DotKind.Player)]      // a stranger: blue
        [InlineData(EntityType.Player, true, StockUiCompass.DotKind.PartyMember)]  // party or alliance: pink
        [InlineData(EntityType.Pet, false, StockUiCompass.DotKind.Pet)]            // a stranger's automaton: yellow
        [InlineData(EntityType.Pet, true, StockUiCompass.DotKind.Pet)]             // a party member's wyvern: yellow too
        [InlineData(EntityType.Trust, true, StockUiCompass.DotKind.Pet)]           // a Trust: yellow
        public void Classify_MatchesRetailsDots(EntityType type, bool inPartyOrAlliance, StockUiCompass.DotKind expected)
        {
            Assert.Equal(expected, StockUiCompass.Classify(type, inPartyOrAlliance));
        }

        [Fact]
        public void RadarDots_SkipMonstersAndThePlayer_AndDrawPetsOverTheirMasters()
        {
            // #925: retail draws the dots in entity index order, so a pet (index 0x700 and up) lies over its master.
            var me = new WorldEntity(0x10, 0x400, EntityType.Player);
            var pet = new WorldEntity(0x01065806, 0x706, EntityType.Pet);
            var member = new WorldEntity(0x11, 0x401, EntityType.Player);
            var stranger = new WorldEntity(0x12, 0x402, EntityType.Player);
            var monster = new WorldEntity(0x01065803, 0x703, EntityType.Monster);
            var npc = new WorldEntity(0x01065252, 0x252, EntityType.Npc);
            var gone = new WorldEntity(0x01065253, 0x253, EntityType.Npc) { IsSpawned = false };
            var party = new PartyState();
            party.UpsertMember(new PartyMember { ServerId = 0x10, Name = "Me" });
            party.UpsertMember(new PartyMember { ServerId = 0x11, Name = "Member", MemberNumber = 1 });

            var dots = new List<(WorldEntity Entity, StockUiCompass.DotKind Kind)> { (npc, StockUiCompass.DotKind.Npc) };
            StockUiCompass.RadarDots(new List<WorldEntity> { pet, member, monster, me, stranger, gone, npc }, me, party, dots);

            Assert.Equal(new[] { npc, member, stranger, pet }, dots.Select(d => d.Entity));
            Assert.Equal(
                new[] { StockUiCompass.DotKind.Npc, StockUiCompass.DotKind.PartyMember, StockUiCompass.DotKind.Player, StockUiCompass.DotKind.Pet },
                dots.Select(d => d.Kind));
        }

        [Fact]
        public void TimeText_DropsTheHoursLeadingZero()
        {
            Assert.Equal("9:27", StockUiCompass.TimeText(9, 27));
            Assert.Equal("11:05", StockUiCompass.TimeText(11, 5));
            Assert.Equal("0:00", StockUiCompass.TimeText(0, 0));
            Assert.Equal("11:25 (J-5)", StockUiCompass.LineText(11, 25, "J-5"));
            Assert.Equal("11:25", StockUiCompass.LineText(11, 25, null));
        }

        [Fact]
        public void TimeOfDay_FollowsTheSessionClock()
        {
            var clock = new VanaClock();
            var now = new DateTime(2026, 10, 31, 12, 0, 0, DateTimeKind.Utc);
            long seconds = clock.GetVanadielSeconds(now) % VanaTime.SecondsPerVanadielDay;
            var (hour, minute) = StockUiCompass.TimeOfDay(clock, now);
            Assert.Equal((int)(seconds / 3600), hour);
            Assert.Equal((int)(seconds % 3600 / 60), minute);
            Assert.Equal(VanaTime.GetTimeOfDayHours(now, 0), hour + minute / 60f, 1);
        }

        [Fact]
        public void DayOrb_IsTheElementsBall()
        {
            Assert.Equal((48, 0), StockUiCompass.DayOrbCell(4));  // Iceday: light blue, as in the captures
            Assert.Equal((32, 0), StockUiCompass.DayOrbCell(0));  // Firesday: red
            Assert.Equal((32, 16), StockUiCompass.DayOrbCell(7)); // Darksday: dark
            var cells = new System.Collections.Generic.HashSet<(int, int)>();
            for (int day = 0; day < 8; day++) Assert.True(cells.Add(StockUiCompass.DayOrbCell(day)));
        }

        [Theory]
        [InlineData(16f, 16f, "A-1")]
        [InlineData(47.9f, 47.9f, "A-1")]
        [InlineData(48f, 16f, "B-1")]
        [InlineData(320f, 150f, "J-5")]
        [InlineData(495.9f, 495.9f, "O-15")]
        [InlineData(10f, 100f, null)]
        [InlineData(585f, 357f, "R-11")] // off the grid retail counts on: Bastok Markets (#1553)
        [InlineData(135f, 597f, "D-19")] // Port Bastok
        [InlineData(881f, 597f, "\\-19")] // Port Jeuno
        [InlineData(100f, 10f, null)]
        public void GridLabel_IsSquaresOf32(float u, float v, string? expected) =>
            Assert.Equal(expected, StockUiCompass.GridLabel(u, v));

        [Fact]
        public void MapSquare_WorksOnAFieldMap()
        {
            // West Ronfaure's one map, at 0.2 px per yalm with its image quad at (-312, -248) (round 2 of #485: no square
            // outside towns). (-100, 0) is map pixel (292, 248): column I, row 8.
            Assert.Equal("I-8", StockUiCompass.MapSquare(100, 0, -100, 0, (_, _) => new ZoneMapOrigin(-312, -248)));
            Assert.Null(StockUiCompass.MapSquare(100, 0, -100, 0, (_, _) => null));
        }

        [Fact]
        public void MapSquare_ReadsTheFloorTheCharacterIsOn()
        {
            // #481: the square comes from the map of the character's floor alone. Castle Zvahl Keep's floor 4 is calibrated
            // (0.4 px per yalm, corner (-448, -256)): its home point (-554, 66) is map pixel (226, 230), G-7.
            Assert.Equal("G-7", StockUiCompass.MapSquare(162, 4, -554, 66, (_, _) => new ZoneMapOrigin(-448, -256)));
            // Chocobo Circuit's map 7 is not calibrated, so a character on it has no square.
            Assert.Null(StockUiCompass.MapSquare(70, 7, 0, 0, (_, _) => new ZoneMapOrigin(-256, -272)));
        }

        /// <summary>Retail's own <c>/echo &lt;pos&gt;</c> at each spot (local LSB, 2026-12-22, #1553).</summary>
        [Theory]
        [InlineData(151, -100, -72.753f, -20, "H-7")] // Castle Oztroja's map 4
        [InlineData(151, -60.15f, -56.64f, 76.56f, "H-6")]
        [InlineData(151, -139.85f, -56.64f, 76.56f, "G-6")]
        [InlineData(2, -130.83f, 9.15f, 388, "I-9")]
        [InlineData(9, -335.41f, 0.67f, 332.76f, "H-7")]
        [InlineData(251, -1.75f, -0.28f, -221.82f, "H-13")] // Hall of the Gods: 0.8, not 0.2
        [InlineData(26, 2.5f, -7.68f, -79.33f, "H-10")] // corrected scales: Tavnazian Safehold's map 3
        [InlineData(153, 105.33f, -13.95f, -222.67f, "J-12")] // The Boyahda Tree's map 2
        [InlineData(174, 61.33f, -10.16f, -124.67f, "J-6")] // Kuftal Tunnel's map 1
        [InlineData(194, 631.41f, -0.55f, -659.32f, "J-8")] // Outer Horutoto Ruins' map 3
        [InlineData(136, 478.67f, 29.79f, -202.67f, "K-9")] // Beaucedine Glacier [S]
        [InlineData(251, -0.75f, -0.2f, 387.33f, "?-?")]
        [InlineData(231, -177, 0.3f, 148.67f, "?-?")]
        [InlineData(166, -251.98f, -45.8f, 295.59f, "?-?")]
        [InlineData(14, -294.02f, -1.33f, 283.32f, "?-?")]
        [InlineData(242, 0.5f, -25.5f, -2, "?-?")]
        [InlineData(3, 21.67f, -0.2f, -39.17f, "?-?")] // the Manaclipper
        [InlineData(6, 406.67f, -45.81f, -470, "?-?")]
        public void MapSquare_IsRetails(int zone, float x, float y, float z, string expected)
        {
            RetailData.SkipIfMissing();
            using var resources = new ResourceManager(RetailData.GameDirectory!);
            resources.InitializeFileTable();
            var world = new WorldState { CurrentZoneId = (ushort)zone, Collision = resources.TryLoadZoneCollision(zone) };
            Assert.Equal(expected, StockUiCompass.MapSquare(world, new Vector3(x, y, z), (id, map) =>
                ZoneMapFiles.PathOf(id, map) is { } path && resources.LoadDatBytes(path) is { } dat ? ZoneMapProjection.ReadOrigin(dat) : null));
        }

        [Fact]
        public void MapSquare_IsQuestionMarksWithoutAPlacedMap()
        {
            // #1553, retail on local LSB 2026-12-22: "(?-?)" in a zone without map files, on Pso'Xja's floor that names no map,
            // and where the map's quad sits at (0, 0) (Heavens Tower's "Dummy Map", the Manaclipper's route chart).
            Assert.Equal("?-?", StockUiCompass.MapSquare(0, -1, 0, 0, (_, _) => new ZoneMapOrigin(-256, -256)));
            Assert.Equal("?-?", StockUiCompass.MapSquare(242, 0, 0.5f, -2, (_, _) => new ZoneMapOrigin(0, 0)));
            Assert.Equal("?-?", StockUiCompass.MapSquare(3, 0, 21.67f, -39.17f, (_, _) => new ZoneMapOrigin(0, 0)));
            Assert.Equal("22:39 (?-?)", StockUiCompass.LineText(22, 39, StockUiCompass.NoMapSquare));
        }

        [Fact]
        public void MapSquare_OfTheWorld_WaitsForTheFloor_AndIsNoneInAMogHouse()
        {
            static ZoneCollisionMesh Floor(int map) => new(new List<CollisionTriangle>
            {
                new(new(-200, -72.5f, -100), new(100, -72.5f, -100), new(-200, -72.5f, 200), -Vector3.UnitY, false, CollisionTerrain.Stone, false, MapFloor: map),
            });
            static ZoneMapOrigin? OriginOf(int zone, int map) => zone == 151 && map == 4 ? new ZoneMapOrigin(-288, -208) : new ZoneMapOrigin(-256, -256);
            var at = new Vector3(-100, -72.753f, -20);
            var world = new WorldState { CurrentZoneId = 151 };
            // Castle Oztroja has several maps: no square, not "?-?", until the collision says which floor this is.
            Assert.Null(StockUiCompass.MapSquare(world, at, OriginOf));
            world.Collision = Floor(4);
            Assert.Equal("H-7", StockUiCompass.MapSquare(world, at, OriginOf));

            // A floor naming a map the zone has no file for: no map.
            world.Collision = Floor(9);
            Assert.Equal("?-?", StockUiCompass.MapSquare(world, at, OriginOf));

            // A Mog House room keeps the city's zone id and shows the time alone (#1492).
            var room = new WorldState { CurrentZoneId = 234, Collision = Floor(0) };
            Assert.NotNull(StockUiCompass.MapSquare(room, Vector3.Zero, OriginOf));
            room.UpdateZoneLoginInfo(default(ZoneLoginInfo) with { LoginState = SaveLoginState.MyRoom, MyroomMapNumber = 0x121 });
            Assert.NotEqual(0, room.MogHouseRoom);
            Assert.Null(StockUiCompass.MapSquare(room, Vector3.Zero, OriginOf));
        }

        [Fact]
        public void Line_SitsAboveTheLog_OrTheScreensBottom()
        {
            Assert.Equal(1253f, StockUiCompass.LineBottom(1258f, 1440f, 1));
            Assert.Equal(1416f, StockUiCompass.LineBottom(null, 1440f, 1));
            Assert.Equal(1248f, StockUiCompass.LineBottom(1258f, 1440f, 2));
        }

        [Fact]
        public void AWindowInItsPlace_Overlaps()
        {
            var bounds = StockUiCompass.Bounds(1253f, 1);
            Assert.True(bounds.Y < 1253f - StockUiCompass.CenterRise - StockUiCompass.LetterRadius * StockUiCompass.Squash);
            // The target command menu just above the log.
            Assert.True(StockUiCompass.Overlaps(bounds, 16, 1200, 112, 58));
            // The main menu at the top right does not.
            Assert.False(StockUiCompass.Overlaps(bounds, 2000, 48, 112, 300));
        }

        [Fact]
        public void IsCovered_ChecksOnlyTheWindowsDrawnAfterTheLog()
        {
            var bounds = StockUiCompass.Bounds(1253f, 1);
            var windows = new List<(float X, float Y, float Width, float Height)>
            {
                (16, 1258, 366, 160),   // the log, drawn first, under the compass's line
                (2000, 48, 112, 300),   // the main menu, top right
            };
            Assert.False(StockUiCompass.IsCovered(bounds, windows, 0));
            // The item info window on the log's top edge (#506).
            windows.Add((16, 1258 - 56, 366, 56));
            Assert.True(StockUiCompass.IsCovered(bounds, windows, 1));
            Assert.False(StockUiCompass.IsCovered(bounds, windows, 3));
        }

        [Fact]
        public void StockUiCommand_NamesTheCompass()
        {
            Assert.True(StockUiVisibilityState.TryParse("compass", out var element));
            Assert.Equal(StockUiElement.Compass, element);
            Assert.True((StockUiElement.All & StockUiElement.Compass) != 0);
        }

        private static void AssertNear(Vector2 expected, Vector2 actual, float tolerance = 3f) =>
            Assert.True(Vector2.Distance(expected, actual) <= tolerance, $"expected {expected}, got {actual}");
    }
}
