using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace GlamourerReleaseOrder;

/// <summary> Glamourer's equipment slots, with the same numbers as Glamourer.Api's ApiEquipSlot. </summary>
public enum GearSlot : byte
{
    MainHand = 1,
    OffHand  = 2,
    Head     = 3,
    Body     = 4,
    Hands    = 5,
    Legs     = 7,
    Feet     = 8,
    Ears     = 9,
    Neck     = 10,
    Wrists   = 11,
    RFinger  = 12,
    LFinger  = 14,

    // Not an ApiEquipSlot: facewear is a "bonus item" in Glamourer, with its own IDs and IPC call.
    Facewear = 100,
}

public sealed record GearItem(uint Id, string Name, uint Icon, uint ItemLevel, uint UiCategory, PatchInfo Patch, byte DyeCount);

/// <summary> All equippable items per slot, sorted by release. </summary>
public sealed class GearCatalog
{
    public static readonly GearSlot[] Slots =
    [
        GearSlot.Head, GearSlot.Body, GearSlot.Hands, GearSlot.Legs, GearSlot.Feet,
        GearSlot.Ears, GearSlot.Neck, GearSlot.Wrists, GearSlot.RFinger, GearSlot.LFinger,
        GearSlot.MainHand, GearSlot.OffHand, GearSlot.Facewear,
    ];

    private readonly Dictionary<GearSlot, List<GearItem>> _bySlot = new();
    public readonly Dictionary<uint, GearItem> ById = new();

    // Facewear IDs are rows of the Glasses sheet and overlap item IDs, so they are kept apart from ById.
    private readonly Dictionary<uint, GearItem> _facewearById = new();

    public GearCatalog(IDataManager data, ReleaseData release)
    {
        foreach (var slot in Slots)
            _bySlot[slot] = [];

        foreach (var row in data.GetExcelSheet<Item>())
        {
            if (row.ModelMain == 0 || row.EquipSlotCategory.RowId == 0)
                continue;

            var name = row.Name.ExtractText();
            if (string.IsNullOrWhiteSpace(name))
                continue;

            var cat = row.EquipSlotCategory.Value;
            var item = new GearItem(row.RowId, name, row.Icon, row.LevelItem.RowId, row.ItemUICategory.RowId, release.Get(row.RowId), row.DyeCount);
            var added = false;
            void Add(GearSlot s)
            {
                _bySlot[s].Add(item);
                added = true;
            }

            if (cat.MainHand == 1) Add(GearSlot.MainHand);
            if (cat.OffHand == 1) Add(GearSlot.OffHand);
            if (cat.Head == 1) Add(GearSlot.Head);
            if (cat.Body == 1) Add(GearSlot.Body);
            if (cat.Gloves == 1) Add(GearSlot.Hands);
            if (cat.Legs == 1) Add(GearSlot.Legs);
            if (cat.Feet == 1) Add(GearSlot.Feet);
            if (cat.Ears == 1) Add(GearSlot.Ears);
            if (cat.Neck == 1) Add(GearSlot.Neck);
            if (cat.Wrists == 1) Add(GearSlot.Wrists);
            if (cat.FingerL == 1 || cat.FingerR == 1)
            {
                Add(GearSlot.RFinger);
                Add(GearSlot.LFinger);
            }

            if (added)
                ById[row.RowId] = item;
        }

        foreach (var row in data.GetExcelSheet<Glasses>())
        {
            var name = row.Name.ExtractText();
            if (row.RowId == 0 || string.IsNullOrWhiteSpace(name))
                continue;

            var item = new GearItem(row.RowId, name, (uint)row.Icon, 0, 0, release.GetCollectible('G', row.RowId), 0);
            _bySlot[GearSlot.Facewear].Add(item);
            _facewearById[row.RowId] = item;
        }

        foreach (var list in _bySlot.Values)
            list.Sort(Compare);
    }

    public IReadOnlyList<GearItem> For(GearSlot slot)
        => _bySlot[slot];

    /// <summary> The entry with this ID in this slot, or null. </summary>
    public GearItem? Find(GearSlot slot, ulong id)
        => (slot == GearSlot.Facewear ? _facewearById : ById).GetValueOrDefault((uint)id);

    /// <summary> Oldest first: by patch release date, then by item ID inside a patch. </summary>
    public static int Compare(GearItem a, GearItem b)
    {
        var c = a.Patch.Release.CompareTo(b.Patch.Release);
        if (c != 0) return c;
        c = a.Patch.Id.CompareTo(b.Patch.Id);
        return c != 0 ? c : a.Id.CompareTo(b.Id);
    }

    public static int CompareById(GearItem a, GearItem b)
        => a.Id.CompareTo(b.Id);

    public IEnumerable<int> Expansions
        => ById.Values.Concat(_facewearById.Values).Select(i => i.Patch.Major).Distinct().Order();

    public static string ExpansionName(int major)
        => major switch
        {
            2  => "A Realm Reborn (2.x)",
            3  => "Heavensward (3.x)",
            4  => "Stormblood (4.x)",
            5  => "Shadowbringers (5.x)",
            6  => "Endwalker (6.x)",
            7  => "Dawntrail (7.x)",
            99 => "Newer than bundled data",
            _  => $"Patch {major}.x",
        };
}
