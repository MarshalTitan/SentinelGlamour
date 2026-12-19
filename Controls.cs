using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using SentinelCore.UI;
using static SentinelCore.UI.Obsidian;

namespace SentinelGlamour;

internal sealed partial class Feature
{
    private readonly Dictionary<uint, ISharedImmediateTexture?> icons = [];
    private void DrawGameIcon(ObsidianCanvas c, uint icon, float left, float mid, float size, ObsidianIcon fallback)
    {
        if (icon != 0 && textures != null)
        {
            try
            {
                if (!icons.TryGetValue(icon, out var source))
                {
                    if (icons.Count >= 96) icons.Clear();
                    textures.TryGetFromGameIcon(icon, out source);
                    icons[icon] = source;
                }
                if (source != null && source.TryGetWrap(out var wrap, out _) && wrap != null)
                {
                    c.Draw.AddImageRounded(wrap.Handle, c.Point(left, mid - size / 2), c.Point(left + size, mid + size / 2),
                        Vector2.Zero, Vector2.One, uint.MaxValue, 6 * c.Scale);
                    return;
                }
            }
            catch { /* Keep missing icons local to the item. */ }
        }
        c.Fill(left, mid - size / 2, size, size, Panel, 7);
        c.Edge(left, mid - size / 2, size, size, Rule, 7);
        c.Icon(fallback, left + size / 2, mid, size * .60f, Gold);
    }

    private static bool Choose(ObsidianCanvas c, float x, float y, float width, string id, ref int current, string[] choices)
    {
        c.Cursor(x, y);
        ImGui.SetNextItemWidth(width * c.Scale);
        return ImGui.Combo("##" + id, ref current, choices, choices.Length);
    }

    private static void End(ObsidianCanvas c, float y) => c.At(0, 0, c.Width, y + 12).Finish();
    private static void Heading(ObsidianCanvas c, string title, string subtitle, float reserved = 0)
    {
        c.Text(title, 4, 32, 34, c.Width - reserved - 10, Ink, true);
        c.Text(subtitle, 5, 77, 20, c.Width - 10, Silver);
    }
    private static void Metric(ObsidianCanvas c, float y, int i, string label, string value, uint color = Mint)
    {
        float w = (c.Width - 24) / 3, x = i * (w + 12);
        c.Fill(x, y, w, 105, Panel, 12);
        c.Edge(x, y, w, 105, Rule, 12);
        c.Text(label, x + 17, y + 28, 18, w - 34, Silver);
        c.Text(value, x + 17, y + 70, 31, w - 34, color, true);
    }
    private static ObsidianCanvas Card(ObsidianCanvas c, float y, float h, string title, ObsidianIcon icon)
    {
        var box = c.At(0, y, c.Width, h);
        box.Card(title, icon);
        return box;
    }
    private static void Field(ObsidianCanvas c, float y, string title, Action editor)
    {
        var w = Math.Min(260, c.Width * .36f);
        c.Text(title, 18, y + 21, 20, w - 25, Silver);
        c.Cursor(w, y + Math.Max(1, (42 - ImGui.GetFrameHeight() / c.Scale) / 2));
        ImGui.SetNextItemWidth((c.Width - w - 18) * c.Scale);
        ImGui.PushID(title);
        try { editor(); } finally { ImGui.PopID(); }
    }
    private static string Clean(string s, int limit = 64) =>
        string.Concat(s.Trim().Where(c => !char.IsControl(c))).Replace("##", "＃＃") is var v && v.Length > limit ?
        v[..(char.IsHighSurrogate(v[limit - 1]) ? limit - 1 : limit)] : v;
    private static void Line(ObsidianCanvas c, float y, string label, string value, uint tint = Mint)
    {
        float mid = c.Width * .49f;
        c.Text(label, 20, y, 21, mid - 24);
        c.Text(value, mid, y, 21, c.Width - mid - 19, tint, align: 1);
    }
    private static void Pager(ObsidianCanvas c, float y, ref int offset, int n, int size)
    {
        offset = Math.Clamp(offset, 0, Math.Max(0, (n - 1) / size * size));
        if (n <= size) return;
        if (offset > 0 && c.Button("prev", "Previous", 0, y, 138, 43)) offset -= size;
        c.Text($"{offset + 1}–{Math.Min(n, offset + size)} of {n}", 145, y + 21, 20, c.Width - 290, Silver, align: .5f);
        if (offset + size < n && c.Button("next", "Next", c.Width - 138, y, 138, 43)) offset += size;
    }
}
