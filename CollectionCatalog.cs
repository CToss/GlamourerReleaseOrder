using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace GlamourerReleaseOrder;

public enum CollectionKind
{
    Minions,
    Mounts,
    Emotes,
    Orchestrion,
}

/// <summary> One collectible. UnlockItem is the item that unlocks it, if there is one. </summary>
public sealed record Collectible(CollectionKind Kind, uint Id, string Name, uint Icon, PatchInfo Patch, uint UnlockItem, string UnlockItemName,
    bool OnMarketBoard);

/// <summary> Minions, mounts, emotes and orchestrion rolls with the patch they came out in, and whether the player has them. </summary>
public sealed class CollectionCatalog
{
    // ItemAction types (the Action column of the ItemAction sheet) for unlock items.
    private const uint ActionCompanion   = 853;
    private const uint ActionMount       = 1322;
    private const uint ActionOrchestrion = 25183;
    private const uint ActionUnlockLink  = 2633;

    private readonly IUnlockState _unlocks;
    private readonly IDataManager _data;
    private readonly Dictionary<CollectionKind, List<Collectible>> _all = new();

    public CollectionCatalog(IDataManager data, IUnlockState unlocks, ReleaseData release)
    {
        _data    = data;
        _unlocks = unlocks;

        // Unlock items by what they unlock.
        var companionItem   = new Dictionary<uint, Item>();
        var mountItem       = new Dictionary<uint, Item>();
        var orchestrionItem = new Dictionary<uint, Item>();
        var unlockLinkItem  = new Dictionary<uint, Item>();
        foreach (var item in data.GetExcelSheet<Item>())
        {
            if (item.ItemAction.RowId == 0 || item.ItemAction.ValueNullable is not { } action || action.Data.Count == 0)
                continue;

            var arg = (uint)action.Data[0];
            switch (action.Action.RowId)
            {
                case ActionCompanion:
                    companionItem.TryAdd(arg, item);
                    break;
                case ActionMount:
                    mountItem.TryAdd(arg, item);
                    break;
                case ActionOrchestrion:
                    orchestrionItem.TryAdd(item.AdditionalData.RowId != 0 ? item.AdditionalData.RowId : arg, item);
                    break;
                case ActionUnlockLink:
                    unlockLinkItem.TryAdd(arg, item);
                    break;
            }
        }

        Collectible Make(CollectionKind kind, char key, uint id, string name, uint icon, Dictionary<uint, Item> items, uint itemKey)
        {
            var hasItem = items.TryGetValue(itemKey, out var item);
            var patch   = release.GetCollectible(key, id);
            if (patch == PatchInfo.Unknown && hasItem)
                patch = release.Get(item.RowId);
            return new Collectible(kind, id, name, icon != 0 ? icon : hasItem ? item.Icon : 0u, patch, hasItem ? item.RowId : 0,
                hasItem ? item.Name.ExtractText() : string.Empty, hasItem && item.ItemSearchCategory.RowId != 0);
        }

        var minions = new List<Collectible>();
        foreach (var c in data.GetExcelSheet<Companion>())
        {
            var name = c.Singular.ExtractText();
            if (c.RowId == 0 || c.Icon == 0 || name.Length == 0)
                continue;
            minions.Add(Make(CollectionKind.Minions, 'C', c.RowId, Capitalize(name), c.Icon, companionItem, c.RowId));
        }

        var mounts = new List<Collectible>();
        foreach (var m in data.GetExcelSheet<Mount>())
        {
            var name = m.Singular.ExtractText();
            if (m.RowId == 0 || m.Icon == 0 || name.Length == 0 || m.Order < 0)
                continue;
            mounts.Add(Make(CollectionKind.Mounts, 'M', m.RowId, Capitalize(name), m.Icon, mountItem, m.RowId));
        }

        var emotes = new List<Collectible>();
        foreach (var e in data.GetExcelSheet<Emote>())
        {
            var name = e.Name.ExtractText();
            // Emotes without an unlock link are known by everyone from the start, so they are not collectibles.
            if (e.RowId == 0 || e.Icon == 0 || name.Length == 0 || e.UnlockLink == 0 || e.EmoteCategory.RowId == 0)
                continue;
            emotes.Add(Make(CollectionKind.Emotes, 'E', e.RowId, name, e.Icon, unlockLinkItem, e.UnlockLink));
        }

        var rolls = new List<Collectible>();
        foreach (var o in data.GetExcelSheet<Orchestrion>())
        {
            var name = o.Name.ExtractText();
            if (o.RowId == 0 || name.Length == 0)
                continue;
            rolls.Add(Make(CollectionKind.Orchestrion, 'O', o.RowId, name, 0, orchestrionItem, o.RowId));
        }

        _all[CollectionKind.Minions]     = minions;
        _all[CollectionKind.Mounts]      = mounts;
        _all[CollectionKind.Emotes]      = emotes;
        _all[CollectionKind.Orchestrion] = rolls;
        foreach (var list in _all.Values)
            list.Sort(Compare);
    }

    public IReadOnlyList<Collectible> Get(CollectionKind kind)
        => _all[kind];

    public bool IsUnlocked(Collectible c)
    {
        try
        {
            return c.Kind switch
            {
                CollectionKind.Minions     => _data.GetExcelSheet<Companion>().TryGetRow(c.Id, out var r) && _unlocks.IsCompanionUnlocked(r),
                CollectionKind.Mounts      => _data.GetExcelSheet<Mount>().TryGetRow(c.Id, out var r) && _unlocks.IsMountUnlocked(r),
                CollectionKind.Emotes      => _data.GetExcelSheet<Emote>().TryGetRow(c.Id, out var r) && _unlocks.IsEmoteUnlocked(r),
                CollectionKind.Orchestrion => _data.GetExcelSheet<Orchestrion>().TryGetRow(c.Id, out var r) && _unlocks.IsOrchestrionUnlocked(r),
                _                          => false,
            };
        }
        catch
        {
            return false;
        }
    }

    /// <summary> Oldest first: by patch release date, then by ID. </summary>
    public static int Compare(Collectible a, Collectible b)
    {
        var c = a.Patch.Release.CompareTo(b.Patch.Release);
        if (c != 0) return c;
        c = a.Patch.Id.CompareTo(b.Patch.Id);
        return c != 0 ? c : a.Id.CompareTo(b.Id);
    }

    public static string KindName(CollectionKind kind)
        => kind switch
        {
            CollectionKind.Minions     => "Minions",
            CollectionKind.Mounts      => "Mounts",
            CollectionKind.Emotes      => "Emotes",
            CollectionKind.Orchestrion => "Orchestrion Rolls",
            _                          => kind.ToString(),
        };

    private static string Capitalize(string s)
        => string.Join(' ', s.Split(' ').Select(w => w.Length > 0 && char.IsLower(w[0]) && w is not ("of" or "the" or "a" or "and" or "in")
            ? char.ToUpperInvariant(w[0]) + w[1..]
            : w)) is var t && t.Length > 0 ? char.ToUpperInvariant(t[0]) + t[1..] : s;
}
