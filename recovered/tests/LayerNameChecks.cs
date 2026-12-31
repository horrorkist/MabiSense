using System;
using System.Linq;
using GameOverlayCapture.Models;
using GameOverlayCapture.Services;

static class LayerNameChecks
{
    public static void Run()
    {
        var profile = new GameProfile();
        profile.AddLayer(new() { Label = "  " });
        profile.AddLayer(new());
        profile.AddLayer(new());
        profile.Layers.RemoveAt(1);
        profile.AddLayer(new());
        if (!profile.All.Select(x => x.Label).SequenceEqual(["오버레이", "오버레이 3", "오버레이 2"]))
            throw new Exception("Default layer names must reuse the first available number.");

        var group = new Layer { IsGroup = true, Label = "새 그룹", Members = [new() { Label = "HUD" }] };
        profile.AddLayer(group);
        profile.AddLayer(new() { IsGroup = true, Label = "새 그룹" });
        profile.AddLayer(new() { Label = " hud " });
        if (profile.Layers[^2].Label != "새 그룹 2" || profile.Layers[^1].Label != "hud 2")
            throw new Exception("Groups and their members must reserve names across the profile.");

        profile.AddLayer(ProfileService.Copy(group), isCopy:true);
        profile.AddLayer(ProfileService.Copy(group), isCopy:true);
        if (group.Members[0].Label != "HUD" || profile.Layers[^1].Label != "새 그룹 복사본 2" ||
            profile.Layers[^1].Members[0].Label != "HUD 복사본 2")
            throw new Exception("Copies must preserve the original and number all copied members.");

        string longName = new string('A',77) + "🌙B";
        profile.AddLayer(new() { Label = longName });
        profile.AddLayer(new() { Label = longName });
        if (profile.Layers[^1].Label != new string('A',77) + " 2")
            throw new Exception("Numbered names must fit the editor without splitting a surrogate pair.");
        Console.WriteLine("PASS unique layer names, groups, copied members and length limits");
    }
}
