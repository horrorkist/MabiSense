using System;
using System.Linq;
using GameOverlayCapture.Models;

namespace GameOverlayCapture.Services;

// A boundary in the visible, flattened list and its equivalent after removing the dragged rows.
internal sealed record OverlayDrop(Layer? Group, Layer? Before, int Boundary, int Position, bool Unchanged)
{
    public static OverlayDrop Resolve(GameProfile profile, Layer[] moving, Layer? target, double rowFraction)
    {
        bool includesGroup = moving.Any(x => x.IsGroup);
        if (includesGroup && moving.Any(x => !profile.Layers.Contains(x)))
            throw new InvalidOperationException("그룹과 그룹 구성 항목은 따로 이동하세요.");

        var roots = profile.Layers;
        var parent = target == null ? null : roots.Find(x => x.Members.Contains(target));
        // The top edge of a group inserts before it. Its body appends a new member.
        var group = includesGroup ? null :
            target?.IsGroup == true && rowFraction >= .25 ? target : parent;
        var list = group?.Members ?? roots;
        int slot;
        if (target == null || target == group) slot = list.Count;
        else
        {
            var anchor = includesGroup ? parent ?? target : target;
            slot = list.IndexOf(anchor) + (rowFraction >= .5 ? 1 : 0);
        }

        int boundary = group == null
            ? roots.Take(slot).Sum(x => 1 + x.Members.Count)
            : profile.All.TakeWhile(x => x != group).Count() + 1 + slot;
        var selected = moving.ToHashSet();
        int index = list.Take(slot).Count(x => !selected.Contains(x));
        var before = list.Skip(slot).FirstOrDefault(x => !selected.Contains(x));
        bool unchanged = list.Skip(index).Take(moving.Length).SequenceEqual(moving);
        return new(group,before,boundary,index+1,unchanged);
    }
}
