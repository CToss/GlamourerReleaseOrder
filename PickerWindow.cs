using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace GlamourerReleaseOrder;

public sealed class PickerWindow : Window
{
    internal static readonly Vector4 HeaderColor  = new(0.95f, 0.80f, 0.45f, 1f);
    internal static readonly Vector4 MutedColor   = new(0.62f, 0.62f, 0.62f, 1f);
    private static readonly Vector4 ErrorColor   = new(1f, 0.45f, 0.45f, 1f);
    private static readonly Vector4 SuccessColor = new(0.55f, 0.9f, 0.55f, 1f);

    private readonly Configuration               _config;
    private readonly Dalamud.Plugin.IDalamudPluginInterface _pi;
    private readonly OwnedGear                _owned;
    private readonly GearCatalog                  _catalog;
    private readonly GlamourerIpc                 _glamourer;
    private readonly ITextureProvider             _textures;
    private readonly IObjectTable                 _objects;
    private readonly ITargetManager               _targets;
    private readonly Dictionary<byte, (uint Abgr, string Name)> _stains = new();

    // Filters.
    private GearSlot _slot           = GearSlot.Body;
    private string   _search         = string.Empty;
    private int      _expansion      = -1; // -1 = all.
    private bool     _newestFirst    = true;
    private bool     _byItemId;
    private bool     _sameWeaponType = true;
    private bool     _onTarget;
    private bool     _weaponHidden;
    private (GearSlot Slot, int Channel)? _dyeTarget;
    private string   _dyeSearch = string.Empty;
    private readonly List<(byte Id, uint Abgr, string Name)> _stainList = new();
    private readonly List<(byte Id, byte Shade, byte Sub)>   _stainOrder = new();
    private int      _scrollToCurrent = 2; // Frames left to keep scrolling to the current item.

    // Cached rows: null item means a patch header.
    private readonly List<(string? Header, GearItem? Item)> _rows = new();
    private string _rowsKey = string.Empty;
    private int    _itemCount;

    // Cached Glamourer state.
    private Dictionary<GearSlot, SlotState> _state       = new();
    private Newtonsoft.Json.Linq.JObject?   _stateJson;
    private readonly CustomizeTab           _customizeTab;
    private readonly DyeTab                 _dyeTab;
    private readonly CollectionTab          _collectionTab;
    private readonly FashionTab             _fashionTab;
    private DateTime                        _nextRefresh = DateTime.MinValue;
    private string                          _status      = string.Empty;
    private bool                            _statusError;

    public PickerWindow(GearCatalog catalog, GlamourerIpc glamourer, ITextureProvider textures, IObjectTable objects,
        ITargetManager targets, IDataManager data, Configuration config, Dalamud.Plugin.IDalamudPluginInterface pi, OwnedGear owned, CustomizeCatalog customize, DyeTab dyeTab, CollectionTab collectionTab,
        FashionTab fashionTab)
        : base($"Glamourer Reforged v{typeof(PickerWindow).Assembly.GetName().Version?.ToString(3)}###GlamourerReleaseOrder")
    {
        _catalog   = catalog;
        _config    = config;
        _pi        = pi;
        _owned     = owned;
        _glamourer = glamourer;
        _textures  = textures;
        _objects   = objects;
        _targets   = targets;
        _customizeTab = new CustomizeTab(customize, glamourer, textures);
        _dyeTab        = dyeTab;
        _collectionTab = collectionTab;
        _fashionTab    = fashionTab;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(700, 480),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
        Size          = new Vector2(860, 660);
        SizeCondition = ImGuiCond.FirstUseEver;

        foreach (var stain in data.GetExcelSheet<Stain>())
        {
            if (stain.RowId is 0 or > 255)
                continue;
            var rgb = stain.Color;
            var abgr = 0xFF000000u | ((rgb & 0xFF) << 16) | (rgb & 0xFF00) | ((rgb >> 16) & 0xFF);
            _stains[(byte)stain.RowId] = (abgr, stain.Name.ExtractText());
            if (stain.Name.ExtractText().Length > 0)
                _stainOrder.Add(((byte)stain.RowId, stain.Shade, stain.SubOrder));
        }

        // Same order as the game's dye window: by shade, then by position inside the shade.
        foreach (var (id, _, _) in _stainOrder.OrderBy(t => t.Shade).ThenBy(t => t.Sub))
            _stainList.Add((id, _stains[id].Abgr, _stains[id].Name));
    }

    private int? ObjectIndex()
    {
        if (!_onTarget)
            return _objects.Length > 0 && _objects[0] != null ? 0 : null;
        return _targets.Target?.ObjectIndex;
    }

    private bool IsWeaponSlot
        => _slot is GearSlot.MainHand or GearSlot.OffHand;

    private ulong CurrentItem(GearSlot slot)
        => _state.TryGetValue(slot, out var s) ? s.ItemId : 0;

    public override void Draw()
    {
        if (_glamourer.ApiVersion() == null)
        {
            // Collections don't need Glamourer, so keep that tab usable.
            ImGui.TextColored(ErrorColor, "Glamourer is not loaded. Install and enable Glamourer for the gear, dye and Fashion Report tabs.");
            if (ImGui.BeginTabBar("##tabsnoglam"))
            {
                if (ImGui.BeginTabItem("Collections"))
                {
                    _collectionTab.Draw();
                    ImGui.EndTabItem();
                }

                ImGui.EndTabBar();
            }

            return;
        }

        var index = ObjectIndex();
        RefreshState(index);

        DrawTopBar();

        if (!ImGui.BeginTabBar("##tabs"))
            return;

        if (ImGui.BeginTabItem("Equipment"))
        {
            var slotsWidth = 360 * Scale();
            if (ImGui.BeginChild("##slots", new Vector2(slotsWidth, -1), true))
                DrawSlots(index);
            ImGui.EndChild();

            ImGui.SameLine();
            if (ImGui.BeginChild("##picker", new Vector2(-1, -1), true))
                DrawPicker(index);
            ImGui.EndChild();
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Customization"))
        {
            var status = _customizeTab.Draw(index, _stateJson);
            if (status != null)
            {
                SetStatus(status.Value.Text, status.Value.Error);
                RefreshState(index, true);
            }

            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Dyes"))
        {
            ShowResult(index, _dyeTab.Draw(index, _state));
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Fashion Report"))
        {
            ShowResult(index, _fashionTab.Draw(index, _state));
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Collections"))
        {
            _collectionTab.Draw();
            ImGui.EndTabItem();
        }

        ImGui.EndTabBar();
    }

    private void ShowResult(int? index, (string Text, bool Error)? status)
    {
        if (status == null)
            return;
        SetStatus(status.Value.Text, status.Value.Error);
        RefreshState(index, true);
    }

    internal static float Scale()
        => ImGui.GetIO().FontGlobalScale;

    private void RefreshState(int? index, bool force = false)
    {
        if (!force && DateTime.UtcNow < _nextRefresh)
            return;

        _nextRefresh = DateTime.UtcNow.AddSeconds(1);
        _stateJson   = index is { } i ? _glamourer.GetState(i) : null;
        _state       = _stateJson != null ? GlamourerIpc.ParseEquipment(_stateJson) : new();
    }

    // ---------- Top bar ----------

    private void DrawTopBar()
    {
        ImGui.TextColored(MutedColor, "Apply to:");
        ImGui.SameLine();
        if (ImGui.RadioButton("Me", !_onTarget))
        {
            _onTarget    = false;
            _nextRefresh = DateTime.MinValue;
        }

        ImGui.SameLine();
        if (ImGui.RadioButton("My target", _onTarget))
        {
            _onTarget    = true;
            _nextRefresh = DateTime.MinValue;
        }

        ImGui.SameLine();
        if (ImGui.Button(_onTarget ? "Revert target to game" : "Revert to game"))
        {
            if (ObjectIndex() is { } i)
            {
                var error = _glamourer.RevertToGame(i);
                SetStatus(error.Length == 0 ? "Reverted to game state." : error, error.Length > 0);
                RefreshState(i, true);
            }
            else
            {
                SetStatus(_onTarget ? "Target someone first." : "Your character is not available.", true);
            }
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Undo all Glamourer changes to this character's gear and appearance, like Glamourer's Revert to Game button.");

        ImGui.SameLine();
        if (ImGui.Button(_weaponHidden ? "Show weapon" : "Hide weapon"))
        {
            if (ObjectIndex() is { } i)
            {
                var error = _glamourer.SetWeaponVisible(i, _weaponHidden);
                if (error.Length == 0)
                    _weaponHidden = !_weaponHidden;
                SetStatus(error.Length == 0 ? (_weaponHidden ? "Weapon hidden." : "Weapon shown.") : error, error.Length > 0);
            }
            else
            {
                SetStatus(_onTarget ? "Target someone first." : "Your character is not available.", true);
            }
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Hide or show the weapons, like Glamourer's weapon toggle.");

        ImGui.SameLine();
        if (ImGui.Button("Clear all gear"))
        {
            if (ObjectIndex() is { } i)
            {
                var error = _glamourer.ClearGear(i);
                SetStatus(error.Length == 0 ? "Removed all gear and dyes." : error, error.Length > 0);
                RefreshState(i, true);
            }
            else
            {
                SetStatus(_onTarget ? "Target someone first." : "Your character is not available.", true);
            }
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Remove every item (and so every dye) from all slots.");

        if (_status.Length > 0)
        {
            ImGui.SameLine();
            ImGui.TextColored(_statusError ? ErrorColor : SuccessColor, "   " + _status);
        }
    }

    // ---------- Left: one row per slot, like Glamourer's Equipment panel ----------

    private void DrawSlots(int? index)
    {
        // Three text lines per row (slot, item, patch), with the icon as tall as the row and dye buttons on the right.
        var lineH    = ImGui.GetTextLineHeight();
        var pad      = 3 * Scale();
        var iconSize = new Vector2(3 * lineH + 2 * pad);
        var dyeSize  = new Vector2(1.6f * lineH);
        var spacing  = ImGui.GetStyle().ItemSpacing.X;
        var dyeArea  = 2 * dyeSize.X + 2 * spacing;
        foreach (var slot in GearCatalog.Slots)
        {
            var state = _state.GetValueOrDefault(slot);
            var item  = _catalog.Find(slot, state?.ItemId ?? 0);

            var start = ImGui.GetCursorPos();
            ImGui.PushID((int)slot);
            var rowWidth = Math.Max(1, ImGui.GetContentRegionAvail().X - dyeArea);
            if (ImGui.Selectable("##slot", slot == _slot, ImGuiSelectableFlags.None, new Vector2(rowWidth, iconSize.Y)))
            {
                if (slot != _slot)
                    _scrollToCurrent = 2;
                _slot = slot;
            }

            var hovered = ImGui.IsItemHovered();
            if (hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
                ApplyToSlot(index, slot, 0, [0, 0], $"Removed {SlotName(slot)}.");
            else if (hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Middle) && state != null && slot != GearSlot.Facewear)
                ApplyToSlot(index, slot, state.ItemId, new byte[state.Stains.Length], $"Removed dyes from {SlotName(slot)}.");

            var end = ImGui.GetCursorPos();

            // Icon.
            ImGui.SetCursorPos(start);
            DrawIcon(item?.Icon ?? 0, iconSize);

            // Slot label, item name, patch.
            var textX = start.X + iconSize.X + spacing;
            ImGui.SetCursorPos(new Vector2(textX, start.Y + pad));
            ImGui.TextColored(MutedColor, SlotName(slot));
            ImGui.SetCursorPos(new Vector2(textX, start.Y + pad + lineH));
            ImGui.TextUnformatted(item?.Name ?? (state == null || state.ItemId == 0 ? "Nothing" : $"Other item ({state.ItemId})"));
            ImGui.SetCursorPos(new Vector2(textX, start.Y + pad + 2 * lineH));
            if (item != null)
                ImGui.TextColored(HeaderColor, $"Patch {item.Patch.Version}");

            if (hovered)
            {
                var info = item != null
                    ? $"{ItemInfo(slot, item)}{StainText(state)}\n\n"
                    : string.Empty;
                ImGui.SetTooltip(info + "Left-click: browse this slot\nRight-click: remove the item"
                  + (slot == GearSlot.Facewear ? string.Empty : "\nMiddle-click: remove dyes"));
            }

            // Dye buttons, one per dye channel.
            if (slot != GearSlot.Facewear && state != null && state.ItemId != 0)
            {
                var channels = Math.Max(1, Math.Min(2, (int)(item?.DyeCount ?? 2)));
                for (var ch = 0; ch < channels; ++ch)
                {
                    ImGui.SetCursorPos(new Vector2(start.X + rowWidth + spacing + ch * (dyeSize.X + spacing),
                        start.Y + (iconSize.Y - dyeSize.Y) / 2));
                    var stain = ch < state.Stains.Length ? state.Stains[ch] : (byte)0;
                    if (DyeButton($"##dye{ch}", stain, dyeSize, item?.DyeCount == 0))
                    {
                        _dyeTarget = (slot, ch);
                        _dyeSearch = string.Empty;
                        ImGui.OpenPopup("##dyepicker");
                    }
                }
            }

            if (_dyeTarget?.Slot == slot)
                DrawDyePopup(index, state);

            ImGui.PopID();
            ImGui.SetCursorPos(end);
        }
    }

    private bool DyeButton(string id, byte stain, Vector2 size, bool notDyeable)
    {
        var pos     = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton(id, size);
        var hovered = ImGui.IsItemHovered();
        var draw    = ImGui.GetWindowDrawList();
        if (stain != 0 && _stains.TryGetValue(stain, out var s))
        {
            draw.AddRectFilled(pos, pos + size, s.Abgr, 4);
        }
        else
        {
            draw.AddRectFilled(pos, pos + size, ImGui.GetColorU32(ImGuiCol.FrameBg), 4);
            // A diagonal line marks "no dye".
            draw.AddLine(pos + new Vector2(3, size.Y - 3), pos + new Vector2(size.X - 3, 3), ImGui.GetColorU32(ImGuiCol.TextDisabled), 1.5f);
        }

        draw.AddRect(pos, pos + size, hovered ? 0xFFFFFFFF : 0x80000000, 4, ImDrawFlags.None, hovered ? 2 : 1);
        if (hovered)
        {
            var name = stain != 0 && _stains.TryGetValue(stain, out var n) ? n.Name : "No dye";
            ImGui.SetTooltip(notDyeable ? $"{name}\n(This item normally can't be dyed.)" : $"{name}\nClick to try a dye.");
        }

        return clicked;
    }

    private void DrawDyePopup(int? index, SlotState? state)
    {
        if (!ImGui.BeginPopup("##dyepicker"))
        {
            return;
        }

        var (slot, channel) = _dyeTarget!.Value;
        ImGui.TextColored(HeaderColor, $"{SlotName(slot)}, dye {channel + 1}");
        ImGui.SetNextItemWidth(260 * Scale());
        ImGui.InputTextWithHint("##dyesearch", "Search dyes...", ref _dyeSearch, 64);

        var size    = new Vector2(1.6f * ImGui.GetTextLineHeight());
        var perRow  = 10;
        var current = state != null && channel < state.Stains.Length ? state.Stains[channel] : (byte)0;
        byte? pick  = null;

        if (ImGui.Button("No dye"))
            pick = 0;

        var n = 0;
        foreach (var (id, _, name) in _stainList)
        {
            if (_dyeSearch.Length > 0 && !name.Contains(_dyeSearch, StringComparison.OrdinalIgnoreCase))
                continue;

            if (n++ % perRow != 0)
                ImGui.SameLine();
            if (DyeButton($"##s{id}", id, size, false))
                pick = id;
            if (id == current)
            {
                var min = ImGui.GetItemRectMin();
                ImGui.GetWindowDrawList().AddRect(min - Vector2.One * 2, ImGui.GetItemRectMax() + Vector2.One * 2, 0xFF40D0FF, 4, ImDrawFlags.None, 2);
            }
        }

        if (pick is { } p && state != null)
        {
            var stains = state.Stains.Length >= 2 ? (byte[])state.Stains.Clone() : [state.Stains.FirstOrDefault(), 0];
            stains[channel] = p;
            var dyeName = p == 0 ? "no dye" : _stains[p].Name;
            ApplyToSlot(index, slot, state.ItemId, stains, $"Dyed {SlotName(slot)} {dyeName}.");
            // Keep the popup open so several dyes can be tried in a row; the state refresh updates the buttons.
        }

        ImGui.EndPopup();
    }

    private void ApplyToSlot(int? index, GearSlot slot, ulong itemId, byte[] stains, string success)
    {
        if (index is not { } i)
        {
            SetStatus(_onTarget ? "Target someone first." : "Your character is not available.", true);
            return;
        }

        var error = _glamourer.SetItem(i, slot, itemId, stains);
        SetStatus(error.Length == 0 ? success : error, error.Length > 0);
        RefreshState(i, true);
    }

    private string StainText(SlotState? state)
    {
        if (state == null)
            return string.Empty;

        var names = state.Stains.Where(s => s != 0 && _stains.ContainsKey(s)).Select(s => _stains[s].Name).ToList();
        return names.Count == 0 ? string.Empty : "\nDyes: " + string.Join(", ", names);
    }

    // ---------- Right: release-ordered item list for the selected slot ----------

    private void DrawPicker(int? index)
    {
        RebuildRows();

        ImGui.TextColored(HeaderColor, SlotName(_slot));
        ImGui.SameLine();
        ImGui.TextColored(MutedColor, $"{_itemCount:N0} items, {(_byItemId ? "by item ID" : "by release")}");
        ImGui.SameLine(ImGui.GetContentRegionAvail().X + ImGui.GetCursorPosX() - 110 * Scale());
        if (ImGui.Button("Remove item", new Vector2(110 * Scale(), 0)))
            Apply(index, null);

        ImGui.SetNextItemWidth(-1);
        if (ImGui.InputTextWithHint("##search", "Search items...", ref _search, 128))
            _scrollToCurrent = 0;

        ImGui.SetNextItemWidth(190 * Scale());
        if (ImGui.BeginCombo("##expansion", _expansion < 0 ? "All expansions" : GearCatalog.ExpansionName(_expansion)))
        {
            if (ImGui.Selectable("All expansions", _expansion < 0))
                _expansion = -1;
            foreach (var e in _catalog.Expansions)
            {
                if (ImGui.Selectable(GearCatalog.ExpansionName(e), e == _expansion))
                    _expansion = e;
            }

            ImGui.EndCombo();
        }

        ImGui.SameLine();
        var ownedOnly = _config.OwnedOnly;
        if (ImGui.Checkbox("Owned", ref ownedOnly))
        {
            _config.OwnedOnly = ownedOnly;
            _pi.SavePluginConfig(_config);
            _scrollToCurrent = 0;
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(_slot == GearSlot.Facewear ? "Only list facewear you have unlocked." : "Only list gear you own: inventory, armoury chest, saddlebags, glamour dresser and armoire.\n"
              + "The dresser and armoire are remembered from the last time you opened them"
              + (_owned.DresserKnown && _owned.ArmoireKnown ? "." : " (open them once, they are not known yet)."));
        ImGui.SameLine();
        ImGui.Checkbox("Newest first", ref _newestFirst);
        ImGui.SameLine();
        ImGui.Checkbox("By item ID", ref _byItemId);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Off: sort by the patch each item was released in (most accurate).\n"
              + "On: sort by the game's item ID, which mostly but not always follows release order.");
        if (IsWeaponSlot)
        {
            ImGui.SameLine();
            ImGui.Checkbox("Same weapon type", ref _sameWeaponType);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Only list weapons of the type you have in this slot now, like Glamourer does.");
        }

        ImGui.Separator();
        DrawList(index);
    }

    private void RebuildRows()
    {
        var weaponCategory = IsWeaponSlot && _sameWeaponType && _catalog.ById.TryGetValue((uint)CurrentItem(_slot), out var cur)
            ? cur.UiCategory
            : 0u;
        if (_config.OwnedOnly)
            _owned.Refresh();
        var key = $"{_slot}|{_search}|{_expansion}|{_newestFirst}|{_byItemId}|{weaponCategory}|{_config.OwnedOnly}|{(_config.OwnedOnly ? _owned.Count : 0)}";
        if (key == _rowsKey)
            return;

        _rowsKey = key;
        _rows.Clear();

        IEnumerable<GearItem> items = _catalog.For(_slot);
        if (_expansion >= 0)
            items = items.Where(i => i.Patch.Major == _expansion);
        if (weaponCategory != 0)
            items = items.Where(i => i.UiCategory == weaponCategory);
        if (_config.OwnedOnly)
            items = items.Where(i => _slot == GearSlot.Facewear ? _owned.OwnsFacewear(i.Id) : _owned.Owns(i.Id));
        if (_search.Length > 0)
            items = items.Where(i => i.Name.Contains(_search, StringComparison.OrdinalIgnoreCase));

        var list = items.ToList();
        list.Sort(_byItemId ? GearCatalog.CompareById : GearCatalog.Compare);
        if (_newestFirst)
            list.Reverse();
        _itemCount = list.Count;

        PatchInfo? last = null;
        foreach (var item in list)
        {
            if (!_byItemId && item.Patch.Name != last?.Name)
            {
                last = item.Patch;
                _rows.Add((item.Patch.Name, null));
            }

            _rows.Add((null, item));
        }
    }

    private void DrawList(int? index)
    {
        if (!ImGui.BeginChild("##items", new Vector2(-1, -1), false))
        {
            ImGui.EndChild();
            return;
        }

        var iconSize = new Vector2(ImGui.GetTextLineHeight() * 2.4f);
        var rowH     = iconSize.Y + ImGui.GetStyle().ItemSpacing.Y;
        var current  = CurrentItem(_slot);

        if (_scrollToCurrent > 0)
        {
            // Done over two frames, because the list height is only known after the first one.
            --_scrollToCurrent;
            var at = _rows.FindIndex(r => r.Item?.Id == current);
            ImGui.SetScrollY(at < 0 ? 0 : Math.Max(0, at * rowH - ImGui.GetWindowHeight() / 2));
        }

        var first = Math.Max(0, (int)(ImGui.GetScrollY() / rowH) - 1);
        var last  = Math.Min(_rows.Count, first + (int)(ImGui.GetWindowHeight() / rowH) + 3);

        for (var i = first; i < last; ++i)
        {
            var y = i * rowH;
            var (header, item) = _rows[i];
            if (item == null)
            {
                ImGui.SetCursorPos(new Vector2(ImGui.GetStyle().FramePadding.X, y + iconSize.Y - ImGui.GetTextLineHeightWithSpacing()));
                ImGui.TextColored(HeaderColor, header!);
                var p = ImGui.GetCursorScreenPos();
                ImGui.GetWindowDrawList().AddLine(p - new Vector2(0, 2), p + new Vector2(ImGui.GetContentRegionAvail().X, -2),
                    ImGui.GetColorU32(ImGuiCol.Separator));
                continue;
            }

            ImGui.SetCursorPosY(y);
            var start = ImGui.GetCursorPos();
            if (ImGui.Selectable($"##{item.Id}", item.Id == current, ImGuiSelectableFlags.None, new Vector2(0, iconSize.Y)))
                Apply(index, item);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(ItemInfo(_slot, item));

            ImGui.SetCursorPos(start);
            DrawIcon(item.Icon, iconSize);
            var textX = start.X + iconSize.X + ImGui.GetStyle().ItemSpacing.X;
            var mid   = (iconSize.Y - 2 * ImGui.GetTextLineHeight()) / 2;
            ImGui.SetCursorPos(new Vector2(textX, y + mid));
            ImGui.TextUnformatted(item.Name);
            ImGui.SetCursorPos(new Vector2(textX, y + mid + ImGui.GetTextLineHeight()));
            ImGui.TextColored(MutedColor, _slot == GearSlot.Facewear
                ? $"Patch {item.Patch.Version}"
                : $"Patch {item.Patch.Version}  ·  i{item.ItemLevel}");
        }

        ImGui.SetCursorPos(new Vector2(0, _rows.Count * rowH));
        ImGui.Dummy(new Vector2(1, 0));
        ImGui.EndChild();
    }

    private void DrawIcon(uint icon, Vector2 size)
    {
        if (icon == 0)
        {
            var p = ImGui.GetCursorScreenPos();
            ImGui.GetWindowDrawList().AddRectFilled(p, p + size, ImGui.GetColorU32(ImGuiCol.FrameBg), 6);
            ImGui.Dummy(size);
            return;
        }

        var wrap = _textures.GetFromGameIcon(new GameIconLookup(icon)).GetWrapOrEmpty();
        ImGui.Image(wrap.Handle, size);
    }

    private void Apply(int? index, GearItem? item)
    {
        if (index is not { } i)
        {
            SetStatus(_onTarget ? "Target someone first." : "Your character is not available.", true);
            return;
        }

        var error = _glamourer.SetItem(i, _slot, item?.Id ?? 0);
        SetStatus(error.Length == 0 ? item == null ? $"Removed {SlotName(_slot)}." : $"Applied {item.Name}." : error, error.Length > 0);
        RefreshState(i, true);
    }

    private void SetStatus(string text, bool error)
    {
        _status      = text;
        _statusError = error;
    }

    private static string ItemInfo(GearSlot slot, GearItem item)
        => slot == GearSlot.Facewear
            ? $"{item.Name}\n{item.Patch.Name}"
            : $"{item.Name}\n{item.Patch.Name}\nItem level {item.ItemLevel}  ·  Item ID {item.Id}";

    private static string SlotName(GearSlot slot)
        => slot switch
        {
            GearSlot.MainHand => "Main Hand",
            GearSlot.OffHand  => "Off Hand",
            GearSlot.Ears     => "Earrings",
            GearSlot.Neck     => "Necklace",
            GearSlot.Wrists   => "Bracelets",
            GearSlot.RFinger  => "Right Ring",
            GearSlot.LFinger  => "Left Ring",
            _                 => slot.ToString(),
        };
}
