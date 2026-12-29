using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.Inventory;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Lumina.Excel.Sheets;

namespace GlamourerReleaseOrder;

/// <summary> Which gear the player owns: bags, armoury chest, saddlebags, glamour dresser and armoire. </summary>
public sealed unsafe class OwnedGear(IDalamudPluginInterface pi, Configuration config, IGameInventory inventory, IPlayerState player,
    IDataManager data, IUnlockState unlocks)
{
    private static readonly GameInventoryType[] Containers =
    [
        GameInventoryType.Inventory1, GameInventoryType.Inventory2, GameInventoryType.Inventory3, GameInventoryType.Inventory4,
        GameInventoryType.EquippedItems,
        GameInventoryType.ArmoryMainHand, GameInventoryType.ArmoryOffHand, GameInventoryType.ArmoryHead, GameInventoryType.ArmoryBody,
        GameInventoryType.ArmoryHands, GameInventoryType.ArmoryLegs, GameInventoryType.ArmoryFeets, GameInventoryType.ArmoryEar,
        GameInventoryType.ArmoryNeck, GameInventoryType.ArmoryWrist, GameInventoryType.ArmoryRings,
        GameInventoryType.SaddleBag1, GameInventoryType.SaddleBag2, GameInventoryType.PremiumSaddleBag1, GameInventoryType.PremiumSaddleBag2,
    ];

    private readonly HashSet<uint> _owned = new();
    private readonly HashSet<uint> _facewear = new();
    private DateTime _next = DateTime.MinValue;
    private (uint Row, uint Item)[]? _cabinet;

    public bool DresserKnown { get; private set; }
    public bool ArmoireKnown { get; private set; }
    public int  Count => _owned.Count + _facewear.Count;

    public bool Owns(uint itemId)
        => _owned.Contains(itemId);

    /// <summary> Facewear is not an item you hold; the game tracks it as an unlock. </summary>
    public bool OwnsFacewear(uint glassesId)
        => _facewear.Contains(glassesId);

    /// <summary> Re-reads everything every few seconds. Call from the UI thread. </summary>
    public void Refresh()
    {
        if (DateTime.UtcNow < _next)
            return;

        _next = DateTime.UtcNow.AddSeconds(3);
        _owned.Clear();
        try
        {
            foreach (var type in Containers)
            {
                foreach (var item in inventory.GetInventoryItems(type))
                {
                    if (!item.IsEmpty)
                        _owned.Add(item.BaseItemId);
                }
            }
        }
        catch
        {
            // Not logged in.
        }

        ReadFacewear();

        var id = player.IsLoaded ? player.ContentId : 0;
        if (id == 0)
            return;

        var changed = ReadDresser(id) | ReadArmoire(id);
        if (changed)
            pi.SavePluginConfig(config);

        DresserKnown = config.Dresser.TryGetValue(id, out var dresser);
        ArmoireKnown = config.Armoire.TryGetValue(id, out var armoire);
        if (dresser != null) _owned.UnionWith(dresser);
        if (armoire != null) _owned.UnionWith(armoire);
    }

    private void ReadFacewear()
    {
        _facewear.Clear();
        try
        {
            foreach (var row in data.GetExcelSheet<Glasses>())
            {
                if (row.RowId != 0 && unlocks.IsGlassesUnlocked(row))
                    _facewear.Add(row.RowId);
            }
        }
        catch
        {
            // Not logged in.
        }
    }

    private bool ReadDresser(ulong id)
    {
        var mirage = MirageManager.Instance();
        if (mirage == null || !mirage->PrismBoxLoaded)
            return false;

        var set = new HashSet<uint>();
        foreach (var item in mirage->PrismBoxItemIds)
        {
            if (item != 0)
                set.Add(item % 1_000_000); // HQ items are stored with 1,000,000 added.
        }

        if (config.Dresser.TryGetValue(id, out var old) && old.SetEquals(set))
            return false;
        config.Dresser[id] = set;
        return true;
    }

    private bool ReadArmoire(ulong id)
    {
        var ui = UIState.Instance();
        if (ui == null || !ui->Cabinet.IsCabinetLoaded())
            return false;

        _cabinet ??= data.GetExcelSheet<Lumina.Excel.Sheets.Cabinet>().Where(r => r.Item.RowId != 0).Select(r => (r.RowId, r.Item.RowId)).ToArray();
        var set = new HashSet<uint>();
        foreach (var (row, item) in _cabinet)
        {
            if (ui->Cabinet.IsItemInCabinet(row))
                set.Add(item);
        }

        if (config.Armoire.TryGetValue(id, out var old) && old.SetEquals(set))
            return false;
        config.Armoire[id] = set;
        return true;
    }
}
