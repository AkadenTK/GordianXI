// src/Gordian.Engine/Ui/ZoneArrivalLog.cs
using System;

namespace Gordian.Engine.Ui
{
    /// <summary>
    /// The zone-name line the client prints in the chat log on every zone-in (#579). Retail (local LSB capture 2026-11-15,
    /// <c>579-zone-arrival.png</c>): <c>=== Area: La Theine Plateau ===</c>, white like the other system text, printed with the
    /// zone-in itself (within 4 s of a <c>!zone</c>, while "Downloading data..." is still up and before any NPC spawns); a
    /// <c>!zone</c> into the zone the character is already in prints it again, and entering the Mog House prints <c>=== Area: Mog House 1F ===</c> (<c>579-mog-house-1f-area-line.png</c>). The server sends no such line (LandSandBoat has
    /// none), so it is the client's, from the zone name table (<c>ROM/165/84</c>). A Mog House room prints the menu messages'
    /// own line instead (<see cref="MogHouse1FMessage"/>, <see cref="MogHouse2FMessage"/>; #509: the zone id stays the city's
    /// there, so the zone name read the city's; retail prints the Mog House line on a visit too, 2026-12-08).
    /// <para>One per S2C 0x00A (<c>WorldState.ZoneEntered</c>), first login included. Each session has its own log, so a
    /// Ctrl+Tab session switch prints nothing. The zone name table is the app's: a zone-in before the app has attached it (the
    /// first login) is held and printed once it is.</para>
    /// </summary>
    public sealed class ZoneArrivalLog
    {
        private readonly object _lock = new();
        private readonly Action<string> _print;
        private int _pendingZone = -1;
        private int _pendingFloor;

        /// <summary>The menu messages (ROM/165/72) "=== Area: Mog House 1F ===" and "=== Area: Mog House 2F ===" (#509).</summary>
        public const int MogHouse1FMessage = 294, MogHouse2FMessage = 295;

        /// <param name="print">Adds a line to the session's chat log (system channel).</param>
        public ZoneArrivalLog(Action<string> print) => _print = print ?? throw new ArgumentNullException(nameof(print));

        /// <summary>The line for a zone name.</summary>
        public static string Format(string zoneName) => $"=== Area: {zoneName} ===";

        /// <summary>
        /// A zone-in: prints the line, or holds it until <paramref name="zoneName"/> can be read. <paramref name="mogHouseFloor"/>
        /// is the Mog House floor the zone-in is to (1 or 2; 0 outside one), whose line is the menu message read through
        /// <paramref name="menuMessage"/>.
        /// </summary>
        public void OnZoneEntered(ushort zoneId, Func<int, string?>? zoneName, int mogHouseFloor = 0, Func<int, string?>? menuMessage = null)
        {
            lock (_lock)
            {
                if (zoneName == null)
                {
                    _pendingZone = zoneId;
                    _pendingFloor = mogHouseFloor;
                    return;
                }
                _pendingZone = -1;
            }
            Print(zoneId, zoneName, mogHouseFloor, menuMessage);
        }

        /// <summary>The zone name table is now readable: prints a held zone-in, if any.</summary>
        public void OnZoneNamesAttached(Func<int, string?>? zoneName, Func<int, string?>? menuMessage = null)
        {
            if (zoneName == null) return;
            int zone, floor;
            lock (_lock)
            {
                zone = _pendingZone;
                floor = _pendingFloor;
                _pendingZone = -1;
            }
            if (zone >= 0) Print(zone, zoneName, floor, menuMessage);
        }

        private void Print(int zoneId, Func<int, string?> zoneName, int mogHouseFloor, Func<int, string?>? menuMessage)
        {
            if (mogHouseFloor > 0)
            {
                string? line = menuMessage?.Invoke(mogHouseFloor == 2 ? MogHouse2FMessage : MogHouse1FMessage);
                _print(string.IsNullOrWhiteSpace(line) ? Format(mogHouseFloor == 2 ? "Mog House 2F" : "Mog House 1F") : line.Trim());
                return;
            }
            string? name = zoneName(zoneId);
            if (!string.IsNullOrWhiteSpace(name)) _print(Format(name.Trim()));
        }
    }
}
