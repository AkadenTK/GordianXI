// src/Gordian.Engine/Ui/StockUiMenuController.Check.cs
using System;
using System.Collections.Generic;
using Gordian.Core.Diagnostics;
using Gordian.Core.Resources.Ui;

namespace Gordian.Engine.Ui
{
    public sealed partial class StockUiOpenMenu
    {
        /// <summary>The checked player a check window (<see cref="StockUiCheck.MenuName"/>) shows, or null for other menus.</summary>
        public StockUiCheckData? Check { get; init; }

        public bool IsCheck => Check != null;
    }

    public sealed partial class StockUiMenuController
    {
        /// <summary>The client's job name by job id (ROM/165/86), for the check window's help bar; set by the HUD.</summary>
        public Func<byte, string?>? JobName { get; set; }

        /// <summary>Whether a check window is open (the target cannot change meanwhile, as in retail).</summary>
        public bool IsCheckOpen
        {
            get
            {
                foreach (var menu in _open)
                {
                    if (menu.IsCheck) return true;
                }
                return false;
            }
        }

        /// <summary>
        /// Opens the check window for a checked player (S2C 0x0C9's general block, #64) over the main menu, the command menu or
        /// Magic / Abilities, which take the keys again when it closes (retail on local LSB, 2026-12-23, #1567). Any other window,
        /// opened since the check was sent, closes, except a player trade: it stays and the check window does not open, as
        /// <c>/check</c> is refused over it (PROVISIONAL, a check answered as the trade starts). The cursor starts on
        /// View Wares, where the bazaar message shows (retail screenshot, 2026-10-07); View Wares is greyed, though the
        /// cursor can still rest on it, when the character has nothing for sale. Returns the window, or null when the UI is
        /// not loaded.
        /// </summary>
        public StockUiOpenMenu? OpenCheck(StockUiCheckData data)
        {
            ArgumentNullException.ThrowIfNull(data);
            var library = _library;
            if (library == null || !library.TryGetMenu(StockUiCheck.MenuName, out var definition)) return null;
            if (TradeWindow is { IsNpcTrade: false })
            {
                GordianLog.Info(LogCategories.Ui, $"The check of {data.Name} came during a trade; its window stays closed.");
                return null;
            }
            // A second answer (Check pressed again before the first came) replaces the window, over the same menu.
            if (Array.Find(_open, m => m.IsCheck) is { } earlier) CloseMenu(earlier);
            if (HasWindowOpen) CloseAll();
            data = data with { JobText = StockUiCheck.FormatJobs(data.Info, JobName) };
            StockUiOpenMenu menu;
            lock (_sync)
            {
                var parent = _open.Length > 0 ? _open[^1] : null;
                menu = new StockUiOpenMenu(definition, parent, Array.Empty<string>(), null) { Check = data, ItemLookup = ItemLookup };
                menu.SelectedButtonId = definition.FindButton(StockUiCheck.ViewWaresButton) != null ? StockUiCheck.ViewWaresButton : FirstSelectable(definition);
                menu.SetGreyed(data.HasBazaar ? null : new HashSet<int> { StockUiCheck.ViewWaresButton });
                var open = new StockUiOpenMenu[_open.Length + 1];
                Array.Copy(_open, open, _open.Length);
                open[^1] = menu;
                _open = open;
            }
            Changed?.Invoke();
            return menu;
        }

        /// <summary>
        /// Confirm in the check window: View Wares would open the character's bazaar, which GordianXI cannot show yet (a
        /// greyed View Wares, nothing for sale, does nothing); a slot does nothing.
        /// </summary>
        private void ActivateCheck(StockUiOpenMenu menu, UiMenuButton button)
        {
            if (button.ButtonId != StockUiCheck.ViewWaresButton || menu.IsGreyed(button.ButtonId)) return;
            NoticePosted?.Invoke("View Wares is not available yet.");
        }
    }
}
