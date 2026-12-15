using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Services;

namespace GlamourerReleaseOrder;

/// <summary> The Collections tab: minions, mounts, emotes and orchestrion rolls, grouped by patch, with what you still miss. </summary>
public sealed class CollectionTab(CollectionCatalog catalog, ITextureProvider textures)
{
    private static readonly Vector4 OwnedColor   = new(0.55f, 0.9f, 0.55f, 1f);
    private static readonly Vector4 MissingColor = new(1f, 0.6f, 0.45f, 1f);
    private static readonly string[] ShowNames   = ["All", "Missing", "Collected"];

    private CollectionKind _kind = CollectionKind.Minions;
    private string _search       = string.Empty;
    private int    _show;        // 0 all, 1 missing, 2 collected.
    private bool   _newestFirst  = true;
    private bool   _marketOnly;
    private bool   _nextToFarm;

    private readonly Dictionary<CollectionKind, (int Owned, int Total)> _counts = new();
    private readonly HashSet<(CollectionKind, uint)> _owned = new();
    private DateTime _nextCount = DateTime.MinValue;

    private readonly List<(string? Header, Collectible? Item)> _rows = new();
    private string _rowsKey = string.Empty;
    private int    _itemCount;

    public void Draw()
    {
        RefreshOwned();

        if (ImGui.BeginChild("##kinds", new Vector2(300 * PickerWindow.Scale(), -1), true))
            DrawKinds();
        ImGui.EndChild();

        ImGui.SameLine();
        if (ImGui.BeginChild("##collection", new Vector2(-1, -1), true))
            DrawList();
        ImGui.EndChild();
    }

    private void RefreshOwned()
    {
        if (DateTime.UtcNow < _nextCount)
            return;

        _nextCount = DateTime.UtcNow.AddSeconds(3);
        var before = _owned.Count;
        _owned.Clear();
        foreach (var kind in Enum.GetValues<CollectionKind>())
        {
            var list  = catalog.Get(kind);
            var owned = 0;
            foreach (var c in list)
            {
                if (!catalog.IsUnlocked(c))
                    continue;
                _owned.Add((kind, c.Id));
                ++owned;
            }

            _counts[kind] = (owned, list.Count);
        }

        if (before != _owned.Count)
            _rowsKey = string.Empty;
    }

    private bool Owned(Collectible c)
        => _owned.Contains((c.Kind, c.Id));

    private void DrawKinds()
    {
        var lineH    = ImGui.GetTextLineHeight();
        var pad      = 3 * PickerWindow.Scale();
        var iconSize = new Vector2(3 * lineH + 2 * pad);
        foreach (var kind in Enum.GetValues<CollectionKind>())
        {
            var (owned, total) = _counts.GetValueOrDefault(kind);
            var start = ImGui.GetCursorPos();
            ImGui.PushID((int)kind);
            if (ImGui.Selectable("##kind", kind == _kind, ImGuiSelectableFlags.None, new Vector2(0, iconSize.Y)))
                _kind = kind;
            ImGui.PopID();
            var end = ImGui.GetCursorPos();

            ImGui.SetCursorPos(start);
            var newest = catalog.Get(kind).LastOrDefault(c => c.Icon != 0);
            Ui.Icon(textures, newest?.Icon ?? 0, iconSize);
            var textX = start.X + iconSize.X + ImGui.GetStyle().ItemSpacing.X;
            ImGui.SetCursorPos(new Vector2(textX, start.Y + pad));
            ImGui.TextUnformatted(CollectionCatalog.KindName(kind));
            ImGui.SetCursorPos(new Vector2(textX, start.Y + pad + lineH));
            ImGui.TextColored(PickerWindow.MutedColor, $"{owned} of {total} collected");
            ImGui.SetCursorPos(new Vector2(textX, start.Y + pad + 2 * lineH));
            ImGui.ProgressBar(total == 0 ? 0 : owned / (float)total, new Vector2(-1, lineH * 0.8f),
                total == 0 ? string.Empty : $"{100f * owned / total:0}%");
            ImGui.SetCursorPos(end);
        }

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.TextWrapped("Collected status comes from the game. Release patches are from the xivapi patch tables, the same source Teamcraft uses.");
    }

    private void DrawList()
    {
        RebuildRows();

        ImGui.TextColored(PickerWindow.HeaderColor, CollectionCatalog.KindName(_kind));
        ImGui.SameLine();
        ImGui.TextColored(PickerWindow.MutedColor, _nextToFarm ? $"{_itemCount:N0} still missing, oldest first" : $"{_itemCount:N0} shown");

        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##colsearch", "Search...", ref _search, 128);

        if (ImGui.Checkbox("What's next to farm", ref _nextToFarm))
            _rowsKey = string.Empty;
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Only what you are missing, oldest patch first, so older and usually easier ones come up first.");

        if (!_nextToFarm)
        {
            ImGui.SameLine();
            ImGui.SetNextItemWidth(120 * PickerWindow.Scale());
            ImGui.Combo("##show", ref _show, ShowNames, ShowNames.Length);
            ImGui.SameLine();
            ImGui.Checkbox("Newest first##col", ref _newestFirst);
        }

        ImGui.SameLine();
        ImGui.Checkbox("Market board only", ref _marketOnly);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Only things whose unlock item can be bought on the market board.");
        ImGui.Separator();

        if (!ImGui.BeginChild("##colitems", new Vector2(-1, -1), false))
        {
            ImGui.EndChild();
            return;
        }

        var iconSize = new Vector2(ImGui.GetTextLineHeight() * 2.4f);
        var rowH     = iconSize.Y + ImGui.GetStyle().ItemSpacing.Y;
        var first    = Math.Max(0, (int)(ImGui.GetScrollY() / rowH) - 1);
        var last     = Math.Min(_rows.Count, first + (int)(ImGui.GetWindowHeight() / rowH) + 3);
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

            var owned = Owned(item);
            ImGui.SetCursorPosY(y);
            var start = ImGui.GetCursorPos();
            ImGui.Selectable($"##{item.Id}", false, ImGuiSelectableFlags.None, new Vector2(0, iconSize.Y));
            if (ImGui.IsItemHovered())
            {
                var source = item.UnlockItem != 0
                    ? $"\nUnlocked by: {item.UnlockItemName}{(item.OnMarketBoard ? " (on the market board)" : " (can't be traded)")}"
                    : string.Empty;
                ImGui.SetTooltip($"{item.Name}\n{item.Patch.Name}{source}\n{(owned ? "Collected" : "Missing")}");
            }

            ImGui.SetCursorPos(start);
            if (!owned)
                ImGui.PushStyleVar(ImGuiStyleVar.Alpha, 0.55f);
            Ui.Icon(textures, item.Icon, iconSize);
            if (!owned)
                ImGui.PopStyleVar();

            var textX = start.X + iconSize.X + ImGui.GetStyle().ItemSpacing.X;
            var mid   = (iconSize.Y - 2 * ImGui.GetTextLineHeight()) / 2;
            ImGui.SetCursorPos(new Vector2(textX, y + mid));
            ImGui.TextUnformatted(item.Name);
            ImGui.SameLine();
            ImGui.TextColored(owned ? OwnedColor : MissingColor, owned ? "Collected" : "Missing");
            ImGui.SetCursorPos(new Vector2(textX, y + mid + ImGui.GetTextLineHeight()));
            var sub = $"Patch {item.Patch.Version}";
            if (item.UnlockItem != 0)
                sub += $"  ·  {item.UnlockItemName}{(item.OnMarketBoard ? "  ·  Market board" : string.Empty)}";
            ImGui.TextColored(PickerWindow.MutedColor, sub);
        }

        ImGui.SetCursorPos(new Vector2(0, _rows.Count * rowH));
        ImGui.Dummy(new Vector2(1, 0));
        ImGui.EndChild();
    }

    private void RebuildRows()
    {
        var key = $"{_kind}|{_search}|{_show}|{_newestFirst}|{_marketOnly}|{_nextToFarm}|{_owned.Count}";
        if (key == _rowsKey)
            return;

        _rowsKey = key;
        _rows.Clear();

        IEnumerable<Collectible> items = catalog.Get(_kind);
        var show = _nextToFarm ? 1 : _show;
        if (show == 1)
            items = items.Where(c => !Owned(c));
        else if (show == 2)
            items = items.Where(Owned);
        if (_marketOnly)
            items = items.Where(c => c.OnMarketBoard);
        if (_search.Length > 0)
            items = items.Where(c => c.Name.Contains(_search, StringComparison.OrdinalIgnoreCase)
             || c.UnlockItemName.Contains(_search, StringComparison.OrdinalIgnoreCase));

        var list = items.ToList();
        if (_newestFirst && !_nextToFarm)
            list.Reverse();
        _itemCount = list.Count;

        PatchInfo? last = null;
        foreach (var c in list)
        {
            if (c.Patch.Name != last?.Name)
            {
                last = c.Patch;
                _rows.Add((c.Patch.Name, null));
            }

            _rows.Add((null, c));
        }
    }
}
