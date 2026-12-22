// src/Gordian.Engine/Ui/LockstyleLog.cs
namespace Gordian.Engine.Ui
{
    /// <summary>
    /// The message log line of a style lock error (S2C 0x11C), one per item the lock could not use, in the order the server
    /// lists them (XiPackets, https://github.com/atom0s/XiPackets/tree/main/world/server/0x011C). Retail prints system message
    /// 294 of ROM/27/76, its misspelling included: "The apperance of your Farsha was unable to be locked." in the error pink with
    /// the item's name green (retail client on local LSB, 2026-12-21, #1480).
    /// </summary>
    public static class LockstyleLog
    {
        /// <summary>The system message (ROM/27/76); number 0 is the item.</summary>
        public const int NotLockedMessage = 294;

        /// <summary><see cref="NotLockedMessage"/> when the table is not read.</summary>
        public static string NotLockedFallback(string itemName) => $"The apperance of your {itemName} was unable to be locked.";
    }
}
