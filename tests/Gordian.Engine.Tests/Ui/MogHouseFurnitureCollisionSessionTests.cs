// tests/Gordian.Engine.Tests/Ui/MogHouseFurnitureCollisionSessionTests.cs
using System;
using System.Collections.Generic;
using System.Numerics;
using Gordian.Core.Network;
using Gordian.Core.Network.Packets;
using Gordian.Core.Resources.Models;
using Gordian.Core.Resources.Tables;
using Gordian.Core.World;
using Gordian.Core.World.Collision;
using Gordian.Engine.Input;
using Gordian.Engine.Sessions;
using Gordian.Engine.Tests.Input;
using Gordian.Engine.Ui;
using Xunit;

namespace Gordian.Engine.Tests.Ui
{
    /// <summary>
    /// The session gives the Mog House room its furniture's collision (#509): a piece placed in the Mog Safes stands in the
    /// room's mesh, Config's "Furniture Camera Collision" turns its camera blocking on and off, and leaving the room drops it.
    /// </summary>
    public class MogHouseFurnitureCollisionSessionTests
    {
        private const ushort SimpleBed = 2;

        private static ZoneLoginInfo Login(bool myRoom, ushort room) =>
            default(ZoneLoginInfo) with { LoginState = myRoom ? SaveLoginState.MyRoom : SaveLoginState.Game, MyroomMapNumber = room };

        private static ZoneCollisionMesh Floor() => new(new List<CollisionTriangle>
        {
            new(new Vector3(-10, 0, -10), new Vector3(10, 0, -10), new Vector3(10, 0, 10), -Vector3.UnitY, false, CollisionTerrain.Wood, false),
            new(new Vector3(-10, 0, -10), new Vector3(10, 0, 10), new Vector3(-10, 0, 10), -Vector3.UnitY, false, CollisionTerrain.Wood, false),
        });

        private static byte[] PlacedExt(byte x, byte z)
        {
            var ext = new byte[24];
            ext[1] = 0x40;
            ext[6] = x;
            ext[8] = z;
            return ext;
        }

        [Fact]
        public void PlacedPiece_StandsInTheRoomsCollision_AndFollowsTheCameraSetting()
        {
            string name = "MogHouseCollision_" + Guid.NewGuid().ToString("N");
            string path = CameraConfigSessionTests.SettingsPath(name);
            try
            {
                using var session = new CharacterSession(name, 1001, "fixture", new SessionNetworkManager("127.0.0.1", 54230), new InputProfileHub(new InputProfile()));
                var menus = session.ActionService.Menus;
                menus.ItemLookup = id => id == SimpleBed ? new ItemRecord { ItemId = SimpleBed, Name = "Simple Bed", ItemType = MogHouseFurniture.FurnishingItemType } : null;
                menus.MogHouseLayout.InfoOf = id => id == SimpleBed ? new FurnitureInfo(FurnitureFlags.Floor, 4, 6, 120) : null;
                var world = session.World;

                // Into the home nation's room (S2C 0x00A), its mesh, then the bed from the Mog Safe (S2C 0x020).
                world.UpdateZoneLoginInfo(Login(true, 0x121));
                world.CurrentZoneId = 230;
                world.RefreshMapZone();
                var room = Floor();
                world.Collision = room;
                Assert.Same(room, world.Collision);
                session.Inventory.SetItemAttributes(ContainerId.MogSafe, 1, SimpleBed, 1, 0, ItemLockFlag.Normal, PlacedExt(0, 18));
                Assert.Equal(room.TriangleCount + 10, world.Collision!.TriangleCount);
                Assert.Contains(world.Collision.Triangles.ToArray(), t => t.IsWall && !t.CameraTransparent);

                // Config's "Furniture Camera Collision" off: the camera passes through, the walls stay.
                session.ActionService.UiSettings.SetValue(StockUiSettingKey.FurnitureCameraCollision, 0);
                var walls = Array.FindAll(world.Collision!.Triangles.ToArray(), t => t.IsWall);
                Assert.Equal(8, walls.Length);
                Assert.All(walls, t => Assert.True(t.CameraTransparent));

                // Out to the city: no furniture in the city's collision.
                world.UpdateZoneLoginInfo(Login(false, 0x1FF));
                world.RefreshMapZone();
                var city = Floor();
                world.Collision = city;
                Assert.Same(city, world.Collision);
            }
            finally { CameraConfigSessionTests.DeleteSettings(path); }
        }
    }
}
