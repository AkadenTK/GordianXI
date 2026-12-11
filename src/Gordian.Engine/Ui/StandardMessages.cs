// src/Gordian.Engine/Ui/StandardMessages.cs
using System.Collections.Generic;
using Gordian.Core.Network.Packets;

namespace Gordian.Engine.Ui
{
    /// <summary>
    /// Formatter and dictionary mapping standard FFXI system message IDs (MsgStd) to human-readable text.
    /// Protocol specification referenced from LandSandBoat (https://github.com/LandSandBoat/server/blob/base/src/map/enums/msg_std.h).
    /// </summary>
    public static class StandardMessages
    {
        private static readonly Dictionary<ushort, string> KnownMessages = new()
        {
            [2] = "You could not enter the next area.",
            [5] = "You could not enter your room.",
            [11] = "Your invitation was declined.",
            [12] = "That person is a party member.",
            [13] = "You cannot perform that job emote.",
            [14] = "That request cannot be processed.",
            [20] = "Your call has been placed in the queue.",
            [21] = "You are not the party leader.",
            [22] = "Caution: All unclaimed treasure will be lost if you join a party.",
            [23] = "You cannot invite that person at this time.",
            [32] = "Unable to perform action in Mog House.",
            [33] = "That person is currently away and cannot respond.",
            [36] = "There are no party members.",
            [37] = "You do not have a linkshell item equipped.",
            [38] = "You must wait longer to perform that action.",
            [107] = "Trade canceled.",
            [108] = "Equip a linkshell, pearlsack, or linkpearl before using that command.",
            [109] = "You have been kicked out of the linkshell group.",
            [110] = "That linkshell group no longer exists.",
            [117] = "Event skipped.",
            [125] = "Your tell was not received. The recipient is offline or unavailable.",
            [142] = "You cannot use that command at the moment. Please try again later.",
            [181] = "Your tell was not received. The recipient is currently away.",
            [182] = "That person is already in an alliance.",
            [183] = "Unable to process request.",
            [221] = "Blockaid activated.",
            [222] = "Blockaid canceled.",
            [225] = "Target is currently blocking outside magical assistance, trades, and party invites.",
            [226] = "Interaction from a non-party character was blocked by /blockaid.",
            [235] = "Warning! This is a Level Sync party.",
            [236] = "You cannot invite that person at this time. This player is either undergoing Level Sync or unable to sync.",
            [237] = "You cannot join this party. You are either undergoing Level Sync or unable to sync.",
            [238] = "The party's level has been restricted.",
            [256] = "You cannot use that command in this area.",
            [265] = "You are unable to join a party whose leader currently has an alter ego present.",
            [266] = "You are unable to join an alliance whose leader currently has an alter ego present.",
            [296] = "You cannot use Trust magic while seeking a party.",
            [297] = "While inviting a party member, you must wait a while before using Trust magic.",
            [298] = "You have called forth your maximum number of alter egos.",
            [308] = "An error has occurred."
        };

        /// <summary>MsgStd::Sell and MsgStd::SellToShop: sent after a vendor sale with the item id and count.</summary>
        public const ushort ShopSellMessage = 232, ShopSellToShopMessage = 233;

        /// <summary>MsgStd::DiceRoll (LandSandBoat <c>msg_std.h</c>): the <c>/random</c> result, data <c>string2 NAME string3 N</c>.</summary>
        public const ushort DiceRollMessage = 88;

        /// <summary>Item records for the messages that name items (their log names and plurals); set once the item DATs are available.</summary>
        public static System.Func<ushort, Gordian.Core.Resources.Models.ItemRecord?>? ItemLookup { get; set; }

        /// <summary>
        /// The text of a message id the dictionary above does not know, from the client's system message table (ROM/27/76,
        /// file id 7031, whose ids are LandSandBoat's <c>MsgStd</c>), with the message's parameter string; set by the session.
        /// The style lock messages 267-270 ("Style lock mode enabled." ...) print through it (#92).
        /// </summary>
        public static System.Func<ushort, string, string?>? TableText { get; set; }

        /// <summary>Reads the first two numbers of a "Para0 n Para1 m" parameter string.</summary>
        public static bool TryGetNumbers(string parameters, out uint first, out uint second)
        {
            first = second = 0;
            if (string.IsNullOrEmpty(parameters)) return false;
            var parts = parameters.Split(' ', System.StringSplitOptions.RemoveEmptyEntries);
            int found = 0;
            for (int i = 0; i + 1 < parts.Length && found < 2; i++)
            {
                if (!parts[i].StartsWith("Para", System.StringComparison.Ordinal) || !uint.TryParse(parts[i + 1], out uint value)) continue;
                if (found == 0) first = value; else second = value;
                found++;
                i++;
            }
            return found == 2;
        }

        /// <summary>
        /// Attempts to get the localized/standard English string for a standard message ID.
        /// </summary>
        public static bool TryGetMessage(ushort messageId, out string message)
        {
            return KnownMessages.TryGetValue(messageId, out message!);
        }

        /// <summary>
        /// The line of a vendor sale: LandSandBoat sends 232 with "Para0 &lt;id&gt; Para1 &lt;count&gt;" after a completed
        /// sale (0x085), and the retail client prints it as "You sell 12 Ronfaure chestnuts to the shop." (capture,
        /// 2026-09-28) with the item's name in the item colour (#1016). False for any other message.
        /// </summary>
        public static bool TryFormatShopSale(SystemMessage msg, out ChatLogText line)
        {
            line = ChatLogText.Plain(string.Empty);
            if (msg.MessageId is not (ShopSellMessage or ShopSellToShopMessage) || !TryGetNumbers(msg.Parameters, out uint itemId, out uint count)) return false;
            line = StockUiShop.SellLine(StockUiShop.Lookup(ItemLookup, (ushort)itemId), count);
            return true;
        }

        /// <summary>
        /// Formats a SystemMessage into a user-friendly display string.
        /// </summary>
        public static string FormatMessage(SystemMessage msg)
        {
            if (TryFormatShopSale(msg, out var sale)) return sale.Text;
            if (msg.MessageId == DiceRollMessage && Gordian.Engine.Ui.StockUiPlayerCommands.FormatDiceRoll(msg.Parameters) is { } roll)
            {
                return roll;
            }
            if (TryGetMessage(msg.MessageId, out string knownText))
            {
                return !string.IsNullOrEmpty(msg.Parameters) ? $"{knownText} ({msg.Parameters})" : knownText;
            }

            if (TableText?.Invoke(msg.MessageId, msg.Parameters) is { Length: > 0 } fromTable)
            {
                return fromTable;
            }

            return !string.IsNullOrEmpty(msg.Parameters)
                ? $"Msg#{msg.MessageId}: {msg.Parameters}"
                : $"Msg#{msg.MessageId}";
        }
    }
}
