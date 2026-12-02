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
        IObjectTable objects, ITargetManager targets, IPluginLog log)
    {
        _pi       = pi;
        _commands = commands;

        var release = new ReleaseData();
        var catalog = new GearCatalog(data, release);
        log.Information($"Loaded {catalog.ById.Count} equippable items, {release.Patches.Count} patches.");

        _picker = new PickerWindow(catalog, new GlamourerIpc(pi), textures, objects, targets, data, new CustomizeCatalog(data, textures, release));
        _windows.AddWindow(_picker);

        _commands.AddHandler(Command, new CommandInfo((_, _) => _picker.Toggle())
        {
            HelpMessage = "Open the release-order gear picker for Glamourer.",
        });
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
