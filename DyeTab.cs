using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace GlamourerReleaseOrder;

/// <summary> The Dyes tab: the game's dyes grouped like its dye window, a main and accent pick, matching suggestions, and dyeing
/// several slots at once. </summary>
public sealed class DyeTab
{
    private sealed record Dye(byte Id, string Name, Vector3 Rgb, uint Abgr, Vector3 Lab, bool Metallic, byte Shade, byte Sub);

    private static readonly string[] Schemes =
        ["Same color family", "Contrast (opposite color)", "Neighbor colors", "Three-way mix", "Soft contrast"];

    private static readonly GearSlot[] DyeSlots =
    [
        GearSlot.Head, GearSlot.Body, GearSlot.Hands, GearSlot.Legs, GearSlot.Feet, GearSlot.MainHand, GearSlot.OffHand,
    ];

    private const uint MainOutline   = 0xFF40D0FF; // Gold.
    private const uint AccentOutline = 0xFFFFC040; // Light blue.

    private readonly GearCatalog  _catalog;
    private readonly GlamourerIpc _glamourer;
    private readonly List<Dye>    _dyes = new();
    private readonly Dictionary<byte, Dye> _byId = new();
    private readonly List<(string Name, List<Dye> Dyes)> _families = new();

    private string  _search = string.Empty;
    private int     _scheme = 1;
    private bool    _metallic = true;
    private bool    _applyOnClick = true;
    private byte    _main;
    private byte    _accent;
    private Vector3 _custom = new(0.55f, 0.20f, 0.25f);
    private readonly HashSet<GearSlot> _selected = [GearSlot.Head, GearSlot.Body, GearSlot.Hands, GearSlot.Legs, GearSlot.Feet];

    // Suggestions are rebuilt when the main dye, scheme or filter changes.
    private string _key = string.Empty;
    private readonly List<(string Label, Vector3 Target, List<Dye> Matches)> _groups = new();

    // Set by a click during the frame, applied at the end of it.
    private (string, bool)? _result;
    private int? _index;
    private IReadOnlyDictionary<GearSlot, SlotState> _state = new Dictionary<GearSlot, SlotState>();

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

        // Same order as the game's dye window: by shade family, then by position inside it.
        _dyes.Sort((a, b) => a.Shade != b.Shade ? a.Shade.CompareTo(b.Shade) : a.Sub.CompareTo(b.Sub));
        foreach (var group in _dyes.GroupBy(d => d.Shade))
            _families.Add((FamilyName(group.Key, group.ToList()), group.ToList()));
    }

    /// <summary> Draws the tab. Returns a status message after applying something. </summary>
    public (string Text, bool Error)? Draw(int? index, IReadOnlyDictionary<GearSlot, SlotState> state)
    {
        _result = null;
        _index  = index;
        _state  = state;

        if (ImGui.BeginChild("##dyelist", new Vector2(340 * PickerWindow.Scale(), -1), true))
            DrawDyeList();
        ImGui.EndChild();

        ImGui.SameLine();
        if (ImGui.BeginChild("##dyeright", new Vector2(-1, -1), true))
        {
            Rebuild();
            DrawHowTo();
            ImGui.Separator();
            DrawSlots();
            ImGui.Spacing();
            ImGui.Separator();
            DrawPalette();
            ImGui.Spacing();
            ImGui.Separator();
            DrawSuggestions();
            ImGui.Spacing();
            DrawCustomColor();
        }

        ImGui.EndChild();
        return _result;
    }

    // ---------- Picking ----------

    /// <summary> One dye square. In the full list a click sets color 1 and a right-click color 2; in the suggestions
    /// (which go with color 1) it is the other way round. </summary>
    private void DyeSwatch(string id, Dye dye, Vector2 size, bool suggestion = false)
    {
        var outline = dye.Id == _main ? MainOutline : dye.Id == _accent ? AccentOutline : 0u;
        var left    = suggestion ? "color 2" : "color 1";
        var right   = suggestion ? "color 1" : "color 2";
        var tip     = $"{dye.Name}{(dye.Metallic ? " (metallic)" : string.Empty)}"
          + (dye.Id == _main ? "\n(now your color 1)" : dye.Id == _accent ? "\n(now your color 2)" : string.Empty)
          + $"\nClick: use as {left}\nRight-click: use as {right}";
        switch (Ui.SwatchClick(id, dye.Abgr, size, tip, outline))
        {
            case ImGuiMouseButton.Left:
                Pick(dye.Id, suggestion);
                break;
            case ImGuiMouseButton.Right:
                Pick(dye.Id, !suggestion);
                break;
        }
    }

    private void Pick(byte id, bool accent)
    {
        if (accent) _accent = id;
        else _main = id;
        if (_applyOnClick)
            _result = Apply(_main, _accent);
    }

    // ---------- Left: every dye, grouped like the game's dye window ----------

    private void DrawDyeList()
    {
        ImGui.TextColored(PickerWindow.HeaderColor, "All dyes");
        ImGui.SameLine();
        ImGui.TextColored(PickerWindow.MutedColor, "click = color 1, right-click = color 2");
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##dyesearch", "Search dyes...", ref _search, 64);
        ImGui.Checkbox("Include metallic dyes", ref _metallic);
        ImGui.Separator();

        if (!ImGui.BeginChild("##dyegrid", new Vector2(-1, -1), false))
        {
            ImGui.EndChild();
            return;
        }

        var size    = new Vector2(1.9f * ImGui.GetTextLineHeight());
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var perRow  = Math.Max(1, (int)((ImGui.GetContentRegionAvail().X + spacing) / (size.X + spacing)));
        foreach (var (name, dyes) in _families)
        {
            var shown = dyes.Where(Visible).ToList();
            if (shown.Count == 0)
                continue;

            ImGui.Spacing();
            ImGui.TextColored(PickerWindow.MutedColor, name);
            for (var i = 0; i < shown.Count; ++i)
            {
                if (i % perRow != 0)
                    ImGui.SameLine();
                DyeSwatch($"##g{shown[i].Id}", shown[i], size);
            }
        }

        ImGui.EndChild();
    }

    private bool Visible(Dye d)
        => (_metallic || !d.Metallic) && (_search.Length == 0 || d.Name.Contains(_search, StringComparison.OrdinalIgnoreCase));

    // ---------- Right: how to, slots, colors, suggestions ----------

    private static void DrawHowTo()
    {
        ImGui.TextColored(PickerWindow.HeaderColor, "How to use");
        ImGui.PushTextWrapPos(0);
        ImGui.TextUnformatted("1. Tick the gear you want to dye.");
        ImGui.TextUnformatted("2. Click a dye in the list on the left. That is color 1, the item's first dye slot.");
        ImGui.TextUnformatted("3. For a second color, click one of the suggestions below (or right-click any dye on the left). "
          + "That is color 2, the item's second dye slot.");
        ImGui.TextColored(PickerWindow.MutedColor, "Your gear changes straight away through Glamourer. Nothing is used up.");
        ImGui.PopTextWrapPos();
    }

    private void DrawSlots()
    {
        ImGui.TextColored(PickerWindow.HeaderColor, "1. Gear to dye");
        var n = 0;
        foreach (var slot in DyeSlots)
        {
            var s      = _state.GetValueOrDefault(slot);
            var item   = s != null ? _catalog.ById.GetValueOrDefault((uint)s.ItemId) : null;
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
                    : $"{item.Name}\n{(item.DyeCount == 0 ? "Normally can't be dyed." : item.DyeCount == 1 ? "One dye slot: only color 1 is used." : "Two dye slots: color 1 and color 2.")}");
        }
    }

    private void DrawPalette()
    {
        var size = new Vector2(2.2f * ImGui.GetTextLineHeight());
        ImGui.TextColored(PickerWindow.HeaderColor, "2. Your colors");
        DrawPaletteEntry("Color 1", "first dye slot", _main, MainOutline, size);
        ImGui.SameLine(0, 24 * PickerWindow.Scale());
        DrawPaletteEntry("Color 2", "second dye slot", _accent, AccentOutline, size);

        if (ImGui.Button("Swap colors"))
        {
            (_main, _accent) = (_accent, _main);
            if (_applyOnClick) _result = Apply(_main, _accent);
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Color 1 becomes color 2 and the other way round.");
        ImGui.SameLine();
        if (ImGui.Button("Remove dyes from the ticked gear"))
        {
            (_main, _accent) = ((byte)0, (byte)0);
            _result = Apply(0, 0);
        }

        ImGui.Checkbox("Change my gear as soon as I click a dye", ref _applyOnClick);
        if (!_applyOnClick)
        {
            ImGui.SameLine();
            if (ImGui.Button("Apply now"))
                _result = Apply(_main, _accent);
        }
    }

    private void DrawPaletteEntry(string label, string meaning, byte id, uint outline, Vector2 size)
    {
        var dye = _byId.GetValueOrDefault(id);
        ImGui.BeginGroup();
        var tip = dye == null
            ? $"{label} is not set yet.\nClick this square to clear it."
            : $"{dye.Name}: goes in each item's {meaning}.\nClick this square to clear it.";
        if (Ui.SwatchClick($"##pal{label}", dye?.Abgr ?? 0, size, tip, dye != null ? outline : 0u) == ImGuiMouseButton.Left)
        {
            if (label == "Color 1") _main = 0;
            else _accent = 0;
            if (_applyOnClick) _result = Apply(_main, _accent);
        }

        ImGui.SameLine();
        ImGui.BeginGroup();
        ImGui.TextColored(PickerWindow.MutedColor, $"{label} ({meaning})");
        ImGui.TextUnformatted(dye?.Name ?? "Not set");
        ImGui.EndGroup();
        ImGui.EndGroup();
    }

    private (string, bool) Apply(byte first, byte second)
    {
        if (_index is not { } i)
            return ("Your character is not available.", true);

        var done   = 0;
        var errors = new List<string>();
        foreach (var slot in DyeSlots.Where(_selected.Contains))
        {
            if (!_state.TryGetValue(slot, out var s) || s.ItemId == 0)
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

    private void DrawSuggestions()
    {
        ImGui.TextColored(PickerWindow.HeaderColor, "3. Dyes that go with color 1");
        if (!_byId.TryGetValue(_main, out var main))
        {
            ImGui.TextColored(PickerWindow.MutedColor, "Click a dye on the left first, and matching dyes show up here.");
            return;
        }

        ImGui.TextColored(PickerWindow.MutedColor, "Click one to make it color 2. Style:");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(200 * PickerWindow.Scale());
        ImGui.Combo("##scheme", ref _scheme, Schemes, Schemes.Length);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Which kind of match to suggest for " + main.Name + ".");
        var size = new Vector2(1.9f * ImGui.GetTextLineHeight());
        foreach (var (label, target, matches) in _groups)
        {
            ImGui.PushID(label);
            ImGui.TextColored(PickerWindow.MutedColor, label);
            foreach (var dye in matches)
            {
                ImGui.SameLine();
                DyeSwatch($"##s{dye.Id}", dye, size, true);
            }

            ImGui.PopID();
        }
    }

    private void DrawCustomColor()
    {
        if (!ImGui.CollapsingHeader("Advanced: match any color"))
            return;

        ImGui.TextColored(PickerWindow.MutedColor, "Type or pick any color to find the dyes closest to it (click = color 1).");
        ImGui.SetNextItemWidth(260 * PickerWindow.Scale());
        ImGui.ColorEdit3("##custom", ref _custom, ImGuiColorEditFlags.NoTooltip | ImGuiColorEditFlags.DisplayHex);
        var size = new Vector2(1.9f * ImGui.GetTextLineHeight());
        ImGui.TextColored(PickerWindow.MutedColor, "Closest");
        foreach (var dye in Closest(_custom, 10))
        {
            ImGui.SameLine();
            DyeSwatch($"##c{dye.Id}", dye, size);
        }
    }

    private void Rebuild()
    {
        var key = $"{_main}|{_scheme}|{_metallic}";
        if (key == _key)
            return;

        _key = key;
        _groups.Clear();
        if (!_byId.TryGetValue(_main, out var main))
            return;
        foreach (var (label, target) in SchemeColors(main.Rgb, _scheme))
            _groups.Add((label, target, Closest(target, 8).Where(d => d.Id != _main).Take(7).ToList()));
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
        switch (scheme)
        {
            case 0:
                yield return ("Close to it", rgb);
                yield return ("Lighter", Hsv(h, s * 0.6f, Math.Min(1, v + 0.25f)));
                yield return ("Darker", Hsv(h, Math.Min(1, s * 1.1f), v * 0.55f));
                break;
            case 1:
                yield return ("Contrast", Hue(180));
                break;
            case 2:
                yield return ("Neighbor one way", Hue(30));
                yield return ("Neighbor other way", Hue(-30));
                break;
            case 3:
                yield return ("A third around", Hue(120));
                yield return ("Two thirds around", Hue(-120));
                break;
            default:
                yield return ("Split one way", Hue(150));
                yield return ("Split other way", Hue(-150));
                break;
        }

        // Neutrals go with everything.
        yield return ("Neutrals", new Vector3(v * 0.5f + 0.1f));
    }

    /// <summary> The game's dye window tabs, by the Stain sheet's Shade column. </summary>
    private static string FamilyName(byte shade, List<Dye> dyes)
        => shade switch
        {
            2  => "Whites and greys",
            4  => "Reds",
            5  => "Browns",
            6  => "Yellows",
            7  => "Greens",
            8  => "Blues",
            9  => "Purples",
            10 => "Special",
            _  => "Other",
        };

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
