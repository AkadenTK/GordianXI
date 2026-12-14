// src/Gordian.Engine/Ui/StockUiStatusHelp.cs
using System.Globalization;

namespace Gordian.Engine.Ui
{
    /// <summary>
    /// The help bar for a selected status icon (#952): the name in the title box and the one-line effect in the help box, the
    /// bar menus use. Retail on local LandSandBoat, 2026-12-08: "Weight" / "Increased gravity is slowing down your movement.".
    /// </summary>
    public readonly record struct StockUiStatusHelp(string Name, string Effect)
    {
        /// <summary>
        /// The name as the bar shows it: the log's name (d_msg ROM/180/102, "gains the effect of weight") with its first letter
        /// capitalised ("Weight"); names that already start with a capital ("Protect", "Kaustra") are unchanged. Empty for none.
        /// </summary>
        public static string HelpName(string? logName)
        {
            if (string.IsNullOrEmpty(logName)) return string.Empty;
            return char.ToUpper(logName[0], CultureInfo.InvariantCulture) + logName.Substring(1);
        }
    }
}
