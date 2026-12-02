using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Plugin.Services;
using Newtonsoft.Json.Linq;

namespace GlamourerReleaseOrder;

/// <summary> The Customization tab: hairstyles and face paints in release order. </summary>
public sealed class CustomizeTab(CustomizeCatalog catalog, GlamourerIpc glamourer, ITextureProvider textures)
{
    private static readonly (CustomizeKind Kind, string Key, string Label)[] Features =
    [
        (CustomizeKind.Hairstyle, "Hairstyle", "Hairstyle"),
        (CustomizeKind.FacePaint, "FacePaint", "Face Paint"),
    ];

    private int    _selected    = 0;
    private string _search      = string.Empty;
    private bool   _newestFirst = true;
    private int    _scrollToCurrent = 2;

    private readonly List<(string? Header, CustomizeOption? Option)> _rows = new();
    private string _rowsKey = string.Empty;

    /// <summary> Draws the tab. Returns a status message after applying something. </summary>
    public (string Text, bool Error)? Draw(int? index, JObject? state)
    {
        if (state == null)
        {
            ImGui.TextColored(PickerWindow.MutedColor, "No character selected, or Glamourer has no state for it yet.");
            return null;
        }

        var clan   = GlamourerIpc.ReadCustomize(state, "Clan") ?? 0;
        var gender = GlamourerIpc.ReadCustomize(state, "Gender") ?? 0;
        if (clan == 0)
        {
            ImGui.TextColored(PickerWindow.MutedColor, "This character's clan could not be read from Glamourer.");
            return null;
        }

        (string, bool)? result = null;
        if (ImGui.BeginChild("##features", new Vector2(300 * PickerWindow.Scale(), -1), true))
        {
            DrawFeatures(state, clan, gender);
            ImGui.Spacing();
            ImGui.Separator();
            ImGui.TextWrapped("Height, face, colors and everything else are in Glamourer's own Customization panel.");
            if (ImGui.Button("Open Glamourer"))
                glamourer.OpenGlamourer();
        }

        ImGui.EndChild();

        ImGui.SameLine();
        if (ImGui.BeginChild("##options", new Vector2(-1, -1), true))
            result = DrawPicker(index, state, clan, gender);
        ImGui.EndChild();
        return result;
    }

    private void DrawFeatures(JObject state, byte clan, byte gender)
    {
        var lineH    = ImGui.GetTextLineHeight();
        var pad      = 3 * PickerWindow.Scale();
        var iconSize = new Vector2(3 * lineH + 2 * pad);
        for (var f = 0; f < Features.Length; ++f)
        {
            var (kind, key, label) = Features[f];
            var value   = GlamourerIpc.ReadCustomize(state, key) ?? 0;
            var current = catalog.Get(kind, clan, gender).FirstOrDefault(o => o.Value == value);

            var start = ImGui.GetCursorPos();
            ImGui.PushID(f);
            if (ImGui.Selectable("##feature", f == _selected, ImGuiSelectableFlags.None, new Vector2(0, iconSize.Y)))
            {
                if (f != _selected)
                    _scrollToCurrent = 2;
                _selected = f;
            }

            ImGui.PopID();
            var end = ImGui.GetCursorPos();

            ImGui.SetCursorPos(start);
            DrawIcon(current?.Icon ?? 0, iconSize);
            var textX = start.X + iconSize.X + ImGui.GetStyle().ItemSpacing.X;
            ImGui.SetCursorPos(new Vector2(textX, start.Y + pad));
            ImGui.TextColored(PickerWindow.MutedColor, label);
            ImGui.SetCursorPos(new Vector2(textX, start.Y + pad + lineH));
            ImGui.TextUnformatted(current?.Name ?? (value == 0 ? "None" : $"#{value}"));
            ImGui.SetCursorPos(new Vector2(textX, start.Y + pad + 2 * lineH));
            if (current != null)
                ImGui.TextColored(PickerWindow.HeaderColor, PatchLabel(current.Patch));
            ImGui.SetCursorPos(end);
        }
    }

    private (string, bool)? DrawPicker(int? index, JObject state, byte clan, byte gender)
    {
        var (kind, key, label) = Features[_selected];
        var options = catalog.Get(kind, clan, gender);
        var current = GlamourerIpc.ReadCustomize(state, key) ?? 0;
        RebuildRows(kind, options, clan, gender);

        ImGui.TextColored(PickerWindow.HeaderColor, label);
        ImGui.SameLine();
        ImGui.TextColored(PickerWindow.MutedColor, $"{options.Count} for this race and gender, by release");

        ImGui.SetNextItemWidth(-1);
        if (ImGui.InputTextWithHint("##csearch", "Search...", ref _search, 128))
            _scrollToCurrent = 0;
        ImGui.Checkbox("Newest first##c", ref _newestFirst);
        ImGui.Separator();

        if (options.Count == 0)
        {
            ImGui.TextColored(PickerWindow.MutedColor, "Nothing found for this race and gender.");
            return null;
        }

        (string, bool)? result = null;
        if (!ImGui.BeginChild("##clist", new Vector2(-1, -1), false))
        {
            ImGui.EndChild();
            return null;
        }

        var iconSize = new Vector2(ImGui.GetTextLineHeight() * 3.2f);
        var rowH     = iconSize.Y + ImGui.GetStyle().ItemSpacing.Y;
        if (_scrollToCurrent > 0)
        {
            --_scrollToCurrent;
            var at = _rows.FindIndex(r => r.Option?.Value == current);
            ImGui.SetScrollY(at < 0 ? 0 : Math.Max(0, at * rowH - ImGui.GetWindowHeight() / 2));
        }

        var first = Math.Max(0, (int)(ImGui.GetScrollY() / rowH) - 1);
        var last  = Math.Min(_rows.Count, first + (int)(ImGui.GetWindowHeight() / rowH) + 3);
        for (var i = first; i < last; ++i)
        {
            var y = i * rowH;
            var (header, option) = _rows[i];
            if (option == null)
            {
                ImGui.SetCursorPos(new Vector2(ImGui.GetStyle().FramePadding.X, y + iconSize.Y - ImGui.GetTextLineHeightWithSpacing()));
                ImGui.TextColored(PickerWindow.HeaderColor, header!);
                var p = ImGui.GetCursorScreenPos();
                ImGui.GetWindowDrawList().AddLine(p - new Vector2(0, 2), p + new Vector2(ImGui.GetContentRegionAvail().X, -2),
                    ImGui.GetColorU32(ImGuiCol.Separator));
                continue;
            }

            ImGui.SetCursorPosY(y);
            var start = ImGui.GetCursorPos();
            if (ImGui.Selectable($"##{option.Value}", option.Value == current, ImGuiSelectableFlags.None, new Vector2(0, iconSize.Y)))
            {
                if (index is not { } idx)
                {
                    result = ("Your character is not available.", true);
                }
                else
                {
                    var error = glamourer.SetCustomize(idx, key, option.Value);
                    result = error.Length == 0 ? ($"Applied {option.Name}.", false) : (error, true);
                }
            }

            if (ImGui.IsItemHovered())
                ImGui.SetTooltip($"{option.Name}\n{option.Patch.Name}\nValue {option.Value}");

            ImGui.SetCursorPos(start);
            DrawIcon(option.Icon, iconSize);
            var textX = start.X + iconSize.X + ImGui.GetStyle().ItemSpacing.X;
            var mid   = (iconSize.Y - 2 * ImGui.GetTextLineHeight()) / 2;
            ImGui.SetCursorPos(new Vector2(textX, y + mid));
            ImGui.TextUnformatted(option.Name);
            ImGui.SetCursorPos(new Vector2(textX, y + mid + ImGui.GetTextLineHeight()));
            ImGui.TextColored(PickerWindow.MutedColor, PatchLabel(option.Patch));
        }

        ImGui.SetCursorPos(new Vector2(0, _rows.Count * rowH));
        ImGui.Dummy(new Vector2(1, 0));
        ImGui.EndChild();
        return result;
    }

    private void RebuildRows(CustomizeKind kind, IReadOnlyList<CustomizeOption> options, byte clan, byte gender)
    {
        var key = $"{kind}|{clan}|{gender}|{_search}|{_newestFirst}|{options.Count}";
        if (key == _rowsKey)
            return;

        _rowsKey = key;
        _rows.Clear();
        var list = options.Where(o => _search.Length == 0 || o.Name.Contains(_search, StringComparison.OrdinalIgnoreCase)).ToList();
        if (_newestFirst)
            list.Reverse();

        string? last = null;
        foreach (var option in list)
        {
            if (option.Patch.Name != last)
            {
                last = option.Patch.Name;
                _rows.Add((last, null));
            }

            _rows.Add((null, option));
        }
    }

    private static string PatchLabel(PatchInfo patch)
        => patch.Id == CustomizeCatalog.Base.Id ? "Character creation" : $"Patch {patch.Version}";

    private void DrawIcon(uint icon, Vector2 size)
    {
        if (icon == 0)
        {
            var p = ImGui.GetCursorScreenPos();
            ImGui.GetWindowDrawList().AddRectFilled(p, p + size, ImGui.GetColorU32(ImGuiCol.FrameBg), 6);
            ImGui.Dummy(size);
            return;
        }

        ImGui.Image(textures.GetFromGameIcon(new GameIconLookup(icon)).GetWrapOrEmpty().Handle, size);
    }
}
