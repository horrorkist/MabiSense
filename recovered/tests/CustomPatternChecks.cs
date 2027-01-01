using System;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using GameOverlayCapture;
using GameOverlayCapture.Models;
using GameOverlayCapture.Services;

internal static class CustomPatternChecks
{
    private static void Require(bool ok,string label)
    {
        if(!ok) throw new Exception(label);
    }

    internal static void Run()
    {
        var stage=BossPresets.Stages.Single(s=>s.Id=="b2");
        var settings=new AlertSettings();
        var draft=new BossPattern(0,CustomPattern.DefaultName,CustomPattern.DefaultAction,Guid.NewGuid().ToString("N"));
        var dialog=new PatternAlertWindow(stage,draft,settings,[])
        {
            ShowActivated=false,WindowStartupLocation=WindowStartupLocation.Manual,Left=-4000,Top=0
        };
        Exception? failure=null;
        dialog.Dispatcher.InvokeAsync(()=>
        {
            try
            {
                void Apply(string hp)
                {
                    dialog.CustomHp.Text=hp;
                    dialog.Apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                foreach(var invalid in new[]{"","0","100.01","1.234","44.00001","55%%",stage.Events[0].Hp.ToString()})
                {
                    Apply(invalid);
                    Require(dialog.IsVisible && dialog.CustomResult==null && dialog.Status.Text.Length>0,
                        "invalid or duplicate HP must keep the editor open");
                }
                dialog.CustomName.Text="테스트 패턴";
                dialog.Message.Text="이동";
                dialog.Choices.SelectedValue=PatternAlert.Silent;
                Apply("47.25%");
            }
            catch(Exception ex) { failure=ex; }
            finally { if(dialog.IsVisible) dialog.Close(); }
        },DispatcherPriority.ContextIdle);
        bool? applied=dialog.ShowDialog();
        if(failure!=null) throw failure;
        var pattern=dialog.CustomResult!;
        Require(applied==true && pattern is {Hp:47.25m,Pattern:"테스트 패턴"} &&
            dialog.Result==new PatternAlert(true,PatternAlert.Silent,"이동"),"save custom HP, title, message and sound");
        settings.SaveCustom(stage,pattern);
        settings.SetPattern(stage,pattern,dialog.Result!);
        var restored=JsonSerializer.Deserialize<AlertSettings>(JsonSerializer.Serialize(settings))!;
        restored.Normalize();
        var events=restored.Events(stage);
        Require(events.SequenceEqual(stage.Events.Append(pattern).OrderByDescending(p=>p.Hp)) &&
            restored.Pattern(stage,pattern)==dialog.Result,"merged order and profile round trip");
        Require(!new AlertSettings().Events(stage).Any(p=>p.Custom) &&
            BossPresets.Stages.Where(s=>s!=stage).All(s=>!restored.Events(s).Any(p=>p.Custom)),
            "presets, other profiles and stages remain unchanged");
        Require(restored.HasThreshold(stage,47.25m,draft.CustomId+"x") &&
            !restored.HasThreshold(stage,47.25m,draft.CustomId!),"only allow editing the original alarm in place");

        var fight=new Encounter();
        BossPattern? Observe(decimal hp,long now)=>fight.Observe(stage,hp,now,settings:restored);
        Observe(48,0);
        Observe(48,200);
        Require(Observe(47.35m,400)==null && Observe(47.34m,600)==pattern && Observe(47,800)==null,
            "custom HP uses two samples, the same 0.1 point tolerance and one alert per crossing");
        fight.Reset(stage.Id);
        restored.SetPattern(stage,pattern,dialog.Result! with {Enabled=false});
        Observe(48,1000);
        Observe(48,1200);
        Observe(47.35m,1400);
        Require(Observe(47.34m,1600)==null,"disabled custom pattern");
        PatternAlertWindow.SoundTarget.ForDungeon(restored,stage,_=>"기본음")
            .Single(t=>t.Name.Contains(pattern.Pattern)).SetSound("tone/1");
        string key=DisplaySettings.RuleKey(stage,pattern);
        var display=new DisplaySettings();
        display.Overrides[key]=new();
        display.Routes[key]="group:test";
        var edited=pattern with {Hp=55.5m};
        restored.SaveCustom(stage,edited);
        Require(DisplaySettings.RuleKey(stage,edited)==key && restored.Events(stage).Single(p=>p.Custom)==edited &&
            restored.Pattern(stage,edited)==new PatternAlert(false,"tone/1","이동"),"edit keeps overrides and batch sound");
        restored.RemoveCustom(stage,edited,display);
        Require(restored.Events(stage).SequenceEqual(stage.Events) && !restored.Patterns.ContainsKey(key) &&
            !display.Overrides.ContainsKey(key) && !display.Routes.ContainsKey(key),"delete cleans up the custom rule");
        Console.WriteLine("PASS custom boss patterns");
    }
}
