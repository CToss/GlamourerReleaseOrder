using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Services;
using Dalamud.Utility;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;

namespace GlamourerReleaseOrder;

/// <summary> The Fashion Report tab: this week's theme and slot hints, and the gear you own for each slot. </summary>
public sealed unsafe class FashionTab(GearCatalog catalog, OwnedGear owned, GlamourerIpc glamourer, ITextureProvider textures,
    IDataManager data)
{
    private const string GuideLink = "https://www.reddit.com/r/ffxiv/search/?q=%22Fashion+Report%22+%22Full+Details%22&sort=new";

    // The game's slot order in the Fashion Report window.
    private static readonly (string Label, GearSlot Slot)[] Slots =
    [
        ("Weapon", GearSlot.MainHand), ("Head", GearSlot.Head), ("Body", GearSlot.Body), ("Hands", GearSlot.Hands),
        ("Legs", GearSlot.Legs), ("Feet", GearSlot.Feet), ("Earrings", GearSlot.Ears), ("Necklace", GearSlot.Neck),
        ("Bracelets", GearSlot.Wrists), ("Right Ring", GearSlot.RFinger), ("Left Ring", GearSlot.LFinger),
    ];

    private int    _selected   = 1;
    private bool   _ownedOnly  = true;
    private readonly string[] _search = Enumerable.Repeat(string.Empty, Slots.Length).ToArray();

    private readonly List<(string? Header, GearItem? Item)> _rows = new();
    private string _rowsKey = string.Empty;

    private readonly record struct Week(string Theme, string[] Hints, byte HighScore, byte Remaining, uint[] BestItems);

    public (string Text, bool Error)? Draw(int? index, IReadOnlyDictionary<GearSlot, SlotState> state)
    {
        owned.Refresh();
        var week = ReadWeek();

        (string, bool)? result = null;
        if (ImGui.BeginChild("##fashionslots", new Vector2(320 * PickerWindow.Scale(), -1), true))
            result = DrawWeek(index, week);
        ImGui.EndChild();

        ImGui.SameLine();
        if (ImGui.BeginChild("##fashionitems", new Vector2(-1, -1), true))
            result = DrawItems(index, week, state) ?? result;
        ImGui.EndChild();
        return result;
    }

    private Week ReadWeek()
    {
        var hints = new string[Slots.Length];
        var best  = new uint[Slots.Length];
        try
        {
            var m = FashionCheckManager.Instance();
            if (m == null)
                return new Week(string.Empty, hints, 0, 0, best);

            var themeId = m->Theme.WeeklyTheme != 0 ? m->Theme.WeeklyTheme : m->Preview.WeeklyTheme;
            var themes  = m->Theme.WeeklyTheme != 0 ? m->Theme.ItemThemes : m->Preview.ItemThemes;
            var cats    = data.GetExcelSheet<FashionCheckThemeCategory>();
            for (var i = 0; i < Slots.Length && i < themes.Length; ++i)
                hints[i] = themes[i] != 0 && cats.TryGetRow(themes[i], out var c) ? c.Name.ExtractText() : string.Empty;

            for (var i = 0; i < Slots.Length && i < m->HighScore.ItemIds.Length; ++i)
                best[i] = m->HighScore.ItemIds[i] % 1_000_000;

            var theme = themeId != 0 && data.GetExcelSheet<FashionCheckWeeklyTheme>().TryGetRow(themeId, out var t)
                ? t.Name.ExtractText()
                : string.Empty;
            var high      = Math.Max(m->PlayerInfo.HighScore, m->Preview.HighScore);
            var remaining = m->PlayerInfo.Remaining != 0 ? m->PlayerInfo.Remaining : m->Preview.Remaining;
            return new Week(theme, hints, high, remaining, best);
        }
        catch
        {
            return new Week(string.Empty, hints, 0, 0, best);
        }
    }

    private (string, bool)? DrawWeek(int? index, Week week)
    {
        (string, bool)? result = null;
        ImGui.TextColored(PickerWindow.MutedColor, "This week's theme");
        if (week.Theme.Length > 0)
        {
            ImGui.TextColored(PickerWindow.HeaderColor, week.Theme);
            if (week.HighScore > 0)
                ImGui.TextColored(PickerWindow.MutedColor, $"Your best score this week: {week.HighScore}");
        }
        else
        {
            ImGui.TextWrapped("Not loaded yet. Talk to the Masked Rose at the Gold Saucer (or open the Fashion Report) once, and the game "
              + "fills in the theme and the hint for every slot.");
        }

        ImGui.Spacing();
        ImGui.Separator();
        var lineH = ImGui.GetTextLineHeight();
        for (var i = 0; i < Slots.Length; ++i)
        {
            var hint = week.Hints[i];
            ImGui.PushID(i);
            if (ImGui.Selectable("##fslot", i == _selected, ImGuiSelectableFlags.None, new Vector2(0, 2 * lineH)))
                _selected = i;
            var end = ImGui.GetCursorPos();
            ImGui.SetCursorPos(ImGui.GetItemRectMin() - ImGui.GetWindowPos() + new Vector2(ImGui.GetScrollX(), ImGui.GetScrollY()));
            ImGui.TextColored(PickerWindow.MutedColor, Slots[i].Label);
            ImGui.TextColored(hint.Length > 0 ? PickerWindow.HeaderColor : PickerWindow.MutedColor, hint.Length > 0 ? hint : "(no hint)");
            ImGui.SetCursorPos(end);
            ImGui.PopID();
        }

        ImGui.Spacing();
        ImGui.Separator();
        if (week.BestItems.Any(i => i != 0))
        {
            if (ImGui.Button("Preview my best outfit this week"))
                result = ApplyBest(index, week);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Puts on the outfit the Masked Rose scored highest this week, through Glamourer.");
        }

        if (ImGui.Button("Find this week's answers online"))
            Util.OpenLink(GuideLink);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("The game does not say which items fit each hint. Community guides (Kaiyoko Star's weekly posts on r/ffxiv) "
              + "list them each Friday.");
        return result;
    }

    private (string, bool) ApplyBest(int? index, Week week)
    {
        if (index is not { } i)
            return ("Your character is not available.", true);

        var done = 0;
        for (var s = 0; s < Slots.Length; ++s)
        {
            if (week.BestItems[s] == 0)
                continue;
            var error = glamourer.SetItem(i, Slots[s].Slot, week.BestItems[s]);
            if (error.Length > 0)
                return ($"{Slots[s].Label}: {error}", true);
            ++done;
        }

        return ($"Previewing your best outfit ({done} pieces).", false);
    }

    private (string, bool)? DrawItems(int? index, Week week, IReadOnlyDictionary<GearSlot, SlotState> state)
    {
        var (label, slot) = Slots[_selected];
        var hint          = week.Hints[_selected];
        ImGui.TextColored(PickerWindow.HeaderColor, label);
        if (hint.Length > 0)
        {
            ImGui.SameLine();
            ImGui.TextColored(PickerWindow.MutedColor, "·  hint:");
            ImGui.SameLine();
            ImGui.TextUnformatted(hint);
        }

        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##fsearch", "Search your gear for this slot (e.g. a word from the guide)...", ref _search[_selected], 128);
        ImGui.Checkbox("Only gear I own", ref _ownedOnly);
        ImGui.SameLine();
        var where = "bags, armoury chest, saddlebag" + (owned.DresserKnown ? ", glamour dresser" : string.Empty)
          + (owned.ArmoireKnown ? ", armoire" : string.Empty);
        ImGui.TextColored(PickerWindow.MutedColor, $"({where})");
        if (ImGui.IsItemHovered() && (!owned.DresserKnown || !owned.ArmoireKnown))
            ImGui.SetTooltip("Open the glamour dresser and the armoire once (at an inn) so their contents are counted too. They are remembered.");
        ImGui.Separator();

        RebuildRows(slot);
        if (!ImGui.BeginChild("##fitems", new Vector2(-1, -1), false))
        {
            ImGui.EndChild();
            return null;
        }

        (string, bool)? result = null;
        var current  = state.TryGetValue(slot, out var s) ? s.ItemId : 0;
        var iconSize = new Vector2(ImGui.GetTextLineHeight() * 2.4f);
        var rowH     = iconSize.Y + ImGui.GetStyle().ItemSpacing.Y;
        if (_rows.Count == 0)
            ImGui.TextColored(PickerWindow.MutedColor, _ownedOnly ? "Nothing you own matches." : "Nothing matches.");

        var first = Math.Max(0, (int)(ImGui.GetScrollY() / rowH) - 1);
        var last  = Math.Min(_rows.Count, first + (int)(ImGui.GetWindowHeight() / rowH) + 3);
        for (var i = first; i < last; ++i)
        {
            var y = i * rowH;
            var (header, item) = _rows[i];
            if (item == null)
            {
                ImGui.SetCursorPos(new Vector2(ImGui.GetStyle().FramePadding.X, y + iconSize.Y - ImGui.GetTextLineHeightWithSpacing()));
                Ui.PatchHeader(header!);
                continue;
            }

            ImGui.SetCursorPosY(y);
            var start = ImGui.GetCursorPos();
            if (ImGui.Selectable($"##{item.Id}", item.Id == current, ImGuiSelectableFlags.None, new Vector2(0, iconSize.Y)))
            {
                if (index is not { } idx)
                {
                    result = ("Your character is not available.", true);
                }
                else
                {
                    var error = glamourer.SetItem(idx, slot, item.Id);
                    result = error.Length == 0 ? ($"Trying on {item.Name}.", false) : (error, true);
                }
            }

            if (ImGui.IsItemHovered())
                ImGui.SetTooltip($"{item.Name}\n{item.Patch.Name}\n{(owned.Owns(item.Id) ? "You own this." : "You don't own this.")}\nClick to try it on.");

            ImGui.SetCursorPos(start);
            Ui.Icon(textures, item.Icon, iconSize);
            var textX = start.X + iconSize.X + ImGui.GetStyle().ItemSpacing.X;
            var mid   = (iconSize.Y - 2 * ImGui.GetTextLineHeight()) / 2;
            ImGui.SetCursorPos(new Vector2(textX, y + mid));
            ImGui.TextUnformatted(item.Name);
            ImGui.SetCursorPos(new Vector2(textX, y + mid + ImGui.GetTextLineHeight()));
            ImGui.TextColored(PickerWindow.MutedColor, $"Patch {item.Patch.Version}{(owned.Owns(item.Id) ? "  ·  Owned" : string.Empty)}");
        }

        ImGui.SetCursorPos(new Vector2(0, _rows.Count * rowH));
        ImGui.Dummy(new Vector2(1, 0));
        ImGui.EndChild();
        return result;
    }

    private void RebuildRows(GearSlot slot)
    {
        var search = _search[_selected];
        var key    = $"{slot}|{search}|{_ownedOnly}|{owned.Count}";
        if (key == _rowsKey)
            return;

        _rowsKey = key;
        _rows.Clear();
        IEnumerable<GearItem> items = catalog.For(slot);
        if (_ownedOnly)
            items = items.Where(i => owned.Owns(i.Id));
        if (search.Length > 0)
            items = items.Where(i => i.Name.Contains(search, StringComparison.OrdinalIgnoreCase));

        PatchInfo? last = null;
        foreach (var item in items.Reverse())
        {
            if (item.Patch.Name != last?.Name)
            {
                last = item.Patch;
                _rows.Add((item.Patch.Name, null));
            }

            _rows.Add((null, item));
        }
    }
}
