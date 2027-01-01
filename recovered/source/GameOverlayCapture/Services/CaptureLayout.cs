using System;
using System.Collections.Generic;
using System.Linq;
using GameOverlayCapture.Models;

namespace GameOverlayCapture.Services;

// Projection is shared by the editor, native windows and the ungroup operation.
// All coordinates here are physical px, except relative Placement offsets (DIP).
internal static class CaptureLayout
{
    // Reserve space at configuration time. Readiness never participates in layout.
    internal static int Margin(int size) => Math.Clamp(size/9,4,9);

    internal static int OuterMargin(Layer layer) => !layer.IsGroup && layer.ReadyBorder
        ? Margin(Math.Min(layer.WindowRect.Width,layer.WindowRect.Height)) : 0;

    // A standalone layer stores its icon bounds. Only its native window grows.
    internal static RectData WindowBounds(Layer layer,RectData icon)
    {
        int m=OuterMargin(layer);
        return m==0 ? icon : new(icon.X-m,icon.Y-m,icon.Width+2*m,icon.Height+2*m);
    }

    internal static RectData[] Destinations(Layer layer)
    {
        if(layer.IsGroup) return Tiles(layer);
        int m=OuterMargin(layer);
        return [layer.WindowRect with { X=m,Y=m }];
    }

    private readonly record struct Grid(int Count, int Columns, int Size, int Gap, Flow FlowDirection,int Margin)
    {
        private bool Vertical => FlowDirection is Flow.Down or Flow.Up;
        private int Across => Math.Min(Columns, Count);
        private int Lines => (Count - 1) / Columns + 1;
        private int Span => Size + Math.Max(Gap,2*Margin);
        public RectData Bounds(RectData origin) => origin with
        {
            Width = checked(((Vertical ? Lines : Across)-1) * Span + Size + 2*Margin),
            Height = checked(((Vertical ? Across : Lines)-1) * Span + Size + 2*Margin)
        };

        public RectData Cell(int slot)
        {
            int main = slot % Columns, line = slot / Columns;
            int used = Math.Min(Columns, Count - line * Columns);
            if (FlowDirection is Flow.Left or Flow.Up) main = used - 1 - main;
            int offset = main * Span + (Across - used) * Span / 2;
            return new(Margin+(Vertical ? line * Span : offset), Margin+(Vertical ? offset : line * Span), Size, Size);
        }
    }

    private static Grid Spec(Layer layer, LayoutItem? draft, bool full = false)
    {
        var layout = draft ?? layer.Layout;
        int count = !full && layout?.Compact == true
            ? layer.Members.Count(m => !m.Hidden)
            : layer.Members.Count;
        int size=draft?.CellSize ?? layer.CellSize;
        int margin=layer.Members.Any(tile=>tile.ReadyBorder) ? Margin(size) : 0;
        return new(Math.Max(1, count), Math.Max(1, draft?.Columns ?? layer.Columns),
            size, draft?.Gap ?? layer.Gap, layout?.Flow ?? Flow.Right,margin);
    }

    private static (double X,double Y) Pivot(RectData box,Pin pin) =>
        ((int)pin%3*box.Width*.5,(int)pin/3*box.Height*.5);

    internal static RectData Bounds(Layer layer, LayoutItem? draft = null, bool full = false)
    {
        if (!layer.IsGroup) return layer.WindowRect;
        var box=Spec(layer,draft,full).Bounds(layer.WindowRect);
        if ((draft??layer.Layout)?.Place is not {Target:"absolute",AtPivot:true} p) return box;
        var pivot=Pivot(box,p.Self);
        return box with {X=(int)Math.Round(p.X-pivot.X),Y=(int)Math.Round(p.Y-pivot.Y)};
    }

    // Old absolute coordinates describe the top left of the expanded grid.
    // Convert once, before editing membership or dimensions. Retain half pixels.
    internal static LayoutItem AnchorGroup(Layer layer,LayoutItem item)
    {
        if (!layer.IsGroup || item.Place is not {Target:"absolute",AtPivot:false} p) return item;
        var box=Bounds(layer,item);
        var shift=Inset(layer,box,p,item);
        var pin=p.Self==Pin.TopLeft ? Pin.Center : p.Self;
        var pivot=Pivot(box,pin);
        return item with {Place=p with {AtPivot=true,Self=pin,
            X=Math.Round(p.X)+shift.X+pivot.X,Y=Math.Round(p.Y)+shift.Y+pivot.Y}};
    }

    // One pass per DWM render. Keep indices aligned with Members, including invisible handles.
    internal static RectData[] Tiles(Layer layer, LayoutItem? draft = null)
    {
        if (!layer.IsGroup) return [layer.WindowRect with { X=0, Y=0 }];
        var grid = Spec(layer,draft);
        bool compact = (draft ?? layer.Layout)?.Compact == true;
        var cells = new RectData[layer.Members.Count];
        int slot = 0;
        for (int i=0; i<cells.Length; i++)
        {
            cells[i] = grid.Cell(Math.Min(slot,grid.Count-1));
            if (!compact || !layer.Members[i].Hidden) slot++;
        }
        return cells;
    }

    internal static RectData Tile(Layer layer, int memberIndex, LayoutItem? draft = null)
    {
        if (!layer.IsGroup) return layer.WindowRect with { X=0, Y=0 };
        var grid = Spec(layer,draft);
        int slot = (draft ?? layer.Layout)?.Compact == true
            ? layer.Members.Take(memberIndex).Count(m => !m.Hidden) : memberIndex;
        return grid.Cell(Math.Clamp(slot,0,grid.Count-1));
    }

    private static (int X,int Y) Inset(Layer layer, RectData size, Placement place, LayoutItem? draft)
    {
        // An absolute origin describes the fully expanded group. Preserve its pivot when compacted.
        var full = Bounds(layer,draft,full:true);
        return ((int)Math.Round((full.Width-size.Width)*((int)place.Self%3)/2d),
                (int)Math.Round((full.Height-size.Height)*((int)place.Self/3)/2d));
    }

    internal static LayoutItem Move(Layer layer, LayoutItem item, RectData current, int newX, int newY, double dpi,
        RectData? target = null)
    {
        var place = item.Place;
        if (place.Target == "absolute")
        {
            if (!layer.IsGroup) return item with { Place=place with {X=newX,Y=newY} };
            var pivot=Pivot(current,place.Self);
            return item with { Place=place with {AtPivot=true,X=newX+pivot.X,Y=newY+pivot.Y} };
        }
        // A saved offset can be outside the client after a resize. A drag starts from
        // the visible, clamped position and must also discard the previous overshoot.
        if (target != null)
        {
            var zero = DisplayGeometry.Place(place with { X=0,Y=0 },target,current.Width,current.Height,dpi);
            return item with { Place = place with { X=(newX-zero.X)/dpi, Y=(newY-zero.Y)/dpi } };
        }
        return item with { Place = place with
        {
            X=place.X+(newX-current.X)/dpi, Y=place.Y+(newY-current.Y)/dpi
        }};
    }

    internal static IReadOnlyDictionary<string,RectData> Project(GameProfile profile, RectData client,
        double dpiScale, RectData? boss, IReadOnlyDictionary<string,LayoutItem>? draft = null)
    {
        var roots = profile.Layers.ToDictionary(l=>l.Id);
        var result = new Dictionary<string,RectData>();
        LayoutItem? Edit(Layer layer) => draft?.GetValueOrDefault(layer.Id);
        Placement? Position(Layer layer) => (Edit(layer) ?? layer.Layout)?.Place;
        RectData Resolve(Layer layer)
        {
            var item = Edit(layer);
            var size = Bounds(layer,item);
            var place = Position(layer);
            if (place == null) return size;
            if (place.Target == "absolute")
            {
                if (layer.IsGroup && place.AtPivot) return size;
                var shift = Inset(layer,size,place,item);
                return size with { X=(int)Math.Round(place.X)+shift.X, Y=(int)Math.Round(place.Y)+shift.Y };
            }
            if (client.Width<=0 || client.Height<=0) return size;
            if (place.Target=="boss" && boss==null) place = NoticeLayout.Fallback;
            var target = place.Target switch
            {
                "client" => client,
                "boss" => boss,
                _ => result.GetValueOrDefault(place.Target)
            };
            if (target == null) return size;
            return DisplayGeometry.Clamp(
                DisplayGeometry.Place(place,target,size.Width,size.Height,dpiScale),client);
        }

        // Resolve targets before followers. A cyclic import falls back to saved positions
        // without unbounded recursion, even for a very long chain.
        var chain = new List<Layer>();
        var seen = new HashSet<Layer>();
        foreach (var root in profile.Layers)
        {
            if (result.ContainsKey(root.Id)) continue;
            var next = root;
            while (true)
            {
                if (!seen.Add(next))
                {
                    for (int i=chain.IndexOf(next); i<chain.Count; i++)
                        result[chain[i].Id] = Bounds(chain[i],Edit(chain[i]));
                    break;
                }
                chain.Add(next);
                var target = Position(next)?.Target;
                if (target is null or "client" or "absolute" or "boss" ||
                    result.ContainsKey(target) || !roots.TryGetValue(target,out next)) break;
            }
            for (int i=chain.Count-1; i>=0; i--)
            {
                var layer = chain[i];
                if (!result.ContainsKey(layer.Id)) result[layer.Id] = Resolve(layer);
            }
            chain.Clear();
            seen.Clear();
        }
        return result;
    }
}
