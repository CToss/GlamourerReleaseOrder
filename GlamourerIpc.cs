using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Newtonsoft.Json.Linq;

namespace GlamourerReleaseOrder;

public sealed record SlotState(ulong ItemId, byte[] Stains);

/// <summary> Talks to Glamourer through its public IPC. Labels match Glamourer.Api. </summary>
public sealed class GlamourerIpc
{
    private const ulong ApplyFlagOnce = 0x01; // Treated like a manual change in Glamourer's UI.
    private const byte  GlassesSlot   = 1;    // ApiBonusSlot.Glasses.

    private readonly ICallGateSubscriber<(int, int)>                                             _apiVersion;
    private readonly ICallGateSubscriber<int, byte, ulong, IReadOnlyList<byte>, uint, ulong, int> _setItem;
    private readonly ICallGateSubscriber<int, byte, ulong, uint, ulong, int>                     _setBonusItem;
    private readonly ICallGateSubscriber<int, uint, (int, JObject?)>                             _getState;
    private readonly ICallGateSubscriber<object, int, uint, ulong, int>                          _applyState;
    private readonly ICallGateSubscriber<bool?, int, object?>                                    _openMainWindow;
    private readonly ICallGateSubscriber<int, uint, ulong, int>                                  _revertState;
    private readonly ICallGateSubscriber<int, ulong, bool, uint, ulong, int>                     _setMetaState;

    public GlamourerIpc(IDalamudPluginInterface pi)
    {
        _apiVersion = pi.GetIpcSubscriber<(int, int)>("Glamourer.ApiVersion.V2");
        _setItem    = pi.GetIpcSubscriber<int, byte, ulong, IReadOnlyList<byte>, uint, ulong, int>("Glamourer.SetItem.V3");
        _setBonusItem = pi.GetIpcSubscriber<int, byte, ulong, uint, ulong, int>("Glamourer.SetBonusItem");
        _getState   = pi.GetIpcSubscriber<int, uint, (int, JObject?)>("Glamourer.GetState");
        _applyState = pi.GetIpcSubscriber<object, int, uint, ulong, int>("Glamourer.ApplyState");
        _openMainWindow = pi.GetIpcSubscriber<bool?, int, object?>("Glamourer.OpenMainWindow");
        _revertState    = pi.GetIpcSubscriber<int, uint, ulong, int>("Glamourer.RevertState");
        _setMetaState   = pi.GetIpcSubscriber<int, ulong, bool, uint, ulong, int>("Glamourer.SetMetaState");
    }

    /// <summary> Glamourer's API version, or null if Glamourer is not loaded. </summary>
    public (int Major, int Minor)? ApiVersion()
    {
        try
        {
            return _apiVersion.InvokeFunc();
        }
        catch
        {
            return null;
        }
    }

    /// <summary> Glamourer's full state for an actor as JSON, or null if it has none. </summary>
    public JObject? GetState(int objectIndex)
    {
        try
        {
            var (ec, state) = _getState.InvokeFunc(objectIndex, 0);
            return ec == 0 ? state : null;
        }
        catch
        {
            return null;
        }
    }

    public Dictionary<GearSlot, SlotState>? GetAll(int objectIndex)
        => GetState(objectIndex) is { } state ? ParseEquipment(state) : null;

    /// <summary> The item and dyes Glamourer currently shows in every slot. </summary>
    public static Dictionary<GearSlot, SlotState> ParseEquipment(JObject state)
    {
        var ret = new Dictionary<GearSlot, SlotState>();
        try
        {
            if (state["Equipment"] is not JObject equipment)
                return ret;

            foreach (var slot in GearCatalog.Slots)
            {
                // Glamourer keys slots by enum name ("MainHand"); accept its display names too, in case that changes.
                if ((equipment[slot.ToString()] ?? equipment[DisplayName(slot)]) is not JObject entry)
                    continue;

                var itemId = entry["ItemId"]?.Value<ulong>() ?? 0;
                var stains = new List<byte> { entry["Stain"]?.Value<byte>() ?? 0 };
                for (var i = 2; entry[$"Stain{i}"] is { } s; ++i)
                    stains.Add(s.Value<byte>());
                ret[slot] = new SlotState(itemId, stains.ToArray());
            }

            // Facewear sits next to the equipment, and has no dyes.
            if (state["Bonus"]?["Glasses"] is JObject glasses)
                ret[GearSlot.Facewear] = new SlotState(glasses["BonusId"]?.Value<ulong>() ?? 0, []);
        }
        catch
        {
            // Keep whatever was parsed.
        }

        return ret;
    }

    /// <summary> Glamourer's JSON keys for customizations: enum name first, display name second. </summary>
    public static string[] CustomizeKeys(string name)
        => name switch
        {
            "Hairstyle" => ["Hairstyle", "Hair Style"],
            "FacePaint" => ["FacePaint", "Face Paint"],
            _           => [name],
        };

    private static JObject? CustomizeEntry(JObject state, string name)
    {
        if (state["Customize"] is not JObject customize)
            return null;
        foreach (var key in CustomizeKeys(name))
        {
            if (customize[key] is JObject entry)
                return entry;
        }

        return null;
    }

    /// <summary> A raw customization value from a state, like Clan, Gender or Hairstyle. </summary>
    public static byte? ReadCustomize(JObject state, string name)
    {
        try
        {
            return CustomizeEntry(state, name)?["Value"]?.Value<byte>();
        }
        catch
        {
            return null;
        }
    }

    /// <summary> Change a single customization, leaving everything else as it is. </summary>
    public string SetCustomize(int objectIndex, string name, byte value)
    {
        try
        {
            if (GetState(objectIndex)?.DeepClone() is not JObject state)
                return "Glamourer has no state for that character.";

            // Turn off every "Apply" so only the one value we set is applied.
            foreach (var prop in state.Descendants().OfType<JProperty>().Where(p => p.Name == "Apply").ToList())
                prop.Value = false;

            state["Materials"] = new JObject();
            if (CustomizeEntry(state, name) is not { } entry)
                return $"Glamourer's state has no {name} value.";

            entry["Value"] = value;
            entry["Apply"] = true;

            const ulong flags = ApplyFlagOnce | 0x04; // Once | Customization.
            var ec = _applyState.InvokeFunc(state, objectIndex, 0, flags);
            return ErrorText(ec);
        }
        catch (Exception e)
        {
            return $"Could not reach Glamourer: {e.Message}";
        }
    }

    /// <summary> Same as Glamourer's "Revert to Game": resets equipment and customization to what the game shows. </summary>
    public string RevertToGame(int objectIndex)
    {
        try
        {
            const ulong flags = 0x02 | 0x04; // Equipment | Customization.
            var ec = _revertState.InvokeFunc(objectIndex, 0, flags);
            return ec == 1 ? string.Empty : ErrorText(ec); // NothingDone: nothing was changed, so it is already the game state.
        }
        catch (Exception e)
        {
            return $"Could not reach Glamourer: {e.Message}";
        }
    }

    /// <summary> Show or hide the weapons, like Glamourer's weapon visibility toggle. </summary>
    public string SetWeaponVisible(int objectIndex, bool visible)
    {
        try
        {
            const ulong weaponState = 0x08; // MetaFlag.WeaponState.
            return ErrorText(_setMetaState.InvokeFunc(objectIndex, weaponState, visible, 0, ApplyFlagOnce));
        }
        catch (Exception e)
        {
            return $"Could not reach Glamourer: {e.Message}";
        }
    }

    /// <summary> Removes every item and dye from the given slots. Returns the first error, or empty. </summary>
    public string ClearGear(int objectIndex)
    {
        var error = string.Empty;
        foreach (var slot in GearCatalog.Slots)
        {
            var e = SetItem(objectIndex, slot, 0, [0, 0]);
            if (error.Length == 0)
                error = e;
        }

        return error;
    }

    public void OpenGlamourer()
    {
        try
        {
            _openMainWindow.InvokeAction(true, -1);
        }
        catch
        {
            // Older Glamourer without this IPC.
        }
    }

    private static string ErrorText(int ec)
        => ec switch
        {
            0 => string.Empty,
            1 => "Glamourer did not change anything.",
            2 => "Character not found.",
            3 => "That character is not a human model.",
            5 => "Glamourer says this item is not valid for that slot.",
            6 => "Glamourer's state for this character is locked by another plugin.",
            7 => "Glamourer could not read the change.",
            _ => $"Glamourer returned error code {ec}.",
        };

    public SlotState? GetSlot(int objectIndex, GearSlot slot)
        => GetAll(objectIndex) is { } all && all.TryGetValue(slot, out var s) ? s : null;

    private static string DisplayName(GearSlot slot)
        => slot switch
        {
            GearSlot.MainHand => "Primary Weapon",
            GearSlot.OffHand  => "Secondary Weapon",
            GearSlot.Ears     => "Earrings",
            GearSlot.Neck     => "Necklace",
            GearSlot.Wrists   => "Bracelets",
            GearSlot.RFinger  => "Right Ring",
            GearSlot.LFinger  => "Left Ring",
            _                 => slot.ToString(),
        };

    /// <summary> Apply an item, keeping the dyes currently on that slot. </summary>
    public string SetItem(int objectIndex, GearSlot slot, ulong itemId, byte[]? newStains = null)
    {
        try
        {
            if (slot == GearSlot.Facewear)
                return ErrorText(_setBonusItem.InvokeFunc(objectIndex, GlassesSlot, itemId, 0, ApplyFlagOnce));

            // Dalamud converts IPC arguments through JSON, where a byte[] becomes a base64 string that cannot be read back
            // as IReadOnlyList<byte>. A List<byte> becomes a plain number array, which converts fine.
            var stains = new List<byte>(newStains ?? GetSlot(objectIndex, slot)?.Stains ?? [0, 0]);
            var ec     = _setItem.InvokeFunc(objectIndex, (byte)slot, itemId, stains, 0, ApplyFlagOnce);
            return ErrorText(ec);
        }
        catch (Exception e)
        {
            return $"Could not reach Glamourer: {e.Message}";
        }
    }
}
