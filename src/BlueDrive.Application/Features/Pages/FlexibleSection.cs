using System.Text.Json.Nodes;
using static BlueDrive.Application.Features.Pages.JsonSchemaLite;

namespace BlueDrive.Application.Features.Pages;

/// <summary>
/// The flexible section (SP-065): web parts stand anywhere on a grid of 12 columns, each with <c>grid: { x, y, w, h }</c> in cells.
/// Two people moving web parts at the same time can leave them on top of each other, so saving arranges instead of refusing: a web part
/// in the way goes below. The editor (<c>web/src/features/pages/flexGrid.ts</c>) shows the page by the same rule.
/// </summary>
public static class FlexibleSection
{
    public const string Layout = "flexible";
    public const int Columns = 12, DefaultWidth = 6, DefaultHeight = 6;

    public static readonly JsonObject GridSchema = Obj(("x", Int(0, Columns - 1), true), ("y", Int(0, 100_000), true), ("w", Int(1, Columns), true), ("h", Int(1, 200), true));

    private sealed record Box(int X, int Y, int W, int H)
    {
        public bool Hits(Box o) => X < o.X + o.W && o.X < X + W && Y < o.Y + o.H && o.Y < Y + H;
    }

    /// <summary>Gives every web part its own place and puts them in reading order (what search, readers aloud and phones follow).</summary>
    public static void Arrange(JsonArray webParts)
    {
        var parts = webParts.OfType<JsonObject>().Select((wp, i) => (Part: wp, Index: i, Box: BoxOf(wp))).ToList();
        var placed = new List<(JsonObject Part, Box Box)>();
        foreach (var p in parts.Where(p => p.Box is not null).OrderBy(p => p.Box!.Y).ThenBy(p => p.Box!.X).ThenBy(p => p.Index))
        {
            var box = p.Box!;
            while (placed.Where(o => o.Box.Hits(box)).Select(o => (int?)(o.Box.Y + o.Box.H)).Max() is { } below) box = box with { Y = below };
            placed.Add((p.Part, box));
        }
        foreach (var p in parts.Where(p => p.Box is null))
            placed.Add((p.Part, new Box(0, placed.Select(o => o.Box.Y + o.Box.H).DefaultIfEmpty(0).Max(), DefaultWidth, DefaultHeight)));
        webParts.Clear();
        foreach (var (part, box) in placed.OrderBy(p => p.Box.Y).ThenBy(p => p.Box.X))
        {
            part["grid"] = new JsonObject { ["x"] = box.X, ["y"] = box.Y, ["w"] = box.W, ["h"] = box.H };
            webParts.Add(part);
        }
    }

    private static Box? BoxOf(JsonObject wp)
    {
        if (wp["grid"] is not JsonObject g) return null;
        var w = Math.Clamp(g["w"]!.GetValue<int>(), 1, Columns);
        return new Box(Math.Clamp(g["x"]!.GetValue<int>(), 0, Columns - w), g["y"]!.GetValue<int>(), w, g["h"]!.GetValue<int>());
    }
}
