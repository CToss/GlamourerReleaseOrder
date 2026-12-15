using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Plugin.Services;

namespace GlamourerReleaseOrder;

/// <summary> Small drawing helpers shared by the tabs. </summary>
internal static class Ui
{
    public static void Icon(ITextureProvider textures, uint icon, Vector2 size)
    {
        if (icon == 0)
        {
            var p = ImGui.GetCursorScreenPos();
            ImGui.GetWindowDrawList().AddRectFilled(p, p + size, ImGui.GetColorU32(ImGuiCol.FrameBg), 6);
            ImGui.Dummy(size);
            return;
        }

        var wrap = textures.GetFromGameIcon(new GameIconLookup(icon)).GetWrapOrEmpty();
        ImGui.Image(wrap.Handle, size);
    }

    /// <summary> A clickable color square; abgr 0 draws the "no dye" look. Returns true when clicked. </summary>
    public static bool Swatch(string id, uint abgr, Vector2 size, string tooltip, bool highlight = false)
    {
        var pos     = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton(id, size);
        var hovered = ImGui.IsItemHovered();
        var draw    = ImGui.GetWindowDrawList();
        if (abgr != 0)
        {
            draw.AddRectFilled(pos, pos + size, abgr, 4);
        }
        else
        {
            draw.AddRectFilled(pos, pos + size, ImGui.GetColorU32(ImGuiCol.FrameBg), 4);
            draw.AddLine(pos + new Vector2(3, size.Y - 3), pos + new Vector2(size.X - 3, 3), ImGui.GetColorU32(ImGuiCol.TextDisabled), 1.5f);
        }

        draw.AddRect(pos, pos + size, hovered ? 0xFFFFFFFF : 0x80000000, 4, ImDrawFlags.None, hovered ? 2 : 1);
        if (highlight)
            draw.AddRect(pos - Vector2.One * 2, pos + size + Vector2.One * 2, 0xFF40D0FF, 4, ImDrawFlags.None, 2);
        if (hovered && tooltip.Length > 0)
            ImGui.SetTooltip(tooltip);
        return clicked;
    }

    /// <summary> A color square that reacts to left and right clicks. Returns the button that clicked it, if any. </summary>
    public static ImGuiMouseButton? SwatchClick(string id, uint abgr, Vector2 size, string tooltip, uint outline)
    {
        var pos = ImGui.GetCursorScreenPos();
        ImGui.InvisibleButton(id, size);
        var hovered = ImGui.IsItemHovered();
        var draw    = ImGui.GetWindowDrawList();
        if (abgr != 0)
        {
            draw.AddRectFilled(pos, pos + size, abgr, 4);
        }
        else
        {
            draw.AddRectFilled(pos, pos + size, ImGui.GetColorU32(ImGuiCol.FrameBg), 4);
            draw.AddLine(pos + new Vector2(3, size.Y - 3), pos + new Vector2(size.X - 3, 3), ImGui.GetColorU32(ImGuiCol.TextDisabled), 1.5f);
        }

        draw.AddRect(pos, pos + size, hovered ? 0xFFFFFFFF : 0x80000000, 4, ImDrawFlags.None, hovered ? 2 : 1);
        if (outline != 0)
            draw.AddRect(pos - Vector2.One * 2, pos + size + Vector2.One * 2, outline, 4, ImDrawFlags.None, 3);
        if (!hovered)
            return null;

        if (tooltip.Length > 0)
            ImGui.SetTooltip(tooltip);
        // Checked on the hover itself rather than the button's own result, so right-clicks count and nothing else
        // (like an item's active state) can swallow the click.
        if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
            return ImGuiMouseButton.Left;
        if (ImGui.IsMouseClicked(ImGuiMouseButton.Right))
            return ImGuiMouseButton.Right;
        return null;
    }

    /// <summary> A patch header line across the list, as used by the item lists. </summary>
    public static void PatchHeader(string text)
    {
        ImGui.TextColored(PickerWindow.HeaderColor, text);
        var p = ImGui.GetCursorScreenPos();
        ImGui.GetWindowDrawList().AddLine(p - new Vector2(0, 2), p + new Vector2(ImGui.GetContentRegionAvail().X, -2),
            ImGui.GetColorU32(ImGuiCol.Separator));
    }
}
