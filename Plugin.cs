using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace GlamourerReleaseOrder;

public sealed class Plugin : IDalamudPlugin
{
    private const string Command = "/gro";

    private readonly IDalamudPluginInterface _pi;
    private readonly ICommandManager         _commands;
    private readonly WindowSystem            _windows = new("GlamourerReleaseOrder");
    private readonly PickerWindow            _picker;

    public Plugin(IDalamudPluginInterface pi, ICommandManager commands, IDataManager data, ITextureProvider textures,
        IObjectTable objects, ITargetManager targets, IPluginLog log, IUnlockState unlocks, IGameInventory inventory,
        IPlayerState player)
    {
        _pi       = pi;
        _commands = commands;

        var release = new ReleaseData();
        var catalog = new GearCatalog(data, release);
        log.Information($"Loaded {catalog.ById.Count} equippable items, {release.Patches.Count} patches.");

        var config      = pi.GetPluginConfig() as Configuration ?? new Configuration();
        var glamourer   = new GlamourerIpc(pi);
        var collections = new CollectionCatalog(data, unlocks, release);
        var owned       = new OwnedGear(pi, config, inventory, player, data, unlocks);
        _picker = new PickerWindow(catalog, glamourer, textures, objects, targets, data, config, pi, owned, new CustomizeCatalog(data, textures, release),
            new DyeTab(data, catalog, glamourer), new CollectionTab(collections, textures), new FashionTab(catalog, owned, glamourer, textures, data));
        _windows.AddWindow(_picker);

        _commands.AddHandler(Command, new CommandInfo((_, _) => _picker.Toggle())
        {
            HelpMessage = "Open Glamourer Reforged, the release-order gear picker for Glamourer.",
        });
        // Dalamud hides plugin windows in group pose unless the plugin opts out.
        _pi.UiBuilder.DisableGposeUiHide = true;
        _pi.UiBuilder.Draw         += _windows.Draw;
        _pi.UiBuilder.OpenMainUi   += _picker.Toggle;
        _pi.UiBuilder.OpenConfigUi += _picker.Toggle;
    }

    public void Dispose()
    {
        _pi.UiBuilder.Draw         -= _windows.Draw;
        _pi.UiBuilder.OpenMainUi   -= _picker.Toggle;
        _pi.UiBuilder.OpenConfigUi -= _picker.Toggle;
        _commands.RemoveHandler(Command);
        _windows.RemoveAllWindows();
    }
}
