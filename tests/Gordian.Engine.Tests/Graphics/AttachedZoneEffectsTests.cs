// tests/Gordian.Engine.Tests/Graphics/AttachedZoneEffectsTests.cs
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Gordian.Engine.Graphics;
using Gordian.Core.Resources;
using Gordian.Core.Resources.Events;
using Gordian.Core.Resources.Graphics;
using Gordian.Core.Resources.Models;
using Gordian.Engine.Tests.Resources;
using Gordian.Core.World;
using Gordian.Core.World.Collision;
using Xunit;

namespace Gordian.Engine.Tests.Graphics
{
    /// <summary>
    /// Zone generators attached to an actor (#232), the zone-placed TargetActorSourceFacing weather birds (#121) and
    /// doors' own effect routines (#227). The retail checks are skipped without the game install.
    /// </summary>
    public class AttachedZoneEffectsTests
    {
        private static string GameDirectory => RetailData.GameDirectory ?? string.Empty;

        private static ZoneEmitterTemplate Generator(string id, ushort life)
        {
            var def = new ParticleGeneratorDefinition
            {
                DatId = id,
                FramesPerEmission = 1000,
                Setup = new StandardParticleSetup { MaxLifeSpan = life, LinkedDataType = ParticleLinkedDataType.StaticMesh }
            };
            def.Initializers.Add(new ParticleOpcode(0x01, 0, Array.Empty<uint>()));
            return new ZoneEmitterTemplate(def, new Dictionary<ushort, KeyFrameCurve>());
        }

        private static SceneRoutine Routine(string name, int totalFrames, params byte[][] commands) =>
            SceneRoutine.Decode(EffectRoutineBuilder.BuildPayload(totalFrames, commands.ToList()), name)!;

        private static byte[] Cmd(byte op, ushort delay, string reference) => EffectRoutineBuilder.Command(op, delay, 0, reference);

        [Theory]
        [InlineData(ParticleAttachType.None, 0u)]
        [InlineData(ParticleAttachType.TargetActorSourceFacing, 0u)]
        [InlineData(ParticleAttachType.Sun, 0u)]
        [InlineData(ParticleAttachType.TargetActor, 2u)]
        [InlineData(ParticleAttachType.TargetToSourceBasis, 2u)]
        [InlineData(ParticleAttachType.SourceActor, 1u)]
        [InlineData(ParticleAttachType.SourceActorTargetFacing, 1u)]
        [InlineData(ParticleAttachType.SourceActorWeapon, 1u)]
        [InlineData(ParticleAttachType.ZoneActor0xA, 1u)]
        [InlineData(ParticleAttachType.ZoneActor0xC, 1u)]
        public void ActorFor_PicksTheSideOfTheAttachType(ParticleAttachType type, uint expected)
        {
            Assert.Equal(expected, new ZoneRoutineActors(1, 2).ActorFor(type));
        }

        [Fact]
        public void ActorFor_FallsBackToTheOtherActor()
        {
            Assert.Equal(1u, new ZoneRoutineActors(1, 0).ActorFor(ParticleAttachType.TargetActor));
            Assert.Equal(2u, new ZoneRoutineActors(0, 2).ActorFor(ParticleAttachType.SourceActor));
            Assert.Equal(0u, ZoneRoutineActors.None.ActorFor(ParticleAttachType.ZoneActor0xA));
        }

        [Fact]
        public void Player_HandsEveryStartedEmitterItsRoutinesActors_ThroughStartedRoutines()
        {
            var library = new ZoneRoutineLibrary();
            library.AddRoutine("z/effe/a", Routine("root", 10, Cmd(0x02, 0, "g001"), Cmd(0x03, 0, "kid")));
            library.AddRoutine("z/effe/a", Routine("kid", 10, Cmd(0x02, 0, "g002")));
            var emitters = new Dictionary<string, ZoneParticleEmitter>();
            foreach (string id in new[] { "g001", "g002" })
            {
                var template = Generator(id, 100);
                library.AddGenerator("z/effe/a", id, template);
                emitters[id] = new ZoneParticleEmitter(template);
            }
            var byTemplate = emitters.Values.ToDictionary(e => e.Template);
            var player = new ZoneRoutinePlayer(library);
            var bound = new List<(string, ZoneRoutineActors)>();

            Assert.True(player.Play("root", new ZoneRoutineActors(0x1001, 0x1002)));
            for (int i = 0; i < 3; i++) player.Update(1f, (t, _) => byTemplate.GetValueOrDefault(t), (e, a) => bound.Add((e.Template.Definition.DatId, a)));

            Assert.Equal(new[] { ("g001", new ZoneRoutineActors(0x1001, 0x1002)), ("g002", new ZoneRoutineActors(0x1001, 0x1002)) }, bound);
        }

        [Fact]
        public void DoorRoutines_AreReachedByPathOnly_AndFindTheirDoorResources()
        {
            // Alzadaal's door _20t, shortened: open (in the door's directory) starts stat, which lives in its door/ folder.
            var library = new ZoneRoutineLibrary();
            library.AddRoutine("d_at/door/_20t", Routine("open", 2, Cmd(0x03, 0, "stat")), byName: false);
            library.AddRoutine("d_at/door/_20t", Routine("intc", 2, Cmd(0x03, 0, "map1")), byName: false);
            library.AddRoutine("d_at/door/_20t/door", Routine("stat", 200, Cmd(0x02, 0, "s001"), Cmd(0x1E, 60, "g000")), byName: false);
            library.AddRoutine("d_at/door/_20t/door", Routine("map1", 0, Cmd(0x02, 0, "g000")), byName: false);
            var g000 = Generator("g000", 0);
            var s001 = Generator("s001", 30);
            library.AddGenerator("d_at/door/_20t/door", "g000", g000);
            library.AddGenerator("d_at/door/_20t/door", "s001", s001);
            var emitters = new[] { g000, s001 }.ToDictionary(t => t, t => new ZoneParticleEmitter(t));
            var player = new ZoneRoutinePlayer(library);
            var bound = new List<(string Id, uint Door)>();
            void Run(int frames)
            {
                for (int i = 0; i < frames; i++)
                {
                    player.Update(1f, (t, _) => emitters.GetValueOrDefault(t), (e, a) => bound.Add((e.Template.Definition.DatId, a.CasterServerId)));
                    foreach (var e in emitters.Values) e.Update(1f, new ZoneParticleFrame(Vector3.Zero, 0.5f, Vector3.One));
                }
            }

            // A map scheduler's name never starts a door's routine.
            Assert.False(player.Play("open"));
            Assert.Equal(200, player.GetFrames("d_at/door/_20t", "open"));

            // The door is first seen closed: intc lights its idle meshes; opening plays stat on the door.
            var trigger = new DoorEffectTrigger(new Dictionary<string, string> { ["_20t"] = "d_at/door/_20t" });
            trigger.Observe("_20t", 0x0101, open: false, player);
            Run(3);
            Assert.NotEmpty(emitters[g000].Particles);
            trigger.Observe("_20t", 0x0101, open: false, player); // no change: nothing replays
            trigger.Observe("_20t", 0x0101, open: true, player);
            Run(3);
            Assert.NotEmpty(emitters[s001].Particles);
            Run(70);
            Assert.Empty(emitters[g000].Particles); // stat's 0x1E at 60 kills the idle meshes
            Assert.All(bound, b => Assert.Equal(0x0101u, b.Door));
            Assert.Contains(bound, b => b.Id == "s001");
        }

        [Fact]
        public void StreetLamp_LightsWhenItsDoorOpens_ThroughItsEvstRoutine()
        {
            // Lower Jeuno's lamp _l00, shortened: state routines one level down under other names, lton in a sibling.
            var library = new ZoneRoutineLibrary();
            library.AddRoutine("t_ju/door/_l00/ligh", Routine("inte", 2, Cmd(0x5F, 0, "lton")), byName: false);
            library.AddRoutine("t_ju/door/_l00/ligh", Routine("evst", 2, Cmd(0x73, 0, "lton")), byName: false);
            library.AddRoutine("t_ju/door/_l00/ligh", Routine("eved", 2, Cmd(0x5F, 0, "lton")), byName: false);
            library.AddRoutine("t_ju/door/_l00/lt08", Routine("lton", 60, Cmd(0x02, 0, "RR09")), byName: false);
            var lamp = Generator("RR09", 0);
            library.AddGenerator("t_ju/door/_l00/lt08", "RR09", lamp);
            var emitter = new ZoneParticleEmitter(lamp);
            var player = new ZoneRoutinePlayer(library);
            void Run(int frames)
            {
                for (int i = 0; i < frames; i++)
                {
                    player.Update(1f, t => t == lamp ? emitter : null);
                    emitter.Update(1f, new ZoneParticleFrame(Vector3.Zero, 0.5f, Vector3.One));
                }
            }

            var trigger = new DoorEffectTrigger(new Dictionary<string, string> { ["_l00"] = "t_ju/door/_l00/ligh" });
            trigger.Observe("_l00", 0x0202, open: false, player); // intc is missing: inte plays
            Run(3);
            Assert.Empty(emitter.Particles);
            trigger.Observe("_l00", 0x0202, open: true, player); // open is missing: evst loops lton
            Run(3);
            Assert.NotEmpty(emitter.Particles);
            Assert.True(player.IsPlaying("lton"));
        }

        private const string FirstStream = "d_ho/door/_0g1";

        /// <summary>
        /// Two Promyvion streams, shortened: the routines both name and the ring <c>mar1</c> (auto-running, as in the DAT)
        /// sit under the first door only.
        /// </summary>
        private static (ZoneRoutinePlayer Player, DoorEffectTrigger Trigger, ZoneEmitterTemplate Ring) Streams()
        {
            var library = new ZoneRoutineLibrary();
            foreach (string door in new[] { FirstStream, "d_ho/door/_0g8" })
            {
                library.AddRoutine(door, Routine("into", 2, Cmd(0x03, 0, "st0s")), byName: false);
                library.AddRoutine(door, Routine("intc", 2, Cmd(0x03, 0, "ki0s")), byName: false);
                library.AddRoutine(door, Routine("open", 50, Cmd(0x03, 0, "ws0s")), byName: false);
                library.AddRoutine(door, Routine("clos", 2, Cmd(0x03, 0, "wk0s")), byName: false);
            }
            const string shared = FirstStream + "/snwg";
            library.AddRoutine(shared, Routine("st0s", 22, Cmd(0x02, 0, "se01"), Cmd(0x02, 0, "mar1"), Cmd(0x73, 0, "lpa1")), byName: false);
            library.AddRoutine(shared, Routine("ws0s", 80, Cmd(0x02, 0, "se01"), Cmd(0x02, 0, "mar1"), Cmd(0x73, 80, "lpa1")), byName: false);
            library.AddRoutine(shared, Routine("lpa1", 70, Cmd(0x02, 70, "tama")), byName: false);
            library.AddRoutine(shared, Routine("wk0s", 50, Cmd(0x1E, 0, "se01"), Cmd(0x2D, 0, "mar1"), Cmd(0x5F, 0, "lpa1")), byName: false);
            library.AddRoutine(shared, Routine("ki0s", 0, Cmd(0x1E, 0, "se01"), Cmd(0x1E, 0, "mar1"), Cmd(0x5F, 0, "lpa1")), byName: false);
            var ring = Generator("mar1", 100);
            ring.Definition.AutoRun = true;
            ring.Definition.FramesPerEmission = 58;
            library.AddGenerator(shared, "mar1", ring);
            library.AddGenerator(shared, "tama", Generator("tama", 70));
            var trigger = new DoorEffectTrigger(new Dictionary<string, string> { ["_0g1"] = FirstStream, ["_0g8"] = "d_ho/door/_0g8" });
            return (new ZoneRoutinePlayer(library), trigger, ring);
        }

        private static void RunDoors(ZoneRoutinePlayer player, DoorEmitters emitters, int frames)
        {
            for (int i = 0; i < frames; i++)
            {
                player.Update(1f, (t, door) => emitters.Get(t, door), null);
                foreach (var e in emitters.All.ToList()) e.Update(1f, new ZoneParticleFrame(Vector3.Zero, 0.5f, Vector3.One));
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void SharedDoorEffect_PlaysOnTheDoorThatStartsIt_AndAnotherDoorLeavesItAlone(bool openOnArrival)
        {
            var (player, trigger, ring) = Streams();
            var emitters = new DoorEmitters();
            if (!openOnArrival)
            {
                trigger.Observe("_0g8", 8, open: false, player);
                RunDoors(player, emitters, 3);
                Assert.Empty(emitters.Get(ring, 8).Particles);
            }
            trigger.Observe("_0g8", 8, open: true, player);
            RunDoors(player, emitters, 200);
            Assert.NotEmpty(emitters.Get(ring, 8).Particles);
            Assert.Equal(1, player.RunningCount);

            // The first door, whose directory holds the ring, comes into view closed: its ki0s kills its own only.
            trigger.Observe("_0g1", 1, open: false, player);
            RunDoors(player, emitters, 200);
            Assert.NotEmpty(emitters.Get(ring, 8).Particles);
            Assert.Empty(emitters.Get(ring, 1).Particles);
            Assert.Equal(1, player.RunningCount);

            // Closing stops the auto-running ring; its last particles live out their 100 frames.
            trigger.Observe("_0g8", 8, open: false, player);
            RunDoors(player, emitters, 10);
            Assert.NotEmpty(emitters.Get(ring, 8).Particles);
            RunDoors(player, emitters, 100);
            Assert.Empty(emitters.Get(ring, 8).Particles);
            Assert.Equal(0, player.RunningCount);
        }

        /// <summary>A door generator's child (zones 63, 258, 259, 262, 265) is that door's own too, and is handed to the renderer to bind and advance.</summary>
        [Fact]
        public void DoorEmitters_HandOverEachDoorsChildren_WithTheirParent()
        {
            var parent = Generator("prnt", 100);
            var child = Generator("chld", 100);
            parent.Children["chld"] = child;
            child.Children["prnt"] = parent; // a cycle ends
            var made = new List<(ZoneEmitterTemplate, ZoneParticleEmitter)>();
            var emitters = new DoorEmitters((template, emitter) => made.Add((template, emitter)));

            var first = emitters.Get(parent, 1);
            Assert.Equal(new[] { (parent, first), (child, emitters.Get(child, 1)) }, made);
            Assert.Same(emitters.Get(child, 1), first.ChildResolver!(child));
            Assert.NotSame(emitters.Get(child, 1), emitters.Get(child, 2));
            Assert.Equal(4, made.Count);
            Assert.Equal(2, emitters.Of(child).Count);

            // Being made as a child does not count as the child's own start.
            Assert.True(emitters.FirstAutoStart(child, 1));
            Assert.False(emitters.FirstAutoStart(child, 1));
            emitters.Clear();
            Assert.True(emitters.FirstAutoStart(child, 1));
        }

        /// <summary>
        /// Newton Movalpolos' <c>_0cc</c>, shortened: <c>into</c> lights a placed light only <c>clos</c> puts out. The zone
        /// shown again with the door closed meanwhile plays <c>intc</c>, and the light is out as on a first arrival.
        /// </summary>
        [Fact]
        public void PlacedDoorLight_IsOut_WhenTheDoorClosedWhileTheZoneWasNotShown()
        {
            const string door = "z/door/_0cc";
            var library = new ZoneRoutineLibrary();
            library.AddRoutine(door, Routine("into", 1, Cmd(0x02, 0, "09b2")), byName: false);
            library.AddRoutine(door, Routine("clos", 1, Cmd(0x1E, 0, "09b2")), byName: false);
            library.AddRoutine(door, Routine("intc", 1, Cmd(0x02, 0, "re09")), byName: false);
            var templates = new[] { "09b2", "re09" }.ToDictionary(id => id, id => Generator(id, 0));
            foreach (var (id, template) in templates) library.AddGenerator(door, id, template);
            var placed = templates.Values.ToDictionary(t => t, t => new ZoneParticleEmitter(t));
            var player = new ZoneRoutinePlayer(library);
            var trigger = new DoorEffectTrigger(new Dictionary<string, string> { ["_0cc"] = door });
            var emitters = new DoorEmitters();
            void Run()
            {
                for (int i = 0; i < 3; i++)
                {
                    player.Update(1f, (t, _) => { emitters.AddPlaced(placed[t], 9); return placed[t]; }, null);
                    foreach (var e in placed.Values) e.Update(1f, new ZoneParticleFrame(Vector3.Zero, 0.5f, Vector3.One));
                }
            }

            trigger.Observe("_0cc", 9, open: true, player);
            Run();
            Assert.NotEmpty(placed[templates["09b2"]].Particles);

            trigger.Reset();
            player.EndDoors();
            emitters.Clear();
            trigger.Observe("_0cc", 9, open: false, player);
            Run();
            Assert.Empty(placed[templates["09b2"]].Particles);
            Assert.NotEmpty(placed[templates["re09"]].Particles);

            // The zone's own auto-running ones go on.
            var fire = Generator("fire", 0);
            fire.Definition.AutoRun = true;
            var burning = new ZoneParticleEmitter(fire);
            burning.Update(1f, new ZoneParticleFrame(Vector3.Zero, 0.5f, Vector3.One));
            emitters.AddPlaced(burning, 9);
            emitters.Clear();
            Assert.NotEmpty(burning.Particles);
        }

        /// <summary>
        /// Alzadaal's <c>_20t</c>, shortened (#1577): a door that goes out of range and comes back lights its never-expiring
        /// orbs again, once, for the state it is in now. Another door in range is left alone.
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void DoorBackInRange_IsFirstSeenAgain(bool openOnReturn)
        {
            var library = new ZoneRoutineLibrary();
            var orb = Generator("g000", 0);
            foreach (string door in new[] { "z/door/_20t", "z/door/_20u" })
            {
                library.AddRoutine(door, Routine("intc", 1, Cmd(0x02, 0, "g000"), Cmd(0x73, 0, "loop")), byName: false);
                library.AddRoutine(door, Routine("into", 1, Cmd(0x1E, 0, "g000")), byName: false);
                library.AddRoutine(door, Routine("loop", 60, Cmd(0x02, 60, "g000")), byName: false);
                library.AddGenerator(door, "g000", orb);
            }
            var player = new ZoneRoutinePlayer(library);
            var emitters = new DoorEmitters();
            var trigger = new DoorEffectTrigger(new Dictionary<string, string> { ["_20t"] = "z/door/_20t", ["_20u"] = "z/door/_20u" });
            var world = new WorldState();
            var returned = new List<uint>();
            void Arrive(uint id, string door, bool open) => world.UpsertEntity(new WorldEntity(id, (ushort)id, EntityType.Door)
            {
                TransportId = door,
                AnimationState = open ? ZoneDoors.StatusOpen : ZoneDoors.StatusClosed
            });
            void Run(int frames)
            {
                for (int i = 0; i < frames; i++)
                {
                    trigger.Update(world, player, id => { returned.Add(id); player.EndDoor(id); emitters.Clear(id); });
                    RunDoors(player, emitters, 1);
                }
            }

            Arrive(8, "_20t", open: false);
            Arrive(9, "_20u", open: false);
            Run(5);
            var first = emitters.Get(orb, 8);
            var other = emitters.Get(orb, 9);
            Assert.Single(first.Particles);
            Assert.Empty(returned);
            Assert.Equal(2, player.RunningCount);

            world.RemoveEntity(8);
            Run(5);
            Assert.Empty(returned);

            Arrive(8, "_20t", openOnReturn);
            Run(5);
            Assert.Equal(new[] { 8u }, returned);
            Assert.NotSame(first, emitters.Get(orb, 8));
            Assert.Equal(openOnReturn ? 0 : 1, emitters.Get(orb, 8).Particles.Count);
            Assert.Equal(2, emitters.Of(orb).Count);
            Assert.Equal(openOnReturn ? 1 : 2, player.RunningCount);
            Assert.Same(other, emitters.Get(orb, 9));
            Assert.Single(other.Particles);
        }

        /// <summary>A door an event opens in the frame it comes back still plays <c>into</c>: the event's run goes with what the door ran before (#1577).</summary>
        [Fact]
        public void DoorBackInRange_PlaysItsState_WhenAnEventNamedItsRoutineFirst()
        {
            var (player, trigger, ring) = Streams();
            var emitters = new DoorEmitters();
            var world = new WorldState();
            void Arrive(byte status) => world.UpsertEntity(new WorldEntity(8, 8, EntityType.Door) { TransportId = "_0g8", AnimationState = status });
            void Update()
            {
                trigger.Update(world, player, id => { player.EndDoor(id); emitters.Clear(id); });
                RunDoors(player, emitters, 3);
            }
            Arrive(ZoneDoors.StatusClosed);
            Update();
            world.RemoveEntity(8);
            Update();

            Arrive(ZoneDoors.StatusOpen);
            Assert.True(trigger.Play("_0g8", 8, "open", player));
            Update();
            Assert.NotEmpty(emitters.Get(ring, 8).Particles);
            Assert.True(player.IsPlaying("lpa1"));
        }

        /// <summary>A door that starts over puts out the placed light it named last and drops its own emitters, not another door's (#1577).</summary>
        [Fact]
        public void DoorEmitters_ClearOneDoor_LeavesTheOthers()
        {
            var attached = Generator("g000", 0);
            var emitters = new DoorEmitters();
            ZoneParticleEmitter Lit(ZoneParticleEmitter emitter)
            {
                emitter.Trigger(0, 0);
                emitter.Update(1f, new ZoneParticleFrame(Vector3.Zero, 0.5f, Vector3.One));
                return emitter;
            }
            var mine = Lit(new ZoneParticleEmitter(Generator("09b2", 0)));
            var theirs = Lit(new ZoneParticleEmitter(Generator("10b2", 0)));
            emitters.AddPlaced(mine, 1);
            emitters.AddPlaced(theirs, 1);
            emitters.AddPlaced(theirs, 2);
            var own = emitters.Get(attached, 1);
            var others = emitters.Get(attached, 2);
            Assert.True(emitters.FirstAutoStart(attached, 1));
            Assert.True(emitters.FirstAutoStart(attached, 2));

            var removed = new List<ZoneParticleEmitter>();
            emitters.Clear(1, removed.Add);
            Assert.Equal(new[] { own }, removed);
            Assert.Equal(new[] { others }, emitters.Of(attached));
            Assert.Empty(mine.Particles);
            Assert.NotEmpty(theirs.Particles);
            Assert.True(emitters.FirstAutoStart(attached, 1));
            Assert.False(emitters.FirstAutoStart(attached, 2));
        }

        [Fact]
        public void DoorSound_IsStartedAndStoppedOnItsDoor()
        {
            var (player, trigger, _) = Streams();
            var emitters = new DoorEmitters();
            var sounds = new List<(string, uint, bool)>();
            // se01 has no emitter: the audio side plays it.
            player.GeneratorWithoutEmitterStarted += (dir, id, actors) => sounds.Add((dir + "/" + id, actors.CasterServerId, true));
            player.GeneratorWithoutEmitterStopped += (dir, id, actors) => sounds.Add((dir + "/" + id, actors.CasterServerId, false));
            trigger.Observe("_0g8", 8, open: true, player);
            RunDoors(player, emitters, 5);
            trigger.Observe("_0g8", 8, open: false, player);
            RunDoors(player, emitters, 5);
            Assert.Equal(new[] { (FirstStream + "/snwg/se01", 8u, true), (FirstStream + "/snwg/se01", 8u, false) }, sounds);
        }

        /// <summary>A Promyvion with its 11 streams open is 11 runs of nine routines at once; the limit is only for routines that start each other.</summary>
        [Fact]
        public void EveryStreamOpenAtOnce_FitsTheRunLimit_AndMoreAreRefused()
        {
            var library = new ZoneRoutineLibrary();
            var parts = Enumerable.Range(1, 8).Select(i => "lpa" + i).ToArray();
            library.AddRoutine("z/door/_001", Routine("into", 100, parts.Select(p => Cmd(0x73, 0, p)).Append(Cmd(0x02, 100, "g001")).Append(Cmd(0x02, 0, "g001")).ToArray()), byName: false);
            foreach (string part in parts) library.AddRoutine("z/door/_001", Routine(part, 70, Cmd(0x02, 70, "g001")), byName: false);
            var player = new ZoneRoutinePlayer(library);
            void Open(uint door) => player.PlayAt("z/door/_001", "into", new ZoneRoutineActors(door, door));
            for (uint door = 1; door <= 11; door++) Open(door);
            player.Update(1f, (_, _) => null, null);
            Assert.Equal(99, player.RunningCount);

            for (uint door = 12; door <= 60; door++) Open(door);
            player.Update(1f, (_, _) => null, null);
            Assert.Equal(ZoneRoutinePlayer.MaxRunning, player.RunningCount);
        }

        [Fact]
        public void EndDoors_DropsTheDoorsRuns_NotTheNamedOnes()
        {
            var library = new ZoneRoutineLibrary();
            library.AddRoutine("z/effe/a", Routine("glow", 100, Cmd(0x02, 100, "g001"), Cmd(0x02, 0, "g001")));
            library.AddRoutine("z/door/_001", Routine("open", 100, Cmd(0x02, 100, "g001"), Cmd(0x02, 0, "g001")), byName: false);
            var player = new ZoneRoutinePlayer(library);
            player.Play("glow");
            player.PlayAt("z/door/_001", "open", new ZoneRoutineActors(1, 1));
            Assert.Equal(2, player.RunningCount);
            player.EndDoors();
            Assert.Equal(1, player.RunningCount);
            Assert.True(player.IsPlaying("glow"));
        }

        [Fact]
        public void SharedLookup_IsOnlyForDoors_AndTakesTheNearest()
        {
            var library = new ZoneRoutineLibrary();
            library.AddRoutine("z/effe/a", Routine("far", 1, Cmd(0x03, 0, "x")));
            library.AddRoutine("z/door/_001/fx", Routine("near", 1, Cmd(0x03, 0, "x")), byName: false);
            library.AddRoutine("z/effe/a", Routine("near", 2, Cmd(0x03, 0, "x")));
            Assert.True(library.TryResolveRoutine("z/door/_002", "near", out string dir, out _));
            Assert.Equal("z/door/_001/fx", dir);
            Assert.True(library.TryResolveRoutine("z/door/_002", "far", out dir, out _));
            Assert.Equal("z/effe/a", dir);
            Assert.False(library.TryResolveRoutine("z/effe/b", "far", out _, out _));
            Assert.False(library.TryResolveRoutine("z/door/_002", "none", out _, out _));
        }

        /// <summary>Routine commands pad a three-letter name with a space (Castle Oztroja's <c>"kem "</c>); section names carry none (#1533).</summary>
        [Fact]
        public void PaddedReference_NamesTheTrimmedGenerator()
        {
            Assert.Equal("kem", Assert.Single(Routine("on", 1, Cmd(0x02, 0, "kem ")).Commands, c => c.Kind == SceneCommandKind.SpawnGenerator).Reference);
        }

        /// <summary>Castle Oztroja's torch light <c>dr1f</c> auto-runs and is only faded, never started: it comes up, as on retail (#1533).</summary>
        [Fact]
        public void AutoRunningLight_ThatIsOnlyFaded_ComesUp()
        {
            byte[] fade = new byte[20];
            EffectRoutineBuilder.Command(0x6F, 0, 40, "dr1f").AsSpan(0, 12).CopyTo(fade);
            fade[1] = 5;
            System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(fade.AsSpan(16), 1f);
            var library = new ZoneRoutineLibrary();
            library.AddRoutine("z/a", Routine("splc", 40, fade));
            var light = Generator("dr1f", 0);
            light.Definition.AutoRun = true;
            light.Definition.Setup!.LinkedDataType = ParticleLinkedDataType.PointLight;
            light.Definition.Initializers.Add(new ParticleOpcode(0x58, 0, new[] { 16f, 20f, 0f, -1f }.Select(BitConverter.SingleToUInt32Bits).ToArray()));
            library.AddGenerator("z/a", "dr1f", light);
            var emitter = new ZoneParticleEmitter(light);
            var player = new ZoneRoutinePlayer(library);
            void Run()
            {
                for (int i = 0; i < 60; i++)
                {
                    player.Update(1f, _ => emitter);
                    emitter.Update(1f, new ZoneParticleFrame(Vector3.Zero, 0.5f, Vector3.One));
                }
            }
            Run();
            Assert.Equal(0f, Assert.Single(emitter.Particles).LightThetaMultiplier);
            player.Play("splc");
            Run();
            Assert.Equal(1f, Assert.Single(emitter.Particles).LightThetaMultiplier);
        }

        [Theory]
        [InlineData(-1f, 0f, ParticleLinkedDataType.PointLight, true)]
        [InlineData(0f, -1f, ParticleLinkedDataType.PointLight, true)]
        [InlineData(0f, 0f, ParticleLinkedDataType.PointLight, false)]
        [InlineData(-1f, -1f, ParticleLinkedDataType.StaticMesh, false)]
        public void DrivenPointLight_IsOneThatStartsDark(float range, float brightness, ParticleLinkedDataType type, bool driven)
        {
            var light = Generator("f001", 0).Definition;
            light.Setup!.LinkedDataType = type;
            light.Initializers.Add(new ParticleOpcode(0x58, 0, new[] { 16f, 20f, range, brightness }.Select(BitConverter.SingleToUInt32Bits).ToArray()));
            Assert.Equal(driven, light.IsDrivenPointLight);
        }

        /// <summary>Ops 0x6F and 0x70: Promyvion's <c>ws08</c> brings a light up from dark, <c>wk08</c> puts it out, and it lights again.</summary>
        [Fact]
        public void LightFade_BringsTheLightUp_AndPutsItOut()
        {
            byte[] Fade(ushort frames, float target, byte op = 0x6F)
            {
                byte[] cmd = new byte[20];
                EffectRoutineBuilder.Command(op, 0, frames, "f001").AsSpan(0, 12).CopyTo(cmd);
                cmd[1] = 5;
                System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(cmd.AsSpan(16), target);
                return cmd;
            }
            var library = new ZoneRoutineLibrary();
            library.AddRoutine("z/a", Routine("ws08", 40, Cmd(0x02, 0, "f001"), Fade(5, 1f, op: 0x70), Fade(40, 1f)));
            library.AddRoutine("z/a", Routine("wk08", 200, Fade(200, 0f)));
            Assert.True(library.Find("wk08")[0].Routine.HasEffects); // the fade alone makes it a routine to play
            var light = Generator("f001", 0);
            light.Definition.Setup!.LinkedDataType = ParticleLinkedDataType.PointLight;
            // Range 16, brightness 20, both multipliers dark (-1) until a routine brings them up.
            light.Definition.Initializers.Add(new ParticleOpcode(0x58, 0, new[] { 16f, 20f, -1f, -1f }.Select(BitConverter.SingleToUInt32Bits).ToArray()));
            library.AddGenerator("z/a", "f001", light);
            var emitter = new ZoneParticleEmitter(light);
            var player = new ZoneRoutinePlayer(library);
            void Run(int frames)
            {
                for (int i = 0; i < frames; i++)
                {
                    player.Update(1f, _ => emitter);
                    emitter.Update(1f, new ZoneParticleFrame(Vector3.Zero, 0.5f, Vector3.One));
                }
            }
            Run(60);
            Assert.Empty(emitter.Particles);
            for (int pass = 0; pass < 2; pass++)
            {
                player.Play("ws08");
                Run(20);
                var lit = Assert.Single(emitter.Particles);
                Assert.Equal(0.5f, lit.LightThetaMultiplier, 2);
                Assert.Equal(1f, lit.LightRangeMultiplier);
                Run(30);
                Assert.Equal(1f, lit.LightThetaMultiplier);
                Assert.Same(lit, Assert.Single(emitter.Particles));
                player.Play("wk08");
                Run(100);
                Assert.Equal(0.5f, lit.LightThetaMultiplier, 2);
                Run(110);
                Assert.Equal(0f, lit.LightThetaMultiplier);
                Assert.Equal(1f, lit.LightRangeMultiplier);
            }
        }

        /// <summary>
        /// An auto-running light a routine also starts is as authored from then on, whatever fades it and in whichever order:
        /// Promyvion-Mea's and -Vahzl's arch (its particle lasts) and Bibiki Bay's lamps (renewed every 20 frames) stay dark
        /// on retail (#1476).
        /// </summary>
        [Theory]
        [InlineData(0, -1f, 0f)]
        [InlineData(20, -1f, 0f)]
        [InlineData(0, 0f, 1f)]
        public void AutoRunningLight_ThatIsAlsoStarted_StaysAsAuthored(int life, float authored, float expected)
        {
            var light = Generator("f001", (ushort)life);
            light.Definition.AutoRun = true;
            light.Definition.ContinuousSingleton = life > 0;
            light.Definition.FramesPerEmission = 1;
            light.Definition.Setup!.LinkedDataType = ParticleLinkedDataType.PointLight;
            light.Definition.Initializers.Add(new ParticleOpcode(0x58, 0, new[] { 16f, 20f, authored, authored }.Select(BitConverter.SingleToUInt32Bits).ToArray()));
            var emitter = new ZoneParticleEmitter(light);
            void ExpectAfter(int frames, float multiplier)
            {
                emitter.Update(frames, new ZoneParticleFrame(Vector3.Zero, 0.5f, Vector3.One));
                var particle = Assert.Single(emitter.Particles);
                Assert.Equal((multiplier, multiplier), (particle.LightThetaMultiplier, particle.LightRangeMultiplier));
            }
            void Fade(float target)
            {
                emitter.FadeLight(target, 5);
                emitter.FadeLightRange(target, 5);
            }
            // Faded before any start, it moves; the start puts it back.
            Fade(1f - expected);
            ExpectAfter(10, 1f - expected);
            emitter.Trigger(0, 0);
            ExpectAfter(10, expected);
            Fade(1f - expected);
            ExpectAfter(10, expected);
            // Killed and started again, it is there again.
            emitter.Kill();
            emitter.Trigger(0, 0);
            Fade(1f - expected);
            ExpectAfter(10, expected);
        }

        [Fact]
        public void StopGenerator_EndsTheEmission_AndLeavesTheParticles()
        {
            var library = new ZoneRoutineLibrary();
            library.AddRoutine("z/a", Routine("go", 0, EffectRoutineBuilder.Command(0x02, 0, 200, "g001")));
            library.AddRoutine("z/a", Routine("halt", 0, Cmd(0x2D, 0, "g001")));
            var template = Generator("g001", 500);
            template.Definition.FramesPerEmission = 5;
            library.AddGenerator("z/a", "g001", template);
            var emitter = new ZoneParticleEmitter(template);
            var player = new ZoneRoutinePlayer(library);
            void Run(int frames)
            {
                for (int i = 0; i < frames; i++)
                {
                    player.Update(1f, _ => emitter);
                    emitter.Update(1f, new ZoneParticleFrame(Vector3.Zero, 0.5f, Vector3.One));
                }
            }
            player.Play("go");
            Run(20);
            int live = emitter.Particles.Count;
            Assert.True(live > 1);
            player.Play("halt");
            Run(20);
            Assert.Equal(live, emitter.Particles.Count);
        }

        /// <summary>
        /// An event's 0x2D naming a door's open (Mamook's doors, #233) takes its length from the door, not from a zone
        /// routine of that name, so 0x54 waits while the door moves.
        /// </summary>
        [Fact]
        public void ZoneScheduler_OnADoor_TakesTheDoorsLength()
        {
            var parser = new Gordian.Core.Network.PacketParser(new Gordian.Core.Config.SessionProfile(), (_, _) => System.Threading.Tasks.Task.CompletedTask);
            var controller = new Gordian.Engine.Events.EventDialogController();
            controller.Attach(parser.Progression, parser.ProgressionModule, parser.World, parser.LocalPlayer, new Gordian.Engine.Ui.StockUiChat(),
                new Gordian.Engine.Ui.StockUiMenuController(), () => "Cybin");
            parser.World.UpsertEntity(new WorldEntity(0x01118123, 0x123, EntityType.Door) { TransportId = "_ij0" });
            parser.World.UpsertEntity(new WorldEntity(0x01118124, 0x124, EntityType.Npc));
            var zoneFrames = Gordian.Engine.Events.EventDialogController.ZoneRoutineFrames;
            var doorFrames = Gordian.Engine.Events.EventDialogController.DoorRoutineFrames;
            try
            {
                Gordian.Engine.Events.EventDialogController.ZoneRoutineFrames = (_, _) => 7;
                Gordian.Engine.Events.EventDialogController.DoorRoutineFrames = (_, door, routine) => door == "_ij0" && routine == "open" ? 45 : 0;
                var host = (Gordian.Engine.Events.IEventVmHost)controller;
                Assert.Equal(45, host.StartZoneScheduler("open", 0x01118123, 0x01118123));
                Assert.Equal(7, host.StartZoneScheduler("open", 0x01118124, 0x01118124)); // not a door
                Assert.Equal(7, host.StartZoneScheduler("sc00", 0x01118123, 0x01118123)); // not a door routine
            }
            finally
            {
                Gordian.Engine.Events.EventDialogController.ZoneRoutineFrames = zoneFrames;
                Gordian.Engine.Events.EventDialogController.DoorRoutineFrames = doorFrames;
            }
        }

        /// <summary>An event's zone scheduler plays in the zone the scene shows (an event zone), a server's in the current zone.</summary>
        [Fact]
        public void EventZoneScheduler_GoesToTheSceneZone()
        {
            var world = new WorldState { CurrentZoneId = 14 };
            world.EventZoneId = 241;
            world.PostMapScheduler("kaks", 1, 1, stop: false, sceneZone: true);
            world.PostMapScheduler("1pa1", 0, 0);
            var scene = new List<MapSchedulerRequest>();
            world.TakeMapSchedulers(241, scene);
            Assert.Equal("kaks", Assert.Single(scene).Routine);
            var current = new List<MapSchedulerRequest>();
            world.TakeMapSchedulers(14, current);
            Assert.Equal("1pa1", Assert.Single(current).Routine);
        }

        // ── retail zone DATs ─────────────────────────────────────────────────────

        private static ZoneGeometry? LoadZone(int zoneId)
        {
            RetailData.SkipIfMissing();
            var rm = new ResourceManager(GameDirectory);
            rm.InitializeFileTable();
            return rm.TryLoadZone(zoneId, out var zone, out _) ? zone : null;
        }

        /// <summary>
        /// Phanauet Channel (zone 1): the cloudy-weather birds' spawn points wbi0-wbi6 (TargetActorSourceFacing, zone
        /// positions 45 yalms over the river) are zone emitters under their weather, with the weighted-mesh bird tbi1 as a
        /// child (#121).
        /// </summary>
        [Fact]
        public void Phanauet_WeatherBirds_AreZonePlacedWeatherEmitters()
        {
            if (LoadZone(1) is not { } zone) return;
            var birds = zone.EffectLayers.Where(l => l.Emitter != null && l.Name.StartsWith("wbi", StringComparison.Ordinal) && l.WeatherIds.Contains("clod")).ToList();
            Assert.Equal(7, birds.Count);
            Assert.All(birds, b => Assert.False(b.IsActorAttached));
            Assert.Contains(birds, b => Vector3.Distance(b.Emitter!.RawBasePosition, new Vector3(-176.7f, -45f, -256.4f)) < 0.1f);
            // The fireflies hota/htr* too.
            Assert.Contains(zone.EffectLayers, l => l.Name == "htr1" && l.Emitter != null && !l.IsActorAttached);
            // The divers dw01-dw03 follow the dive path tbi1 (a 12-yalm circle) with the height curve psy2.
            var diver = Assert.Single(zone.EffectLayers, l => l.Name == "dw01" && l.WeatherIds.Contains("clod") && l.Emitter != null);
            Assert.Equal(7, diver.Emitter!.PointLists.Values.Single().Length);
        }

        /// <summary>
        /// The zone an event opens with 0x34 holds the routines its 0x2D names that the event's own zone lacks (#233): the
        /// cutscene stage zone 541 (file 641, <c>e_cr</c>) that zone 14's event 50 and Pso'Xja's event 2 open loads as a zone and
        /// has them; so does 540 (file 640), which Lower Delkfutt's Tower's event 36 opens.
        /// </summary>
        [Fact]
        public void EventZones_HoldTheRoutinesTheirEventsName()
        {
            if (LoadZone(541) is not { } stage) return;
            // sc21-sc41 / kc21-kc41, which the event names too, are in no stage zone 540-546 (nor, per the file scan, anywhere).
            foreach (string routine in new[] { "sc11", "kaks", "kaki", "kc11", "4aks", "lop6" }) Assert.NotEmpty(stage.MapRoutines.Find(routine));
            if (LoadZone(14) is { } hall) Assert.Empty(hall.MapRoutines.Find("kaks"));
            // Windurst Woods 588 opens 192 for its skai.
            if (LoadZone(192) is { } ruins) Assert.NotEmpty(ruins.MapRoutines.Find("skai"));
            // Lower Delkfutt's Tower 36 (the Crystal Line scene) opens 540 for its main / gass / del1 / del2.
            if (LoadZone(540) is { } line) foreach (string routine in new[] { "main", "gass", "del1", "del2" }) Assert.NotEmpty(line.MapRoutines.Find(routine));
        }

        /// <summary>
        /// Every memory stream of the four Promyvions finds the routines it shares with the first one, and its light's
        /// closing fade (#1476).
        /// </summary>
        [Theory]
        [InlineData(16)]
        [InlineData(18)]
        [InlineData(20)]
        [InlineData(22)]
        public void Promyvion_EveryStream_FindsTheSharedEffect(int zoneId)
        {
            if (LoadZone(zoneId) is not { } zone) return;
            var streams = zone.DoorDirectories.Where(d => zone.MapRoutines.TryGetRoutine(d.Value, "open", out var open) &&
                open.Commands.Any(c => c.Reference == "ws0s")).ToList();
            Assert.Equal(11, streams.Count);
            foreach (var (door, directory) in streams)
            {
                // The effect rides the door's placement, and the arch over it takes the stream's light though it opts out of
                // the lasting ones (+0x46 bit 0).
                var place = Assert.Single(zone.Placements, p => p.BlockId == door);
                var arch = zone.Placements.First(p => p.MeshId.StartsWith("_ut_jene01", StringComparison.Ordinal) && Vector3.Distance(p.Position, place.Position) < 1f);
                Assert.True(arch.NoPointLights);
                int slot = Assert.Single(arch.PointLightSlots!);
                Assert.Contains(zone.MeshGroups, g => g.Name.StartsWith("_ut_jene01", StringComparison.Ordinal) && g.PointLightSlots.Contains(slot));
                foreach (string state in new[] { "into", "intc", "open", "clos" })
                {
                    Assert.True(zone.MapRoutines.TryGetRoutine(directory, state, out var routine));
                    foreach (var command in routine.Commands.Where(c => c.Kind == SceneCommandKind.StartRoutine))
                    {
                        Assert.True(zone.MapRoutines.TryResolveRoutine(directory, command.Reference, out string dir, out _), $"{door} {state} -> {command.Reference}");
                        if (command.Reference != "ws0s") continue;
                        // Six of the nine draw meshes only the shared effects DAT holds (eis2, ei31, asi1, hi21).
                        foreach (string id in new[] { "mar1", "tama", "mawa", "krb1", "kra1", "sen1", "sen2", "nuzu", "nsen" })
                        {
                            Assert.True(zone.MapRoutines.TryResolveGenerator(dir, id, out _), $"{door} {id}");
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Castle Oztroja's torch stands (zone 151, #1533): the flames' padded names resolve, and the walls and the door by
        /// them, which take no lasting light, take the light the stands' routines bring up.
        /// </summary>
        [Fact]
        public void Oztroja_TorchStands_FindTheirFlames_AndLightTheWalls()
        {
            if (LoadZone(151) is not { } zone) return;
            foreach (string door in new[] { "_47j", "_47k" })
            {
                string directory = zone.DoorDirectories[door] + "/eva3";
                foreach (string id in new[] { "kem", "hs", "hi", "fg", "dr1f" })
                {
                    Assert.True(zone.MapRoutines.TryResolveGenerator(directory, id, out _), $"{door} {id}");
                }
                var flames = zone.MapRoutines.TryGetRoutine(directory, "evc1", out var routine) ? routine.Commands.Select(c => c.Reference).ToList() : new List<string>();
                Assert.Contains("kem", flames);
            }
            int driven = zone.PointLightIds.IndexOf("dr1f");
            var wall = zone.Placements.First(p => p.MeshId == "co_rob_rm12b");
            Assert.True(wall.InteriorLightsOnly);
            var lit = zone.MeshGroups.Where(g => g.PointLightSlots.Contains(driven)).ToList();
            Assert.NotEmpty(lit);
            Assert.All(lit, g => Assert.Equal(new[] { driven }, g.PointLightSlots));
            Assert.All(zone.DoorLeaves["_472"].SelectMany(l => l.Submeshes), g => Assert.Contains(driven, g.PointLightSlots));
        }

        /// <summary>
        /// Alzadaal Undersea Ruins (zone 72): the door _20t's effect routines are reachable by its directory, its idle
        /// meshes g000-g009 ride the door (ZoneActor0xA), and a map scheduler's name does not start them (#227, #232).
        /// </summary>
        [Fact]
        public void Alzadaal_DoorEffects_RideTheDoor()
        {
            if (LoadZone(72) is not { } zone) return;
            Assert.Equal("d_at/door/_20t", zone.DoorDirectories["_20t"]);
            Assert.DoesNotContain(zone.MapRoutines.Find("stat"), found => found.Directory.Contains("/door/", StringComparison.Ordinal));
            Assert.True(zone.MapRoutines.TryResolveRoutine("d_at/door/_20t", "stat", out string statDir, out var stat));
            Assert.Equal("d_at/door/_20t/door", statDir);
            Assert.Equal(200, stat.TotalFrames);
            var g000 = zone.EffectLayers.Where(l => l.Name == "g000" && l.OwnerDoorId == "_20t").ToList();
            Assert.Single(g000);
            Assert.True(g000[0].IsActorAttached);
            Assert.Equal(ParticleAttachType.ZoneActor0xA, g000[0].AttachType);
            Assert.True(zone.MapRoutines.TryResolveGenerator("d_at/door/_20t/door", "g000", out var template));
            Assert.Same(g000[0].Emitter, template);
            // The portals still answer to their names.
            Assert.Single(zone.MapRoutines.Find("1pa1"));
        }

        /// <summary>
        /// The birds' spawners follow their point list (0x54 / 0x34, round 1 E1): Phanauet Channel's and Carpenters'
        /// Landing's <c>wbi0</c> circle about 40 yalms around their base instead of hovering, and face along the circle.
        /// </summary>
        /// <summary>
        /// The zone birds on <c>line</c> / <c>lin1</c> / <c>lin2</c> paths (#336 part 1): East Ronfaure's pigeons <c>hato</c>,
        /// Valkurm Dunes' ducks <c>kamo</c>, Batallia Downs' eagles <c>was1</c> fly the point list their init 0x54 names, from
        /// its first point to its last over their life, never more than a yalm off it.
        /// </summary>
        [Theory]
        [InlineData(101, "hato")]
        [InlineData(103, "kamo")]
        [InlineData(84, "was1")]
        public void ZoneBirds_FlyTheirLinePath(int zoneId, string generator)
        {
            if (LoadZone(zoneId) is not { } zone) return;
            // The ducks' mesh kamo was read as a sky mesh, which dropped every kamo generator, until #336 part 1.
            var template = zone.EffectLayers.First(l => l.Name == generator && l.Emitter is { PointLists.Count: > 0 }).Emitter!;
            var path = template.PointLists.Values.Single();
            var emitter = new ZoneParticleEmitter(template);
            var frame = new ZoneParticleFrame(template.RawBasePosition, 0.5f, Vector3.One);
            emitter.Trigger(0, 1);
            emitter.Update(1f, frame);
            var bird = emitter.Particles.First();
            var origin = bird.WorldPosition - bird.Position;
            float pathLength = 0f;
            for (int i = 1; i < path.Length; i++) pathLength += Vector3.Distance(path[i - 1], path[i]);
            float worst = 0f, travelled = 0f;
            var last = bird.WorldPosition;
            for (int i = 0; i < 20000 && emitter.Particles.Contains(bird); i++)
            {
                emitter.Update(1f, frame);
                float nearest = float.MaxValue;
                for (int k = 1; k < path.Length; k++) nearest = MathF.Min(nearest, DistanceToSegment(bird.WorldPosition - origin, path[k - 1], path[k]));
                worst = MathF.Max(worst, nearest);
                travelled += Vector3.Distance(last, bird.WorldPosition);
                last = bird.WorldPosition;
            }
            Assert.True(worst < 1f, $"{generator} strays {worst:F2} yalms off its {path.Length}-point path");
            Assert.True(travelled > pathLength * 0.8f, $"{generator} flew {travelled:F1} of its {pathLength:F1}-yalm path");
        }

        private static float DistanceToSegment(Vector3 p, Vector3 a, Vector3 b)
        {
            var ab = b - a;
            float t = ab.LengthSquared() > 0f ? Math.Clamp(Vector3.Dot(p - a, ab) / ab.LengthSquared(), 0f, 1f) : 0f;
            return Vector3.Distance(p, a + ab * t);
        }

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        public void WeatherBirds_CircleAlongTheirPath(int zoneId)
        {
            if (LoadZone(zoneId) is not { } zone) return;
            var layer = zone.EffectLayers.First(l => l.Name == "wbi0" && l.WeatherIds.Contains("clod") && l.Emitter != null);
            Assert.True(layer.Emitter!.PointLists.Values.Single().Length == 7);
            // The path alone: the clock curve (op 0x17) would make the first bird a matter of chance.
            layer.Emitter!.EmissionClockCurve = null;
            var emitter = new ZoneParticleEmitter(layer.Emitter!);
            var basePos = layer.Emitter!.RawBasePosition;
            var frame = new ZoneParticleFrame(basePos, 0.5f, Vector3.One);
            emitter.Update(1f, frame);
            var bird = Assert.Single(emitter.Particles);
            emitter.Update(1f, frame);
            var min = bird.WorldPosition;
            var max = min;
            float travelled = 0f;
            var last = min;
            for (int i = 0; i < 3000; i++)
            {
                emitter.Update(1f, frame);
                travelled += Vector3.Distance(last, bird.WorldPosition);
                last = bird.WorldPosition;
                min = Vector3.Min(min, last);
                max = Vector3.Max(max, last);
            }
            // Across the ~40-yalm circle in the horizontal plane (X and Z), level in height.
            Assert.InRange(max.X - min.X, 70f, 90f);
            Assert.InRange(max.Z - min.Z, 70f, 90f);
            Assert.True(max.Y - min.Y < 1f, $"height spread {max.Y - min.Y:F2}");
            Assert.True(travelled > 150f, $"travelled {travelled:F1}");
            Assert.True(bird.LastMovement.LengthSquared() > 0f);
        }
            /// <summary>
        /// Section 1 op 0x17 scales each emission by a curve over the day (round 2 E1): none while it is 0, every emission at
        /// 1, about half at 0.5.
        /// </summary>
        [Fact]
        public void EmissionClockCurve_ScalesTheEmissionsByTheTimeOfDay()
        {
            var template = Generator("bird", 2000);
            template.Definition.AutoRun = true;
            template.Definition.FramesPerEmission = 1;
            template.EmissionClockCurve = new KeyFrameCurve("wabi", new[] { new KeyFrameEntry(0f, 0f), new KeyFrameEntry(0.5f, 0f), new KeyFrameEntry(0.5001f, 0.5f), new KeyFrameEntry(1f, 0.5f) });
            int Emitted(float dayFraction)
            {
                var emitter = new ZoneParticleEmitter(template, seed: 7);
                int born = 0;
                for (int i = 0; i < 400; i++)
                {
                    int before = emitter.Particles.Count;
                    emitter.Update(1f, new ZoneParticleFrame(Vector3.Zero, dayFraction, Vector3.One));
                    born += Math.Max(0, emitter.Particles.Count - before);
                }
                return born;
            }
            Assert.Equal(0, Emitted(0.25f));
            Assert.InRange(Emitted(0.75f), 120, 280); // about one emission in two
        }

        /// <summary>A retired weather emitter emits no more and fades its particles out, then drops them (round 2 E1).</summary>
        [Fact]
        public void Retire_FadesTheParticlesOut()
        {
            var template = Generator("rain", 1000);
            template.Definition.AutoRun = true;
            template.Definition.FramesPerEmission = 5;
            var emitter = new ZoneParticleEmitter(template);
            var frame = new ZoneParticleFrame(Vector3.Zero, 0.5f, Vector3.One);
            for (int i = 0; i < 30; i++) emitter.Update(1f, frame);
            int live = emitter.Particles.Count;
            Assert.True(live > 3);
            emitter.Retire(60f);
            emitter.Update(30f, frame);
            Assert.Equal(live, emitter.Particles.Count);
            Assert.All(emitter.Particles, p => Assert.InRange(p.ColorMultiplier.W, 0.3f, 0.7f));
            emitter.Update(31f, frame);
            Assert.Empty(emitter.Particles);
            emitter.Resume();
            for (int i = 0; i < 10; i++) emitter.Update(1f, frame);
            Assert.NotEmpty(emitter.Particles);
        }

        /// <summary>Phanauet Channel's birds take their clock curve wabi: no bird at 03:00, some at noon.</summary>
        [Fact]
        public void PhanauetBirds_FlyOnlyByDay()
        {
            if (LoadZone(1) is not { } zone) return;
            var layer = zone.EffectLayers.First(l => l.Name == "wbi0" && l.WeatherIds.Contains("clod") && l.Emitter != null);
            Assert.Equal("wabi", layer.Emitter!.EmissionClockCurve!.DatId);
            int Born(float dayFraction)
            {
                var emitter = new ZoneParticleEmitter(layer.Emitter!, seed: 3);
                var frame = new ZoneParticleFrame(layer.Emitter!.RawBasePosition, dayFraction, Vector3.One);
                int born = 0;
                for (int i = 0; i < 60 * 600; i++)
                {
                    int before = emitter.Particles.Count;
                    emitter.Update(1f, frame);
                    born += Math.Max(0, emitter.Particles.Count - before);
                }
                return born;
            }
            Assert.Equal(0, Born(3f / 24f));
            // 0.05 per emission, one emission every 334 frames: about 5 birds in ten minutes at noon.
            Assert.InRange(Born(12f / 24f), 1, 14);
        }
    }
}
