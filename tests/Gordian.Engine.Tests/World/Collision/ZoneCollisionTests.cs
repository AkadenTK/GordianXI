using System.Buffers.Binary;
using System.Numerics;
using Gordian.Engine.Input;
using Gordian.Core.Resources.Graphics;
using Gordian.Core.World;
using Gordian.Core.World.Collision;

namespace Gordian.Engine.Tests.World.Collision
{
    public class ZoneCollisionTests
    {
        private static readonly Vector3 Up = new(0.0f, -1.0f, 0.0f); // internal space: -Y is up

        /// <summary>
        /// Two up-facing triangles covering [x0, x1] x [z0, z1] at height y (internal space).
        /// </summary>
        private static IEnumerable<CollisionTriangle> Floor(float x0, float z0, float x1, float z1, float y,
                                                            CollisionTerrain terrain = CollisionTerrain.Grass)
        {
            yield return new CollisionTriangle(new(x0, y, z0), new(x1, y, z0), new(x1, y, z1), Up, false, terrain, false);
            yield return new CollisionTriangle(new(x0, y, z0), new(x1, y, z1), new(x0, y, z1), Up, false, terrain, false);
        }

        [Fact]
        public void TryGetGround_ReturnsFloorBelowFeet()
        {
            var mesh = new ZoneCollisionMesh(Floor(-10, -10, 10, 10, 2.0f).ToList());

            Assert.True(mesh.TryGetGround(new Vector3(1.0f, -3.0f, 1.0f), 0.75f, 60.0f, out var hit));
            Assert.Equal(2.0f, hit.Height, 3);
            Assert.Equal(CollisionTerrain.Grass, hit.Terrain);
        }

        [Fact]
        public void TryGetGround_StepsUpOntoLowRiseButIgnoresSurfaceOverhead()
        {
            // Ground at y = 0, a bridge deck 5 yalms up (y = -5) and a 0.5-yalm step (y = -0.5) off to the side.
            var triangles = Floor(-10, -10, 10, 10, 0.0f).ToList();
            triangles.AddRange(Floor(-10, -2, 10, 2, -5.0f, CollisionTerrain.Wood));
            triangles.AddRange(Floor(5, 5, 9, 9, -0.5f, CollisionTerrain.Stone));
            var mesh = new ZoneCollisionMesh(triangles);

            Assert.True(mesh.TryGetGround(new Vector3(0.0f, 0.0f, 0.0f), 0.75f, 60.0f, out var underBridge));
            Assert.Equal(0.0f, underBridge.Height, 3);

            Assert.True(mesh.TryGetGround(new Vector3(6.0f, 0.0f, 6.0f), 0.75f, 60.0f, out var step));
            Assert.Equal(-0.5f, step.Height, 3);
            Assert.Equal(CollisionTerrain.Stone, step.Terrain);

            Assert.True(mesh.TryGetGround(new Vector3(0.0f, -5.0f, 0.0f), 0.75f, 60.0f, out var onBridge));
            Assert.Equal(-5.0f, onBridge.Height, 3);
        }

        [Fact]
        public void TryGetGround_IgnoresWallsCeilingsAndOutOfRangeDrops()
        {
            var triangles = new List<CollisionTriangle>
            {
                // A vertical wall and a downward-facing ceiling over the query point.
                new(new(0, 0, -5), new(0, -5, -5), new(0, -5, 5), Vector3.UnitX, true, CollisionTerrain.Stone, false),
                new(new(-5, -3, -5), new(5, -3, -5), new(5, -3, 5), Vector3.UnitY, false, CollisionTerrain.Stone, false),
            };
            triangles.AddRange(Floor(-5, -5, 5, 5, 100.0f));
            var mesh = new ZoneCollisionMesh(triangles);

            Assert.False(mesh.TryGetGround(new Vector3(1.0f, 0.0f, 1.0f), 0.75f, 60.0f, out _));
            Assert.True(mesh.TryGetGround(new Vector3(1.0f, 50.0f, 1.0f), 0.75f, 60.0f, out var deep));
            Assert.Equal(100.0f, deep.Height, 3);
        }

        /// <summary>
        /// Eight 0.25-yalm steps with 0.5-yalm treads rising toward +X, starting at x = 0.
        /// </summary>
        private static ZoneCollisionMesh Staircase()
        {
            var triangles = Floor(-10, -5, 0, 5, 0.0f).ToList();
            for (int i = 0; i < 8; i++) triangles.AddRange(Floor(i * 0.5f, -5, (i + 1) * 0.5f, 5, -0.25f * (i + 1)));
            triangles.AddRange(Floor(4, -5, 14, 5, -2.0f));
            return new ZoneCollisionMesh(triangles);
        }

        [Fact]
        public void TryGetSteppedGround_ClimbsAndDescendsStairsAsARamp()
        {
            var mesh = Staircase();
            float Walk(float from, float to, float y)
            {
                float largestJump = 0.0f;
                var feet = new Vector3(from, y, 0.0f);
                float step = MathF.Sign(to - from) * 0.05f;
                for (float x = from; MathF.Abs(x - to) > 0.01f; x += step)
                {
                    feet.X = x;
                    Assert.True(mesh.TryGetSteppedGround(feet, 0.75f, 60.0f, 0.9f, 0.75f, out var hit));
                    largestJump = MathF.Max(largestJump, MathF.Abs(hit.Height - feet.Y));
                    feet.Y = hit.Height;
                }
                Assert.Equal(from < to ? -2.0f : 0.0f, feet.Y, 3);
                return largestJump;
            }

            // Every 0.05-yalm move changes the height by well under a riser (snapping jumps the full 0.25).
            Assert.InRange(Walk(-3.0f, 7.0f, 0.0f), 0.0f, 0.1f);
            Assert.InRange(Walk(7.0f, -3.0f, -2.0f), 0.0f, 0.1f);
        }

        [Fact]
        public void TryGetSteppedGround_DoesNotFloatOnSlopes()
        {
            var up = Vector3.Normalize(new Vector3(0.5f, -1.0f, 0.0f));
            var mesh = new ZoneCollisionMesh(new List<CollisionTriangle>
            {
                new(new(-10, 5, -5), new(10, -5, -5), new(10, -5, 5), up, false, CollisionTerrain.Grass, false),
                new(new(-10, 5, -5), new(10, -5, 5), new(-10, 5, 5), up, false, CollisionTerrain.Grass, false),
            });

            Assert.True(mesh.TryGetSteppedGround(new Vector3(2.0f, -1.0f, 0.0f), 0.75f, 60.0f, 0.9f, 0.75f, out var hit));
            Assert.Equal(-1.0f, hit.Height, 3);
        }

        [Fact]
        public void TryGetGround_OutsideTheMeshReturnsFalse()
        {
            var mesh = new ZoneCollisionMesh(Floor(0, 0, 4, 4, 0.0f).ToList());
            Assert.False(mesh.TryGetGround(new Vector3(50.0f, 0.0f, 50.0f), 0.75f, 60.0f, out _));
            Assert.False(new ZoneCollisionMesh(Array.Empty<CollisionTriangle>()).TryGetGround(Vector3.Zero, 1, 1, out _));
        }

        [Fact]
        public void Decode_PlacesMeshByTransformAndReadsMaterialBits()
        {
            byte[] payload = BuildCollisionPayload(translation: new Vector3(10.0f, 2.0f, -4.0f));

            var triangles = ZoneCollisionDecoder.DecodeTriangles(payload);

            Assert.NotNull(triangles);
            var t = Assert.Single(triangles!);
            Assert.Equal(new Vector3(10.0f, 2.0f, -4.0f), t.A);
            Assert.Equal(new Vector3(10.0f, 2.0f, -2.0f), t.B);
            Assert.Equal(new Vector3(12.0f, 2.0f, -4.0f), t.C);
            Assert.Equal(-1.0f, t.Normal.Y, 4);
            Assert.True(t.IsWall);
            Assert.Equal(CollisionTerrain.Grass, t.Terrain);
            Assert.True(t.CameraTransparent);
            Assert.Equal(349, t.SubAreaLink);

            var mesh = ZoneCollisionDecoder.Decode(payload);
            Assert.True(mesh!.TryGetGround(new Vector3(10.5f, 1.0f, -3.5f), 0.75f, 60.0f, out var hit));
            Assert.Equal(2.0f, hit.Height, 3);
        }

        [Fact]
        public void Decode_NoCollisionBlockReturnsNull()
        {
            Assert.Null(ZoneCollisionDecoder.Decode(new byte[0x40]));
            Assert.Null(ZoneCollisionDecoder.Decode(ReadOnlySpan<byte>.Empty));
        }

        [Fact]
        public void Locomotion_WalkingUpARampFollowsTheGround()
        {
            var world = new WorldState();
            var player = new LocalPlayerState { ServerId = 0x1001 };
            var localEnt = new PlayerEntity(player.ServerId, 1) { Position = new Vector3(0.0f, -3.0f, 0.0f), IsSpawned = true };
            world.UpsertEntity(localEnt);

            // Ramp rising 1 yalm per 4 along +X (internal height = -x / 4).
            var up = Vector3.Normalize(new Vector3(0.25f, -1.0f, 0.0f));
            world.Collision = new ZoneCollisionMesh(new List<CollisionTriangle>
            {
                new(new(-2, 0.5f, -5), new(20, -5.0f, -5), new(20, -5.0f, 5), up, false, CollisionTerrain.Grass, false),
                new(new(-2, 0.5f, -5), new(20, -5.0f, 5), new(-2, 0.5f, 5), up, false, CollisionTerrain.Grass, false),
            });

            var input = new InputState();
            var controller = new PlayerLocomotionController(input, InputProfile.CreateCompact(), world, player);

            // Standing still holds a height placed in mid-air (like /moveto); the first step drops onto the ramp.
            controller.Update(TimeSpan.FromSeconds(1.0 / 60.0));
            Assert.Equal(-3.0f, localEnt.Position.Y, 3);

            input.SetKeyDown(GordianKey.W);
            for (int i = 0; i < 60; i++) controller.Update(TimeSpan.FromSeconds(1.0 / 60.0));

            Assert.InRange(localEnt.Position.X, 4.9f, 5.1f);
            Assert.Equal(-localEnt.Position.X / 4.0f, localEnt.Position.Y, 2);

            // Disabled, the height stays put.
            controller.Collision.Requested &= ~CollisionLayers.Ground;
            float y = localEnt.Position.Y;
            for (int i = 0; i < 30; i++) controller.Update(TimeSpan.FromSeconds(1.0 / 60.0));
            Assert.Equal(y, localEnt.Position.Y);
        }

        [Fact]
        public void ZoneIn_SettlesOntoTheFloorOnceCollisionLoads()
        {
            // A zone line lands at the centre of the next zone's landing box, about two yalms above the street (#350).
            var world = new WorldState();
            var player = new LocalPlayerState { ServerId = 0x1001 };
            var localEnt = new PlayerEntity(player.ServerId, 1) { Position = new Vector3(0.0f, -2.0f, 0.0f), IsSpawned = true };
            world.UpsertEntity(localEnt);
            var controller = new PlayerLocomotionController(new InputState(), InputProfile.CreateCompact(), world, player);
            player.RequestGroundSettle();

            // No collision yet: the request waits.
            controller.Update(TimeSpan.FromSeconds(1.0 / 60.0));
            Assert.Equal(-2.0f, localEnt.Position.Y);
            Assert.True(player.GroundSettlePending);

            world.Collision = new ZoneCollisionMesh(Floor(-10, -10, 10, 10, 0.0f).ToList());
            controller.Update(TimeSpan.FromSeconds(1.0 / 60.0));
            Assert.Equal(0.0f, localEnt.Position.Y, 3);
            Assert.False(player.GroundSettlePending);
            Assert.False(controller.IsFalling);

            // A later placement in mid-air (a GM /moveto) still holds: the settle was once per zone-in.
            player.RequestPositionCorrection(new Vector3(1, -3, 1), 0);
            controller.Update(TimeSpan.FromSeconds(1.0 / 60.0));
            Assert.Equal(-3.0f, localEnt.Position.Y);
        }

        [Fact]
        public void ZoneInSettle_UnderTheFloor_RisesOntoIt()
        {
            // Western Adoulin's Mog House exit (#427): LandSandBoat puts the player at height +0.75, under the floors at
            // -0.15 and -0.75 of the retail collision there; the player stands on the top one.
            var world = new WorldState();
            var player = new LocalPlayerState { ServerId = 0x1001 };
            var localEnt = new PlayerEntity(player.ServerId, 1) { Position = new Vector3(0.0f, 0.75f, -142.0f), IsSpawned = true };
            world.UpsertEntity(localEnt);
            var controller = new PlayerLocomotionController(new InputState(), InputProfile.CreateCompact(), world, player);
            world.Collision = new ZoneCollisionMesh(Floor(-10, -150, 10, -130, -0.15f).Concat(Floor(-10, -150, 10, -130, -0.75f)).ToList());
            player.RequestGroundSettle();
            controller.Update(TimeSpan.FromSeconds(1.0 / 60.0));
            Assert.Equal(-0.75f, localEnt.Position.Y, 3);
            Assert.False(controller.IsFalling);
        }

        [Fact]
        public void ZoneInSettle_DoesNotRiseBeyondTheLimit()
        {
            var world = new WorldState();
            var player = new LocalPlayerState { ServerId = 0x1001 };
            var localEnt = new PlayerEntity(player.ServerId, 1) { Position = new Vector3(0.0f, 0.0f, 0.0f), IsSpawned = true };
            world.UpsertEntity(localEnt);
            var controller = new PlayerLocomotionController(new InputState(), InputProfile.CreateCompact(), world, player);
            float overhead = -(PlayerLocomotionController.ArrivalRiseLimit + 1.0f);
            world.Collision = new ZoneCollisionMesh(Floor(-10, -10, 10, 10, overhead).ToList());
            player.RequestGroundSettle();
            controller.Update(TimeSpan.FromSeconds(1.0 / 60.0));
            Assert.Equal(0.0f, localEnt.Position.Y, 3);
        }

        [Fact]
        public void ArrivalReady_WaitsForTheSettleAndOneTick()
        {
            var world = new WorldState();
            var player = new LocalPlayerState { ServerId = 0x1001 };
            var localEnt = new PlayerEntity(player.ServerId, 1) { Position = new Vector3(0.0f, -2.0f, 0.0f), IsSpawned = true };
            world.UpsertEntity(localEnt);
            var controller = new PlayerLocomotionController(new InputState(), InputProfile.CreateCompact(), world, player);
            player.RequestGroundSettle();
            Assert.False(controller.ArrivalReady);

            world.Collision = new ZoneCollisionMesh(Floor(-10, -10, 10, 10, 0.0f).ToList());
            controller.Update(TimeSpan.FromSeconds(1.0 / 60.0));
            Assert.Equal(1, controller.ArrivalSettleCount);
            Assert.False(controller.ArrivalReady); // settled this tick; reported on the next
            controller.Update(TimeSpan.FromSeconds(1.0 / 60.0));
            Assert.True(controller.ArrivalReady);
        }

        /// <summary>
        /// Flat ground for x &lt; 0 and a ramp rising toward +X at <paramref name="slopeDegrees"/> from x = 0 to x = 10
        /// (internal space: -Y is up), 20 yalms wide: one flat plane of two triangles, or with <paramref name="rough"/> two
        /// triangles a few degrees apart (the top corner at z = -10 raised a yalm), as natural rock is.
        /// </summary>
        private static List<CollisionTriangle> FloorAndRamp(float slopeDegrees, CollisionTerrain terrain = CollisionTerrain.Grass, bool wall = false,
            bool rough = false)
        {
            var triangles = Floor(-20, -10, 0, 10, 0.0f).ToList();
            float top = -10.0f * MathF.Tan(slopeDegrees * MathF.PI / 180.0f);
            var a = new Vector3(0, 0, -10);
            var b = new Vector3(10, top - (rough ? 1.0f : 0.0f), -10);
            var c = new Vector3(10, top, 10);
            var d = new Vector3(0, 0, 10);
            triangles.Add(new CollisionTriangle(a, b, c, UpNormal(a, b, c), wall, terrain, false));
            triangles.Add(new CollisionTriangle(a, c, d, UpNormal(a, c, d), wall, terrain, false));
            return triangles;

            static Vector3 UpNormal(Vector3 a, Vector3 b, Vector3 c)
            {
                var normal = Vector3.Normalize(Vector3.Cross(b - a, c - a));
                return normal.Y > 0 ? -normal : normal;
            }
        }

        private static (PlayerLocomotionController Controller, InputState Input, PlayerEntity Player) OnRamp(float slopeDegrees, Vector3 start, byte direction,
            CollisionTerrain terrain = CollisionTerrain.Grass, bool wall = false, bool rough = false) =>
            OnMesh(new ZoneCollisionMesh(FloorAndRamp(slopeDegrees, terrain, wall, rough)), start, direction);

        /// <summary>The local player standing on <paramref name="mesh"/> at <paramref name="start"/>, facing <paramref name="direction"/> with the camera behind it.</summary>
        private static (PlayerLocomotionController Controller, InputState Input, PlayerEntity Player) OnMesh(ZoneCollisionMesh mesh, Vector3 start, byte direction)
        {
            var world = new WorldState { Collision = mesh };
            var player = new LocalPlayerState { ServerId = 0x1001 };
            var localEnt = new PlayerEntity(player.ServerId, 1) { Position = start, Direction = direction, IsSpawned = true };
            world.UpsertEntity(localEnt);
            var input = new InputState();
            var controller = new PlayerLocomotionController(input, InputProfile.CreateCompact(), world, player)
            {
                CameraYaw = direction / 256.0f * 360.0f,
            };
            return (controller, input, localEnt);
        }

        /// <summary>
        /// Floor at y = 0 for x below 0 and a ledge <paramref name="rise"/> yalms up from x = 0 to 5, with a vertical riser
        /// facing -X between them (internal space).
        /// </summary>
        private static ZoneCollisionMesh Ledge(float rise)
        {
            var triangles = Floor(-10, -5, 0, 5, 0.0f).ToList();
            triangles.AddRange(Floor(0, -5, 5, 5, -rise, CollisionTerrain.Stone));
            var facing = new Vector3(-1.0f, 0.0f, 0.0f);
            triangles.Add(new CollisionTriangle(new(0, 0, -5), new(0, -rise, -5), new(0, -rise, 5), facing, false, CollisionTerrain.Stone, false));
            triangles.Add(new CollisionTriangle(new(0, 0, -5), new(0, -rise, 5), new(0, 0, 5), facing, false, CollisionTerrain.Stone, false));
            return new ZoneCollisionMesh(triangles);
        }

        /// <summary>
        /// #810: the player steps up a ledge of up to <see cref="PlayerLocomotionController.StepUpHeight"/> (0.61) walking
        /// straight at it, and stops at the foot of a higher one, as retail does at 0.603 and 0.750.
        /// </summary>
        [Theory]
        [InlineData(0.5f, true)]
        [InlineData(0.6f, true)]
        [InlineData(0.62f, false)]
        [InlineData(0.75f, false)]
        public void Ledge_IsSteppedUpToTheStepHeight(float rise, bool climbs)
        {
            var (controller, input, me) = OnMesh(Ledge(rise), new Vector3(-2.0f, 0.0f, 0.0f), direction: 0); // facing +X
            input.SetKeyDown(GordianKey.W);
            for (int i = 0; i < 90; i++) controller.Update(TimeSpan.FromSeconds(1.0 / 60.0));

            if (climbs) Assert.True(me.Position.X > 1.0f && MathF.Abs(me.Position.Y + rise) < 1e-3f, $"stopped at {me.Position}");
            else Assert.True(me.Position.X < 0.0f && me.Position.Y == 0.0f, $"climbed to {me.Position}");
        }

        /// <summary>
        /// #810: walking beside a ledge 0.55 yalm from its edge, the feet stay on the floor when the ledge is taller than
        /// <see cref="PlayerLocomotionController.RoundedStepHeight"/> (retail beside a 0.602 ledge it climbs), and the foot
        /// rounding still lifts them toward a lower one, as on stairs.
        /// </summary>
        [Theory]
        [InlineData(0.6f, false)]
        [InlineData(0.4f, true)]
        public void Ledge_BesideIt_RoundsOnlyOntoLowTreads(float rise, bool lifted)
        {
            var (controller, input, me) = OnMesh(Ledge(rise), new Vector3(-0.55f, 0.0f, -3.0f), direction: 192); // facing +Z, along the edge
            input.SetKeyDown(GordianKey.W);
            float highest = 0.0f;
            for (int i = 0; i < 60; i++)
            {
                controller.Update(TimeSpan.FromSeconds(1.0 / 60.0));
                highest = MathF.Min(highest, me.Position.Y); // internal -Y is up
            }

            Assert.True(me.Position.Z > 0.0f && me.Position.X < 0.0f, $"walked to {me.Position}");
            if (lifted) Assert.True(highest < -0.1f, $"stayed at {highest}");
            else Assert.Equal(0.0f, highest);
        }

        /// <summary>
        /// #610, #1521: a face steeper than <see cref="CollisionSettings.MaxSlopeDegrees"/> stops the player at its foot whatever
        /// its terrain, in a flat plane or alone; shallower ramps are walked up, and a face with the wall bit is not.
        /// </summary>
        [Theory]
        [InlineData(40.0f, CollisionTerrain.Grass, false, false, true)]
        [InlineData(44.5f, CollisionTerrain.Sand, false, false, true)]
        [InlineData(50.0f, CollisionTerrain.Sand, false, false, false)]
        [InlineData(20.0f, CollisionTerrain.Stone, false, true, true)]
        [InlineData(44.5f, CollisionTerrain.Stone, false, true, true)]
        [InlineData(46.0f, CollisionTerrain.Stone, false, true, false)]
        [InlineData(45.0f, CollisionTerrain.Stone, false, false, false)]
        [InlineData(58.0f, CollisionTerrain.Stone, false, false, false)]
        [InlineData(20.0f, CollisionTerrain.Grass, true, false, false)]
        [InlineData(20.0f, CollisionTerrain.Stone, true, false, false)]
        public void SteepSlope_StopsTheClimb_ShallowerOnesAreWalked(float slopeDegrees, CollisionTerrain terrain, bool wall, bool rough, bool climbs)
        {
            var (controller, input, localEnt) = OnRamp(slopeDegrees, new Vector3(-2.0f, 0.0f, 0.0f), direction: 0, terrain, wall, rough); // facing +X
            input.SetKeyDown(GordianKey.W);
            for (int i = 0; i < 90; i++) controller.Update(TimeSpan.FromSeconds(1.0 / 60.0));

            if (climbs)
            {
                Assert.True(localEnt.Position.Y < -1.5f, $"stuck at {localEnt.Position}");
            }
            else
            {
                Assert.True(localEnt.Position.Y > -PlayerLocomotionController.StepUpHeight, $"climbed to {localEnt.Position}"); // no more than a step onto its foot
                Assert.True(localEnt.Position.X < 0.6f, $"walked to {localEnt.Position}");
            }
        }

        /// <summary>
        /// #1521: a player who stops on a steep slope slides down it to the floor with no key held, and can't walk along it;
        /// one on a slope under the limit stays.
        /// </summary>
        [Theory]
        [InlineData(58.0f, true)]
        [InlineData(46.0f, true)]
        [InlineData(44.0f, false)]
        public void SteepSlope_IsSlidDown_AGentlerOneHolds(float slope, bool slides)
        {
            float height = -5.0f * MathF.Tan(slope * MathF.PI / 180.0f);
            var (controller, input, me) = OnRamp(slope, new Vector3(5.0f, height, 0.0f), direction: 192); // facing +Z, along the contour
            input.SetKeyDown(GordianKey.W);
            for (int i = 0; i < 6; i++) controller.Update(TimeSpan.FromSeconds(1.0 / 60.0));
            input.SetKeyUp(GordianKey.W);
            for (int i = 0; i < 90; i++) controller.Update(TimeSpan.FromSeconds(1.0 / 60.0));

            Assert.False(controller.IsFalling);
            if (slides)
            {
                Assert.True(me.Position.X < 0.1f, $"slid to {me.Position}");
                Assert.Equal(0.0f, me.Position.Y, 0.05f);
            }
            else
            {
                Assert.True(me.Position.X > 4.9f, $"slid to {me.Position}");
                Assert.Equal(height, me.Position.Y, 0.05f);
            }
        }

        /// <summary>#1521: holding the key uphill doesn't carry the player back up the slope it slides down.</summary>
        [Fact]
        public void SteepSlope_IsSlidDown_WithTheKeyHeldUphill()
        {
            var (controller, input, me) = OnRamp(58.0f, new Vector3(5.0f, -5.0f * MathF.Tan(58.0f * MathF.PI / 180.0f), 0.0f), direction: 0);
            input.SetKeyDown(GordianKey.W);
            float height = me.Position.Y;
            for (int i = 0; i < 90; i++)
            {
                controller.Update(TimeSpan.FromSeconds(1.0 / 60.0));
                Assert.True(me.Position.Y >= height - 0.001f, $"rose to {me.Position}");
                height = me.Position.Y;
            }
            Assert.Equal(0.0f, me.Position.Y, 0.1f);
            Assert.True(me.Position.X < 0.6f, $"ended at {me.Position}");
        }

        /// <summary>#1521: where the slide has nowhere to go, in the crease between two steep faces, the player comes to rest.</summary>
        [Fact]
        public void SteepSlopes_FacingEachOther_HoldThePlayerInTheirCrease()
        {
            var triangles = new List<CollisionTriangle>();
            foreach (float side in new[] { 1.0f, -1.0f })
            {
                var normal = Vector3.Normalize(new Vector3(-side, -0.8f, 0.0f));
                Vector3 a = new(0, 0, -20), b = new(0, 0, 20), c = new(side * 8, -10, -20), d = new(side * 8, -10, 20);
                triangles.Add(new CollisionTriangle(a, b, c, normal, false, CollisionTerrain.Stone, false));
                triangles.Add(new CollisionTriangle(b, d, c, normal, false, CollisionTerrain.Stone, false));
            }
            var (controller, input, me) = OnMesh(new ZoneCollisionMesh(triangles), new Vector3(3.0f, -3.75f, 0.0f), direction: 192);
            input.SetKeyDown(GordianKey.W);
            for (int i = 0; i < 6; i++) controller.Update(TimeSpan.FromSeconds(1.0 / 60.0));
            input.SetKeyUp(GordianKey.W);
            for (int i = 0; i < 90; i++) controller.Update(TimeSpan.FromSeconds(1.0 / 60.0));

            Assert.False(controller.IsFalling);
            Assert.Equal(0.0f, me.Position.X, 0.1f);
            Assert.Equal(0.0f, me.Position.Y, 0.1f);
        }

        /// <summary>#1521: a crease that itself falls steeper than the limit is slid down to the floor.</summary>
        [Fact]
        public void SteepSlopes_WhoseCreaseIsSteep_AreSlidDownAlongIt()
        {
            // Two 1.5-yalms-per-yalm faces, x = 0 their crease, which falls 1.5 yalms per yalm towards -Z; a floor at Y = 0.
            var triangles = Floor(-20, -40, 20, 0, 0.0f).ToList();
            foreach (float side in new[] { 1.0f, -1.0f })
            {
                var normal = Vector3.Normalize(new Vector3(-side * 1.5f, -1.0f, -1.5f));
                Vector3 a = new(0, 0, 0), b = new(0, -30, 20), c = new(side * 8, -12, 0), d = new(side * 8, -42, 20);
                triangles.Add(new CollisionTriangle(a, b, c, normal, false, CollisionTerrain.Stone, false));
                triangles.Add(new CollisionTriangle(b, d, c, normal, false, CollisionTerrain.Stone, false));
            }
            var (controller, _, me) = OnMesh(new ZoneCollisionMesh(triangles), new Vector3(0.05f, -7.575f, 5.0f), direction: 192);
            controller.SettleOnGround(me);
            Assert.True(controller.IsFalling); // an arrival on a steep face slides with no key held
            for (int i = 0; i < 120; i++) controller.Update(TimeSpan.FromSeconds(1.0 / 60.0));

            Assert.False(controller.IsFalling);
            Assert.Equal(0.0f, me.Position.Y, 0.05f);
            Assert.True(me.Position.Z < 0.1f, $"slid to {me.Position}");
        }

        /// <summary>#1521: a steep lip lower than a step beside a closed trap door is walked over: it ends at the door, not in the shaft.</summary>
        [Fact]
        public void ALowSteepLip_BesideAClosedTrapDoor_IsWalkedOver()
        {
            // The door's floor at Y = 0 up to x = 0 over a shaft 20 deep, a 58-degree lip 0.58 high, and a ledge.
            var triangles = Floor(-20, -10, 20, 10, 20.0f).Concat(Floor(0.36f, -10, 10, 10, -0.58f)).ToList();
            var normal = Vector3.Normalize(new Vector3(-0.58f, -0.36f, 0.0f));
            Vector3 a = new(0, 0, -10), b = new(0, 0, 10), c = new(0.36f, -0.58f, -10), d = new(0.36f, -0.58f, 10);
            triangles.Add(new CollisionTriangle(a, b, c, normal, false, CollisionTerrain.Stone, false));
            triangles.Add(new CollisionTriangle(b, d, c, normal, false, CollisionTerrain.Stone, false));
            var world = new WorldState
            {
                Collision = new ZoneCollisionMesh(triangles) { Doors = new[] { new DoorBlocker("_0b3", new Vector3(-5, 0.2f, 0), 0f, new Vector3(10f, 0.4f, 10f)) } },
            };
            world.UpsertEntity(new WorldEntity(0x1097000, 0x100, EntityType.Door) { TransportId = "_0b3", AnimationState = ZoneDoors.StatusClosed, IsSpawned = true });
            var me = new PlayerEntity(0x1001, 1) { Position = new Vector3(-2, 0, 0), IsSpawned = true };
            world.UpsertEntity(me);
            var input = new InputState();
            var controller = new PlayerLocomotionController(input, InputProfile.CreateCompact(), world, new LocalPlayerState { ServerId = 0x1001 }) { CameraYaw = 0f };
            input.SetKeyDown(GordianKey.W);
            for (int i = 0; i < 60; i++) controller.Update(TimeSpan.FromSeconds(1.0 / 60.0));

            Assert.True(me.Position.X > 1.0f, $"stopped at {me.Position}");
            Assert.Equal(-0.58f, me.Position.Y, 0.02f);
        }

        /// <summary>#1521: a server placement on a steep face slides off it with no key held; one above it holds until the player moves.</summary>
        [Theory]
        [InlineData(0.0f, true)]
        [InlineData(0.5f, false)]
        public void APlacement_OnASteepFace_Slides_OneAboveItHolds(float above, bool slides)
        {
            var world = new WorldState { Collision = new ZoneCollisionMesh(FloorAndRamp(58.0f, CollisionTerrain.Grass, false, false)) };
            var player = new LocalPlayerState { ServerId = 0x1001 };
            var me = new PlayerEntity(player.ServerId, 1) { Position = new Vector3(-3, 0, 0), IsSpawned = true };
            world.UpsertEntity(me);
            var controller = new PlayerLocomotionController(new InputState(), InputProfile.CreateCompact(), world, player);
            var placed = new Vector3(3.0f, (-3.0f * MathF.Tan(58.0f * MathF.PI / 180.0f)) - above, 0.0f);
            player.RequestPositionCorrection(placed, 0);
            for (int i = 0; i < 90; i++) controller.Update(TimeSpan.FromSeconds(1.0 / 60.0));

            Assert.False(controller.IsFalling);
            if (slides) Assert.Equal(0.0f, me.Position.Y, 0.05f);
            else Assert.Equal(placed, me.Position);
        }

        /// <summary>#1521: a fall that lands against a wall, and is pushed clear of it, ends on the floor there.</summary>
        [Fact]
        public void AFall_PushedClearOfAWall_EndsOnTheFloorBesideIt()
        {
            // A 30-degree floor rising towards +X with a wall at x = 5 facing -X, so low that the body first touches it on landing.
            float rise = MathF.Tan(30.0f * MathF.PI / 180.0f);
            var normal = Vector3.Normalize(new Vector3(-rise, -1.0f, 0.0f));
            Vector3 a = new(0, 0, -10), b = new(0, 0, 10), c = new(8, -8 * rise, -10), d = new(8, -8 * rise, 10);
            Vector3 e = new(5, 5, -10), f = new(5, 5, 10), g = new(5, -3.5f, -10), h = new(5, -3.5f, 10);
            var mesh = new ZoneCollisionMesh(new List<CollisionTriangle>
            {
                new(a, b, c, normal, false, CollisionTerrain.Stone, false), new(b, d, c, normal, false, CollisionTerrain.Stone, false),
                new(e, f, g, new Vector3(-1, 0, 0), false, CollisionTerrain.Stone, false), new(f, h, g, new Vector3(-1, 0, 0), false, CollisionTerrain.Stone, false),
            });
            var (controller, input, me) = OnMesh(mesh, new Vector3(4.8f, -6.0f, 0.0f), direction: 192);
            input.SetKeyDown(GordianKey.W);
            controller.Update(TimeSpan.FromSeconds(1.0 / 60.0));
            input.SetKeyUp(GordianKey.W);
            me.Position = new Vector3(4.8f, -6.0f, 0.0f);
            for (int i = 0; i < 30; i++) controller.Update(TimeSpan.FromSeconds(1.0 / 20.0));

            Assert.False(controller.IsFalling);
            Assert.InRange(me.Position.X, 4.4f, 4.75f); // pushed off the wall's top edge
            Assert.Equal(-me.Position.X * rise, me.Position.Y, 0.02f);
        }

        /// <summary>
        /// #1503: the foot rounding holds the feet past a tread's edge while a floor is within a step below it, and not over a
        /// deeper drop.
        /// </summary>
        [Theory]
        [InlineData(0.5f, true)]
        [InlineData(3.0f, false)]
        public void TryGetSteppedGround_HoldsPastAnEdge_OnlyOverAStep(float drop, bool held)
        {
            var triangles = Floor(-5, -5, 0, 5, -drop).ToList();
            triangles.AddRange(Floor(-5, -5, 5, 5, 0.0f));
            var mesh = new ZoneCollisionMesh(triangles);
            Assert.True(mesh.TryGetSteppedGround(new Vector3(0.3f, -drop, 0.0f), 0.61f, 60.0f, 0.9f, 0.5f, out var hit));
            if (held) Assert.InRange(hit.Height, -drop, -drop + 0.1f);
            else Assert.Equal(0.0f, hit.Height, 3);
        }

        [Fact]
        public void InputBlocked_StopsMovementAndAutoRun_AndAZoneChangeEndsAutoRun()
        {
            var world = new WorldState { CurrentZoneId = 230 };
            var player = new LocalPlayerState { ServerId = 0x1001 };
            var localEnt = new PlayerEntity(player.ServerId, 1) { Position = Vector3.Zero, IsSpawned = true };
            world.UpsertEntity(localEnt);
            world.Collision = new ZoneCollisionMesh(Floor(-50, -50, 50, 50, 0.0f).ToList());
            var input = new InputState();
            var controller = new PlayerLocomotionController(input, InputProfile.CreateCompact(), world, player);
            controller.Update(TimeSpan.FromSeconds(1.0 / 60.0));

            controller.InputBlocked = true;
            input.SetKeyDown(GordianKey.W);
            input.AutorunActive = true;
            for (int i = 0; i < 30; i++) controller.Update(TimeSpan.FromSeconds(1.0 / 60.0));
            Assert.Equal(Vector3.Zero, localEnt.Position);
            Assert.False(input.AutorunActive);

            controller.InputBlocked = false;
            input.SetKeyUp(GordianKey.W);
            input.AutorunActive = true;
            controller.Update(TimeSpan.FromSeconds(1.0 / 60.0));
            Assert.True(input.AutorunActive);
            world.CurrentZoneId = 101;
            world.Collision = new ZoneCollisionMesh(Floor(-50, -50, 50, 50, 0.0f).ToList());
            controller.Update(TimeSpan.FromSeconds(1.0 / 60.0));
            Assert.False(input.AutorunActive);
        }

        /// <summary>
        /// A ZoneDef payload holding one collision mesh (one triangle) placed once by a translation transform.
        /// </summary>
        private static byte[] BuildCollisionPayload(Vector3 translation)
        {
            const int Block = 0x40, Transform = 0x80, Mesh = 0x140, Positions = 0x150, Normals = 0x174, Indices = 0x180,
                Groups = 0x190;
            var payload = new byte[0x1A0];
            void U32(int at, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(at, 4), v);
            void U16(int at, ushort v) => BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(at, 2), v);
            void F32(int at, float v) => BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(at, 4), v);
            void Vec(int at, Vector3 v) { F32(at, v.X); F32(at + 4, v.Y); F32(at + 8, v.Z); }
            void Matrix(int at, Matrix4x4 m)
            {
                float[] f = { m.M11, m.M12, m.M13, m.M14, m.M21, m.M22, m.M23, m.M24,
                              m.M31, m.M32, m.M33, m.M34, m.M41, m.M42, m.M43, m.M44 };
                for (int i = 0; i < 16; i++) F32(at + (i * 4), f[i]);
            }

            U32(0x08, Block);
            U32(Block + 0x00, 1);      // mesh count
            U32(Block + 0x04, Mesh);   // first mesh
            U32(Block + 0x08, 1);      // group count
            U32(Block + 0x0C, Groups);

            var toWorld = Matrix4x4.CreateTranslation(translation);
            Matrix4x4.Invert(toWorld, out var toLocal);
            Matrix(Transform, toWorld);
            Matrix(Transform + 0x40, toLocal);
            U32(Transform + 0xBC, 349); // the interior whose closed building it is part of

            U32(Mesh + 0x00, Positions);
            U32(Mesh + 0x04, Normals);
            U32(Mesh + 0x08, Indices);
            U16(Mesh + 0x0C, 1);
            U16(Mesh + 0x0E, 1); // flagged mesh: wall triangles are camera-transparent

            Vec(Positions, Vector3.Zero);
            Vec(Positions + 12, new Vector3(0, 0, 2));
            Vec(Positions + 24, new Vector3(2, 0, 0));
            Vec(Normals, Up);

            // Vertex indices 0, 1, 2 and normal 0; wall bit (third word 0x4000) and terrain 2 (second word bit 15).
            U16(Indices + 0, 0x0000);
            U16(Indices + 2, 0x8001);
            U16(Indices + 4, 0x4002);
            U16(Indices + 6, 0x0000);

            U32(Groups, 1);                // one pair
            U32(Groups + 4, Transform);
            U32(Groups + 8, Mesh);
            U32(Groups + 12, 0);           // terminator
            return payload;
        }
    }
}
