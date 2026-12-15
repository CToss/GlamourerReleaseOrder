using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace GlamourerReleaseOrder;

/// <summary> The Dyes tab: pick a color, get matching dyes in a color scheme, and dye several slots at once. </summary>
public sealed class DyeTab
{
    private sealed record Dye(byte Id, string Name, Vector3 Rgb, uint Abgr, Vector3 Lab, bool Metallic, byte Shade, byte Sub);

    private static readonly string[] Schemes =
        ["Monochrome", "Complementary", "Analogous", "Triadic", "Split complementary"];

    private static readonly GearSlot[] DyeSlots =
    [
        GearSlot.Head, GearSlot.Body, GearSlot.Hands, GearSlot.Legs, GearSlot.Feet, GearSlot.MainHand, GearSlot.OffHand,
    ];

    private readonly GearCatalog  _catalog;
    private readonly GlamourerIpc _glamourer;
    private readonly List<Dye>    _dyes = new();
    private readonly Dictionary<byte, Dye> _byId = new();

    private Vector3 _color = new(0.55f, 0.20f, 0.25f);
    private int     _scheme = 1;
    private bool    _metallic = true;
    private bool    _applyOnClick = true;
    private byte    _main;
    private byte    _accent;
    private readonly HashSet<GearSlot> _selected = [GearSlot.Head, GearSlot.Body, GearSlot.Hands, GearSlot.Legs, GearSlot.Feet];

    // Suggestions are rebuilt when the color, scheme or filter changes.
    private string _key = string.Empty;
    private readonly List<(string Label, Vector3 Target, List<Dye> Matches)> _groups = new();

    public DyeTab(IDataManager data, GearCatalog catalog, GlamourerIpc glamourer)
    {
        _catalog   = catalog;
        _glamourer = glamourer;
        foreach (var stain in data.GetExcelSheet<Stain>())
        {
            var name = stain.Name.ExtractText();
            if (stain.RowId is 0 or > 255 || name.Length == 0)
                continue;

            var c   = stain.Color;
            var rgb = new Vector3(((c >> 16) & 0xFF) / 255f, ((c >> 8) & 0xFF) / 255f, (c & 0xFF) / 255f);
            var dye = new Dye((byte)stain.RowId, name, rgb, ToAbgr(rgb), ToLab(rgb), stain.IsMetallic, stain.Shade, stain.SubOrder);
            _dyes.Add(dye);
            _byId[dye.Id] = dye;
        }

        _dyes.Sort((a, b) => a.Shade != b.Shade ? a.Shade.CompareTo(b.Shade) : a.Sub.CompareTo(b.Sub));
    }

    /// <summary> Draws the tab. Returns a status message after applying something. </summary>
    public (string Text, bool Error)? Draw(int? index, IReadOnlyDictionary<GearSlot, SlotState> state)
    {
        (string, bool)? result = null;
        if (ImGui.BeginChild("##dyecolor", new Vector2(320 * PickerWindow.Scale(), -1), true, ImGuiWindowFlags.AlwaysVerticalScrollbar))
            DrawColorPicker(state);
        ImGui.EndChild();

        ImGui.SameLine();
        if (ImGui.BeginChild("##dyeright", new Vector2(-1, -1), true))
        {
            Rebuild();
            DrawPalette();
            ImGui.Spacing();
            ImGui.Separator();
            result = DrawSlots(index, state);
            ImGui.Spacing();
            ImGui.Separator();
            result = DrawSuggestions(index, state) ?? result;
        }

        ImGui.EndChild();
        return result;
    }

    // ---------- Left: the color and the scheme ----------

    private void DrawColorPicker(IReadOnlyDictionary<GearSlot, SlotState> state)
    {
        ImGui.TextColored(PickerWindow.HeaderColor, "Pick a color");
        // A fixed width: sized to the space left, the wheel's height turned the panel's scrollbar on and off every frame,
        // which resized the wheel each time and made it flicker.
        var style = ImGui.GetStyle();
        ImGui.SetNextItemWidth(320 * PickerWindow.Scale() - 2 * style.WindowPadding.X - style.ScrollbarSize - 2);
        ImGui.ColorPicker3("##color", ref _color,
            ImGuiColorEditFlags.NoSidePreview | ImGuiColorEditFlags.NoSmallPreview | ImGuiColorEditFlags.NoTooltip
          | ImGuiColorEditFlags.PickerHueWheel);

        ImGui.Spacing();
        ImGui.TextColored(PickerWindow.MutedColor, "Or start from a dye you are wearing:");
        var size = new Vector2(1.6f * ImGui.GetTextLineHeight());
        var n    = 0;
        foreach (var slot in DyeSlots)
        {
            if (!state.TryGetValue(slot, out var s))
                continue;
            foreach (var stain in s.Stains.Where(x => x != 0).Distinct())
            {
                if (!_byId.TryGetValue(stain, out var dye))
                    continue;
                if (n++ % 8 != 0)
                    ImGui.SameLine();
                if (Ui.Swatch($"##worn{slot}{stain}", dye.Abgr, size, $"{dye.Name}\nUse this color"))
                    _color = dye.Rgb;
            }
        }

        if (n == 0)
            ImGui.TextColored(PickerWindow.MutedColor, "(nothing dyed right now)");

        ImGui.Spacing();
        ImGui.TextColored(PickerWindow.HeaderColor, "Color scheme");
        ImGui.SetNextItemWidth(-1);
        ImGui.Combo("##scheme", ref _scheme, Schemes, Schemes.Length);
        ImGui.Checkbox("Include metallic dyes", ref _metallic);
        ImGui.Spacing();
        ImGui.TextWrapped("Main goes in each item's first dye channel, accent in the second. Click a suggested dye to make it the main color, "
          + "right-click it to make it the accent.");
    }

    // ---------- Right: main and accent, the slots, then all suggestions ----------

    private void DrawPalette()
    {
        var size = new Vector2(2.2f * ImGui.GetTextLineHeight());
        ImGui.TextColored(PickerWindow.HeaderColor, "Palette");
        ImGui.SameLine();
        ImGui.TextColored(PickerWindow.MutedColor, $"({Schemes[_scheme].ToLowerInvariant()})");

        DrawPaletteEntry("Main", _main, size);
        ImGui.SameLine(0, 30 * PickerWindow.Scale());
        DrawPaletteEntry("Accent", _accent, size);
        ImGui.SameLine(0, 30 * PickerWindow.Scale());
        if (ImGui.Button("Swap"))
            (_main, _accent) = (_accent, _main);
    }

    private void DrawPaletteEntry(string label, byte id, Vector2 size)
    {
        var dye = _byId.GetValueOrDefault(id);
        ImGui.BeginGroup();
        if (Ui.Swatch($"##pal{label}", dye?.Abgr ?? 0, size, dye == null ? "No dye" : $"{dye.Name}\nClick to use it as the picked color") && dye != null)
            _color = dye.Rgb;
        ImGui.SameLine();
        ImGui.BeginGroup();
        ImGui.TextColored(PickerWindow.MutedColor, label);
        ImGui.TextUnformatted(dye?.Name ?? "No dye");
        ImGui.EndGroup();
        ImGui.EndGroup();
    }

    private (string, bool)? DrawSlots(int? index, IReadOnlyDictionary<GearSlot, SlotState> state)
    {
        ImGui.TextColored(PickerWindow.HeaderColor, "Dye these slots");
        var n = 0;
        foreach (var slot in DyeSlots)
        {
            var s     = state.GetValueOrDefault(slot);
            var item  = s != null ? _catalog.ById.GetValueOrDefault((uint)s.ItemId) : null;
            var usable = s != null && s.ItemId != 0;
            if (n++ % 4 != 0)
                ImGui.SameLine(0, 18 * PickerWindow.Scale());
            var on = _selected.Contains(slot);
            if (!usable)
                ImGui.BeginDisabled();
            if (ImGui.Checkbox($"{SlotLabel(slot)}##dyeslot", ref on))
            {
                if (on) _selected.Add(slot);
                else _selected.Remove(slot);
            }

            if (!usable)
                ImGui.EndDisabled();
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip(!usable ? "Nothing in this slot."
                    : item == null ? "Item not in the list."
                    : $"{item.Name}\n{(item.DyeCount == 0 ? "Normally can't be dyed." : item.DyeCount == 1 ? "One dye channel (gets the main color)." : "Two dye channels.")}");
        }

        (string, bool)? result = null;
        if (ImGui.Button("Apply main + accent"))
            result = Apply(index, state, _main, _accent);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Dye 1 gets the main color, dye 2 the accent.");
        ImGui.SameLine();
        if (ImGui.Button("Main color only"))
            result = Apply(index, state, _main, _main);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Both dye channels get the main color.");
        ImGui.SameLine();
        if (ImGui.Button("Remove dyes"))
            result = Apply(index, state, 0, 0);
        return result;
    }

    private (string, bool) Apply(int? index, IReadOnlyDictionary<GearSlot, SlotState> state, byte first, byte second)
    {
        if (index is not { } i)
            return ("Your character is not available.", true);

        var done   = 0;
        var errors = new List<string>();
        foreach (var slot in DyeSlots.Where(_selected.Contains))
        {
            if (!state.TryGetValue(slot, out var s) || s.ItemId == 0)
                continue;
            var channels = _catalog.ById.TryGetValue((uint)s.ItemId, out var item) ? item.DyeCount : (byte)2;
            var stains   = new[] { first, channels >= 2 ? second : (byte)0 };
            var error    = _glamourer.SetItem(i, slot, s.ItemId, stains);
            if (error.Length == 0) ++done;
            else errors.Add($"{SlotLabel(slot)}: {error}");
        }

        if (errors.Count > 0)
            return (string.Join("  ", errors), true);
        return done == 0 ? ("Tick at least one slot with an item in it.", true) : ($"Dyed {done} slot{(done == 1 ? "" : "s")}.", false);
    }

    private (string, bool)? DrawSuggestions(int? index, IReadOnlyDictionary<GearSlot, SlotState> state)
    {
        ImGui.TextColored(PickerWindow.HeaderColor, "Matching dyes");
        ImGui.SameLine();
        ImGui.TextColored(PickerWindow.MutedColor, "closest first");
        ImGui.SameLine();
        ImGui.Checkbox("Dye ticked slots on click", ref _applyOnClick);
        if (!ImGui.BeginChild("##sugg", new Vector2(-1, -1), false))
        {
            ImGui.EndChild();
            return null;
        }

        (string, bool)? result = null;

        var size = new Vector2(1.9f * ImGui.GetTextLineHeight());
        foreach (var (label, target, matches) in _groups)
        {
            ImGui.PushID(label);
            Ui.Swatch("##target", ToAbgr(target), size * 0.7f, $"{label}: the exact color");
            ImGui.SameLine();
            ImGui.TextUnformatted(label);
            foreach (var dye in matches)
            {
                ImGui.SameLine();
                var tip = $"{dye.Name}{(dye.Metallic ? " (metallic)" : string.Empty)}\nClick: use as main\nRight-click: use as accent{(_applyOnClick ? "\n(dyes the ticked slots right away)" : string.Empty)}";
                if (Ui.Swatch($"##d{dye.Id}", dye.Abgr, size, tip, dye.Id == _main || dye.Id == _accent))
                {
                    _main = dye.Id;
                    if (_applyOnClick)
                        result = Apply(index, state, _main, _accent);
                }

                if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
                {
                    _accent = dye.Id;
                    if (_applyOnClick)
                        result = Apply(index, state, _main, _accent);
                }
            }

            ImGui.PopID();
        }

        ImGui.EndChild();
        return result;
    }

    private void Rebuild()
    {
        // Keyed on the color in whole 0-255 steps: the picker nudges the float values a little while the mouse is over it,
        // and rebuilding on every nudge reset the main and accent picks each frame, so clicks on the suggestions never stuck.
        var key = $"{ToAbgr(_color):X8}|{_scheme}|{_metallic}";
        if (key == _key)
            return;

        var first = _key.Length == 0;
        _key = key;
        _groups.Clear();
        foreach (var (label, target) in SchemeColors(_color, _scheme))
            _groups.Add((label, target, Closest(target, 7)));

        // Pick a fresh main and accent for the new color.
        _main   = _groups[0].Matches.FirstOrDefault()?.Id ?? (byte)0;
        _accent = _groups.Count > 1 ? _groups[1].Matches.FirstOrDefault(d => d.Id != _main)?.Id ?? (byte)0 : (byte)0;
        if (first && _accent == 0)
            _accent = _groups[0].Matches.Skip(1).FirstOrDefault()?.Id ?? (byte)0;
    }

    private List<Dye> Closest(Vector3 rgb, int count)
    {
        var lab = ToLab(rgb);
        return _dyes.Where(d => _metallic || !d.Metallic).OrderBy(d => Vector3.DistanceSquared(d.Lab, lab)).Take(count).ToList();
    }

    private static IEnumerable<(string, Vector3)> SchemeColors(Vector3 rgb, int scheme)
    {
        var (h, s, v) = ToHsv(rgb);
        Vector3 Hue(float deg) => Hsv(h + deg / 360f, s, v);
        yield return ("Base", rgb);
        switch (scheme)
        {
            case 0:
                yield return ("Lighter", Hsv(h, s * 0.6f, Math.Min(1, v + 0.25f)));
                yield return ("Darker", Hsv(h, Math.Min(1, s * 1.1f), v * 0.55f));
                break;
            case 1:
                yield return ("Complement", Hue(180));
                break;
            case 2:
                yield return ("Neighbor +30°", Hue(30));
                yield return ("Neighbor −30°", Hue(-30));
                break;
            case 3:
                yield return ("Triad +120°", Hue(120));
                yield return ("Triad −120°", Hue(-120));
                break;
            default:
                yield return ("Split +150°", Hue(150));
                yield return ("Split −150°", Hue(-150));
                break;
        }

        // Neutrals go with everything.
        yield return ("Neutral", new Vector3(v * 0.5f + 0.1f));
    }

    private static Vector3 Hsv(float h, float s, float v)
    {
        h -= MathF.Floor(h);
        s = Math.Clamp(s, 0, 1);
        v = Math.Clamp(v, 0, 1);
        var i = (int)(h * 6) % 6;
        var f = h * 6 - MathF.Floor(h * 6);
        var p = v * (1 - s);
        var q = v * (1 - f * s);
        var t = v * (1 - (1 - f) * s);
        return i switch
        {
            0 => new Vector3(v, t, p),
            1 => new Vector3(q, v, p),
            2 => new Vector3(p, v, t),
            3 => new Vector3(p, q, v),
            4 => new Vector3(t, p, v),
            _ => new Vector3(v, p, q),
        };
    }

    private static (float H, float S, float V) ToHsv(Vector3 c)
    {
        var max = MathF.Max(c.X, MathF.Max(c.Y, c.Z));
        var min = MathF.Min(c.X, MathF.Min(c.Y, c.Z));
        var d   = max - min;
        var h   = 0f;
        if (d > 0)
        {
            if (max == c.X) h = (c.Y - c.Z) / d % 6;
            else if (max == c.Y) h = (c.Z - c.X) / d + 2;
            else h = (c.X - c.Y) / d + 4;
            h /= 6;
            if (h < 0) h += 1;
        }

        return (h, max == 0 ? 0 : d / max, max);
    }

    private static uint ToAbgr(Vector3 rgb)
        => 0xFF000000u | ((uint)(rgb.Z * 255 + 0.5f) << 16) | ((uint)(rgb.Y * 255 + 0.5f) << 8) | (uint)(rgb.X * 255 + 0.5f);

    /// <summary> sRGB to CIE Lab (D65), so "closest" matches what the eye sees. </summary>
    private static Vector3 ToLab(Vector3 rgb)
    {
        static float Lin(float c) => c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);
        var r = Lin(rgb.X);
        var g = Lin(rgb.Y);
        var b = Lin(rgb.Z);
        var x = (0.4124f * r + 0.3576f * g + 0.1805f * b) / 0.95047f;
        var y = 0.2126f * r + 0.7152f * g + 0.0722f * b;
        var z = (0.0193f * r + 0.1192f * g + 0.9505f * b) / 1.08883f;
        static float F(float t) => t > 0.008856f ? MathF.Cbrt(t) : 7.787f * t + 16f / 116f;
        var fx = F(x);
        var fy = F(y);
        var fz = F(z);
        return new Vector3(116 * fy - 16, 500 * (fx - fy), 200 * (fy - fz));
    }

    private static string SlotLabel(GearSlot slot)
        => slot switch
        {
            GearSlot.MainHand => "Main Hand",
            GearSlot.OffHand  => "Off Hand",
            _                 => slot.ToString(),
        };
}
