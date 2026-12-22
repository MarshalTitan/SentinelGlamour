using System.Numerics;
using Dalamud.Bindings.ImGui;
using SentinelCore.UI;
using static SentinelCore.UI.Obsidian;

namespace SentinelGlamour;

internal sealed partial class Feature
{
    private bool overlayFirst = true, lastMini;
    internal ObsidianFonts? Fonts { get; set; }
    private float lastScale;
    private Vector2 lastExtent;

    public void ExtraDraw()
    {
        if (pi!=null && PlanningPort.Private(pi) || Book is not { Overlay: true } j || !Live || !Ready || !Library.Sets.TryGetValue(j.SelectedSet, out var set))
        {
            overlayFirst = true;
            return;
        }
        using var style = ObsidianStyle.Push(settings.Design, Fonts);
        var scale = Math.Clamp(ObsidianStyle.Scale, .5f, 4f);
        var viewport = ImGui.GetMainViewport();
        var extent = viewport.Size;
        if (extent.X < 1 || extent.Y < 1) extent = ImGui.GetIO().DisplaySize;
        if (extent.X < 1 || extent.Y < 1) return;
        var origin = viewport.Pos;
        bool mini = j.Minimized;
        var min = Vector2.Min(extent, new Vector2(342, mini ? SentinelFloating.HeaderHeight : 107) * scale);
        var max = mini ? new Vector2(extent.X, min.Y) : extent;
        var size = Vector2.Clamp(new Vector2(float.IsFinite(j.OverlayWidth) ? j.OverlayWidth : 430,
            float.IsFinite(j.OverlayHeight) ? j.OverlayHeight : 237) * scale, min, max);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, min);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        try
        {
            ImGui.SetNextWindowSizeConstraints(min, max);
            if (overlayFirst || lastScale != scale || lastMini != mini || lastExtent != extent)
            {
                // Preserve the original persisted pixel offset. Store expanded dimensions
                // in logical units and restore them after minimizing or changing scale.
                var pos = new Vector2(float.IsFinite(j.OverlayX) ? j.OverlayX : 54, float.IsFinite(j.OverlayY) ? j.OverlayY : 136);
                ImGui.SetNextWindowPos(origin + Vector2.Clamp(pos, Vector2.Zero, extent - size), ImGuiCond.Always);
                ImGui.SetNextWindowSize(size, ImGuiCond.Always);
                overlayFirst = false;
                lastScale = scale;
                lastMini = mini;
                lastExtent = extent;
            }

            var flags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoCollapse |
                ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoBackground |
                ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoMove;
            if (mini || j.Locked) flags |= ImGuiWindowFlags.NoResize;
            if (j.Locked) flags |= ImGuiWindowFlags.NoInputs;
            bool visible = ImGui.Begin("##SentinelGlamourPins", flags);
            try
            {
                if (!visible) return;
                var opacity = SentinelWindowOpacity.Normalize(j.OverlayOpacity ?? settings.Opacity);
                if (j.OverlayOpacity != opacity) { j.OverlayOpacity = opacity; SaveSoon(); }
                SentinelFloating.Draw("Outfit progress", ObsidianIcon.Palette, scale,
                    new(opacity, value => { j.OverlayOpacity = value; SaveSoon(); }, SaveSoon), mini,
                    () => { j.Minimized = !mini; SaveSoon(); },
                    () => { j.Overlay = false; SaveSoon(); },
                    body => DrawPins(body, set), SentinelCore.UI.Appearance.Resolve(settings.Theme) == Theme, j.Locked);
                var actual = ImGui.GetWindowSize();
                var offset = ImGui.GetWindowPos() - origin;
                var location = Vector2.Clamp(offset, Vector2.Zero, Vector2.Max(Vector2.Zero, extent - actual));
                if (!ImGui.IsMouseDown(ImGuiMouseButton.Left) && location != offset)
                    ImGui.SetWindowPos(origin + location);
                var logical = actual / scale;
                if (j.OverlayX != location.X || j.OverlayY != location.Y ||
                    (!mini && (Math.Abs(j.OverlayWidth - logical.X) > 1 / scale ||
                        Math.Abs(j.OverlayHeight - logical.Y) > 1 / scale)))
                {
                    j.OverlayX = location.X; j.OverlayY = location.Y;
                    if (!mini) { j.OverlayWidth = logical.X; j.OverlayHeight = logical.Y; }
                    SaveSoon();
                }
            }
            finally { ImGui.End(); }
        }
        finally { ImGui.PopStyleVar(3); }
    }

    private void DrawPins(ObsidianCanvas c, Outfit set)
    {
        c.Text(set.Name,16,25,20,c.Width-32,Ink,true);
        int y = 68;
        foreach (var id in set.Pieces)
        {
            var status = Closet.Status(id);
            var name = Library.GearById.GetValueOrDefault(id)?.Name ?? $"Item #{id}";
            c.Dot(18,y,5,Tint(status));
            c.Text(name,32,y,18,c.Width - 153,Ink);
            c.Text(Short(status), c.Width - 116, y,17,100,Tint(status),align:1);
            y += 39;
        }
        c.Cursor(0,0);
        ImGui.Dummy(new(1,(y-16)*c.Scale));
    }
}
