using Saraj.Core.Layout;

namespace Saraj.Core.Overlay;

/// <summary>
/// Lays out a simple diagram or flowchart: boxes in layers along the flow (top to bottom, or left to right),
/// each box after the boxes that lead to it, and links as straight lines between box edges. Loops are drawn but
/// don't change the layers. Positions are relative to the diagram's top-left corner, in pixels.
/// </summary>
public static class DiagramLayout
{
    public const int BoxHeight = 44;
    public const int LayerGap = 48;
    public const int SiblingGap = 28;
    public const int MinBoxWidth = 90;
    public const int MaxBoxWidth = 220;

    public sealed record Node(int Index, string Label, PixelRect Box);

    /// <summary>A link as a line from one box's edge to another's.</summary>
    public sealed record Link(int From, int To, (double X, double Y) Start, (double X, double Y) End);

    public sealed record Result(IReadOnlyList<Node> Nodes, IReadOnlyList<Link> Links, int Width, int Height);

    /// <param name="labels">Box labels, in order.</param>
    /// <param name="edges">Links between label indexes; null for a simple chain in order.</param>
    /// <param name="leftToRight">Flow left to right instead of top to bottom.</param>
    public static Result Arrange(IReadOnlyList<string> labels, IReadOnlyList<(int From, int To)>? edges, bool leftToRight, double fontSize = 15)
    {
        ArgumentNullException.ThrowIfNull(labels);
        var count = labels.Count;
        if (count == 0)
        {
            return new Result([], [], 0, 0);
        }

        var links = (edges ?? Enumerable.Range(0, count - 1).Select(i => (i, i + 1)).ToList())
            .Where(e => e.From >= 0 && e.From < count && e.To >= 0 && e.To < count && e.From != e.To)
            .Distinct()
            .ToList();

        var layer = Layers(count, links);
        var widths = labels.Select(l => Math.Clamp(TextMetrics.Measure(l, fontSize, MaxBoxWidth).Width, MinBoxWidth, MaxBoxWidth)).ToArray();
        var byLayer = Enumerable.Range(0, count).GroupBy(i => layer[i]).OrderBy(g => g.Key).Select(g => g.ToList()).ToList();
        OrderByParents(byLayer, links);

        // The thickest layer sets the cross-flow size; every layer is centred on it.
        var layerSpans = byLayer.Select(nodes => leftToRight
            ? (nodes.Count * BoxHeight) + ((nodes.Count - 1) * SiblingGap)
            : nodes.Sum(i => widths[i]) + ((nodes.Count - 1) * SiblingGap)).ToList();
        var cross = layerSpans.Max();
        var layerDepth = leftToRight ? byLayer.Select(nodes => nodes.Max(i => widths[i])).ToList() : byLayer.Select(_ => BoxHeight).ToList();

        var boxes = new PixelRect[count];
        var along = 0;
        for (var l = 0; l < byLayer.Count; l++)
        {
            var offset = (cross - layerSpans[l]) / 2;
            foreach (var i in byLayer[l])
            {
                if (leftToRight)
                {
                    boxes[i] = new PixelRect(along + ((layerDepth[l] - widths[i]) / 2), offset, widths[i], BoxHeight);
                    offset += BoxHeight + SiblingGap;
                }
                else
                {
                    boxes[i] = new PixelRect(offset, along, widths[i], BoxHeight);
                    offset += widths[i] + SiblingGap;
                }
            }

            along += layerDepth[l] + LayerGap;
        }

        var nodesOut = Enumerable.Range(0, count).Select(i => new Node(i, labels[i], boxes[i])).ToList();
        var linksOut = links.Select(e => new Link(e.From, e.To, EdgePoint(boxes[e.From], Centre(boxes[e.To])), EdgePoint(boxes[e.To], Centre(boxes[e.From])))).ToList();
        var width = boxes.Max(b => b.Right);
        var height = boxes.Max(b => b.Bottom);
        return new Result(nodesOut, linksOut, width, height);
    }

    /// <summary>Parses "Start; Check input; Done" or one label per line.</summary>
    public static IReadOnlyList<string> ParseLabels(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Split([';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => s.Length > 60 ? s[..60] + "…" : s)
            .Take(30)
            .ToList();
    }

    /// <summary>Parses links as "1>2, 2>3, 3>1" (1 is the first label). Null when the text is empty (a chain).</summary>
    public static IReadOnlyList<(int From, int To)>? ParseLinks(string? text, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var result = new List<(int, int)>();
        foreach (var part in text.Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var ends = part.Replace("->", ">", StringComparison.Ordinal).Split('>', StringSplitOptions.TrimEntries);
            if (ends.Length != 2 || !int.TryParse(ends[0], out var from) || !int.TryParse(ends[1], out var to))
            {
                error = $"Links look like \"1>2, 2>3\"; \"{part}\" doesn't.";
                return null;
            }

            result.Add((from - 1, to - 1));
        }

        return result;
    }

    /// <summary>Longest path from the roots, ignoring links that close a loop.</summary>
    private static int[] Layers(int count, List<(int From, int To)> links)
    {
        var forward = new List<(int From, int To)>();
        var state = new int[count]; // 0 new, 1 on the path, 2 done
        var outgoing = Enumerable.Range(0, count).Select(i => links.Where(e => e.From == i).Select(e => e.To).ToList()).ToArray();

        void Visit(int node)
        {
            state[node] = 1;
            foreach (var next in outgoing[node])
            {
                if (state[next] == 1)
                {
                    continue; // a loop back: drawn, but not used for layers
                }

                forward.Add((node, next));
                if (state[next] == 0)
                {
                    Visit(next);
                }
            }

            state[node] = 2;
        }

        for (var i = 0; i < count; i++)
        {
            if (state[i] == 0)
            {
                Visit(i);
            }
        }

        var layer = new int[count];
        for (var pass = 0; pass < count; pass++)
        {
            var changed = false;
            foreach (var (from, to) in forward)
            {
                if (layer[to] < layer[from] + 1)
                {
                    layer[to] = layer[from] + 1;
                    changed = true;
                }
            }

            if (!changed)
            {
                break;
            }
        }

        return layer;
    }

    /// <summary>Orders each layer by the average position of the boxes leading to it, so lines cross less.</summary>
    private static void OrderByParents(List<List<int>> byLayer, List<(int From, int To)> links)
    {
        for (var l = 1; l < byLayer.Count; l++)
        {
            var previous = byLayer[l - 1];
            byLayer[l] = byLayer[l]
                .OrderBy(i =>
                {
                    var parents = links.Where(e => e.To == i && previous.Contains(e.From)).Select(e => previous.IndexOf(e.From)).ToList();
                    return parents.Count == 0 ? double.MaxValue : parents.Average();
                })
                .ThenBy(i => i)
                .ToList();
        }
    }

    private static (double X, double Y) Centre(PixelRect box) => (box.Left + (box.Width / 2.0), box.Top + (box.Height / 2.0));

    /// <summary>Where the line from a box's centre towards a point leaves the box.</summary>
    private static (double X, double Y) EdgePoint(PixelRect box, (double X, double Y) toward)
    {
        var (cx, cy) = Centre(box);
        var dx = toward.X - cx;
        var dy = toward.Y - cy;
        if (dx == 0 && dy == 0)
        {
            return (cx, cy);
        }

        var scale = Math.Min(
            dx == 0 ? double.MaxValue : (box.Width / 2.0) / Math.Abs(dx),
            dy == 0 ? double.MaxValue : (box.Height / 2.0) / Math.Abs(dy));
        return (cx + (dx * scale), cy + (dy * scale));
    }
}
