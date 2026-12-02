using System.Collections.Generic;
using Dalamud.Interface.Textures;
using Dalamud.Plugin.Services;
using Lumina.Excel;
using Lumina.Excel.Sheets;

namespace GlamourerReleaseOrder;

public enum CustomizeKind
{
    Hairstyle,
    FacePaint,
}

public sealed record CustomizeOption(byte Value, string Name, uint Icon, PatchInfo Patch);

/// <summary> Hairstyles and face paints per clan and gender, read the same way Glamourer reads them. </summary>
public sealed class CustomizeCatalog
{
    /// <summary> Used for styles every character has from character creation. </summary>
    public static readonly PatchInfo Base = new(-1, "Base", 0, "Available at character creation");

    private readonly ExcelSheet<CharaMakeCustomize> _customize;
    private readonly ExcelSheet<RawRow>             _hairMake;
    private readonly ITextureProvider               _textures;
    private readonly ReleaseData                    _release;
    private readonly Dictionary<(CustomizeKind, byte, byte), List<CustomizeOption>> _cache = new();

    public CustomizeCatalog(IDataManager data, ITextureProvider textures, ReleaseData release)
    {
        _customize = data.GetExcelSheet<CharaMakeCustomize>();
        _hairMake  = data.GetExcelSheet<RawRow>(name: "HairMakeType");
        _textures  = textures;
        _release   = release;
    }

    /// <summary> Options for a clan (1-16) and game gender (0 male, 1 female), oldest first. </summary>
    public IReadOnlyList<CustomizeOption> Get(CustomizeKind kind, byte clan, byte gender)
    {
        if (_cache.TryGetValue((kind, clan, gender), out var list))
            return list;

        list = [];
        try
        {
            var row = _hairMake.GetRow((uint)((clan - 1) * 2 + gender));
            // Column layout as used by Glamourer: counts at 30 (hair) and 37 (face paint), entries from 66 / 73 every 9 columns.
            var count = row.ReadUInt8Column(kind == CustomizeKind.Hairstyle ? 30 : 37);
            var first = kind == CustomizeKind.Hairstyle ? 66 : 73;
            var seen  = new HashSet<byte>();
            for (var i = 0; i < count; ++i)
            {
                var idx = row.ReadUInt32Column(first + i * 9);
                if (idx == uint.MaxValue || !_customize.TryGetRow(idx, out var c) || !IconExists(c.Icon) || !seen.Add(c.FeatureID))
                    continue;

                list.Add(new CustomizeOption(c.FeatureID, Name(kind, c), c.Icon, Patch(c)));
            }
        }
        catch
        {
            // Unknown clan or changed sheet layout: leave the list empty.
        }

        list.Sort(Compare);
        _cache[(kind, clan, gender)] = list;
        return list;
    }

    public static int Compare(CustomizeOption a, CustomizeOption b)
    {
        var c = a.Patch.Release.CompareTo(b.Patch.Release);
        if (c != 0) return c;
        c = a.Patch.Id.CompareTo(b.Patch.Id);
        return c != 0 ? c : a.Value.CompareTo(b.Value);
    }

    private PatchInfo Patch(CharaMakeCustomize c)
    {
        if (!c.IsPurchasable)
            return Base;
        return c.HintItem.RowId != 0 ? _release.Get(c.HintItem.RowId) : PatchInfo.Unknown;
    }

    private static string Name(CustomizeKind kind, CharaMakeCustomize c)
    {
        if (c.IsPurchasable)
        {
            if (kind == CustomizeKind.Hairstyle && c.FeatureID == 61)
                return "Eternal Bond";
            var item = c.HintItem.ValueNullable?.Name.ExtractText();
            if (!string.IsNullOrEmpty(item))
                return item.Replace("Modern Aesthetics - ", string.Empty).Replace("Modern Cosmetics - ", string.Empty);
        }

        return kind == CustomizeKind.Hairstyle ? $"Hairstyle #{c.FeatureID}" : $"Face Paint #{c.FeatureID}";
    }

    private bool IconExists(uint icon)
        => icon != 0
         && (_textures.TryGetIconPath(new GameIconLookup(icon), out _)
             || _textures.TryGetIconPath(new GameIconLookup(icon, false, false), out _));
}
