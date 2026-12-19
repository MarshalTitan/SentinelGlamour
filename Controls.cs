using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using SentinelCore.UI;
using static SentinelCore.UI.Obsidian;

namespace SentinelGlamour;

internal sealed partial class Feature
{
    private readonly Dictionary<uint, ISharedImmediateTexture?> icons = [];
    private void DrawGameIcon(ObsidianCanvas c, uint icon, float left, float mid, float size, ObsidianIcon fallback, int slot = -1)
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
        // A category symbol remains visible while native textures are loading or unavailable.
        c.Fill(left, mid - size / 2, size, size, Mint, 8, .065f);
        c.Edge(left, mid - size / 2, size, size, Rule, 8);
        var tile = new ObsidianCanvas(c.Point(left, mid - size/2), c.Scale*size/40, 40, 40);
        void Line(params ReadOnlySpan<float> points)
        {
            for (int i=2; i<points.Length; i+=2)
                tile.Line(points[i-2],points[i-1],points[i],points[i+1],Mint,1.75f);
        }
        switch (slot)
        {
            case 0:
                Line(13,23,25,11,31,9,29,15,17,27);
                Line(9,20,20,31);
                Line(15,25,9,31);
                break;
            case 1: tile.Icon(ObsidianIcon.Shield,20,20,24,Mint); break;
            case 2:
                Line(11,23,14,10,26,10,29,23);
                Line(12,19,28,19);
                Line(6,23,34,23,31,27,9,27,6,23);
                break;
            case 3:
                Line(13,18,10,20,6,14,14,9,17,12,23,12,26,9,34,14,30,20,27,18,27,31,13,31,13,18);
                Line(13,27,27,27);
                break;
            case 4:
                Line(13,31,13,25,8,18,10,16,14,19,14,11,17,10,18,15,18,8,21,8,22,15,
                    22,10,25,10,26,16,27,13,30,14,29,20,26,25,26,31,13,31);
                Line(13,26,26,26);
                break;
            case 5:
                Line(12,10,28,10,30,31,23,31,20,19,17,31,10,31,12,10);
                Line(12,14,28,14);
                break;
            case 6:
                Line(10,9,25,9,23,20,30,24,32,27,32,30,10,30,10,9);
                Line(10,13,24,13);
                Line(10,26,31,26);
                break;
            case >=7 and <=11:
                tile.Circle(20,23,8,Mint,1.8f);
                Line(14,11,17,8,23,8,26,11,20,17,14,11,26,11);
                break;
            default: tile.Icon(fallback,20,20,24,Mint); break;
        }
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
