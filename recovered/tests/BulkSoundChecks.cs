using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using GameOverlayCapture;
using GameOverlayCapture.Models;
using GameOverlayCapture.Services;
using SoundTarget=GameOverlayCapture.PatternAlertWindow.SoundTarget;

static class BulkSoundChecks
{
    private static void Require(bool ok,string label)
    {
        if(!ok) throw new Exception(label);
    }

    private static void Click(Button button)=>button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static int Edit(SoundTarget[] targets,Action<PatternAlertWindow> action)
    {
        List<AlertSound> sounds=[new("tone/1","첫째","기본"),new("tone/2","둘째","기본")];
        var dialog=new PatternAlertWindow("선택 테스트",targets,0,sounds,"tone/1","기본 알람음")
        {
            ShowActivated=false,WindowStartupLocation=WindowStartupLocation.Manual,Left=-4000,Top=0
        };
        Exception? failure=null;
        dialog.Dispatcher.InvokeAsync(()=>
        {
            try
            {
                Require(dialog.BatchPanel.IsVisible && !dialog.Message.IsVisible && !dialog.Apply.IsEnabled,
                    "batch editor only exposes sound controls");
                action(dialog);
            }
            catch(Exception ex) { failure=ex; }
            finally { if(dialog.IsVisible) dialog.Close(); }
        },DispatcherPriority.ContextIdle);
        dialog.ShowDialog();
        if(failure!=null) throw failure;
        return dialog.CommitSounds();
    }

    internal static void Run()
    {
        foreach(bool boss in new[]{false,true})
        {
            var group=new EffectGroup
            {
                Rules=EffectCatalog.All.Where(x=>x.Boss==boss).Take(3).Select((e,i)=>
                    e.Rule with {Name=$"효과 {i}",Alert=new(i!=0,"tone/1","유지")}).ToList()
            };
            var before=group.Rules.ToArray();
            var targets=before.Select((rule,i)=>SoundTarget.ForEffect(group,rule,"첫째",i==0?"tone/1":"tone/2")).ToArray();
            int count=Edit(targets,d=>
            {
                Click(d.BatchAll);
                Require(d.BatchTargets.SelectedItems.Count==3 && !d.Apply.IsEnabled,"require explicit sound");
                Click(d.BatchClear);
                d.BatchTargets.SelectedItems.Add(targets[0]);
                d.BatchSearch.Text="효과2";
                Require(d.BatchTargets.Items.Count==1,"filter batch targets");
                Click(d.BatchAll);
                d.BatchSearch.Clear();
                Require(d.BatchTargets.SelectedItems.Count==2,"preserve selection across target filters");
                d.Search.Text="둘째";
                d.Choices.SelectedValue="tone/2";
                Require(d.Apply.IsEnabled && group.Rules.SequenceEqual(before),"no edits until apply");
                Click(d.Apply);
            });
            Require(count==2 && group.Rules[1]==before[1] && new[]{0,2}.All(i=>
                group.Rules[i]==(before[i] with {Alert=before[i].Alert with {Sound="tone/2"}})),
                "preserve toggles, timing, icon, name and message during batch sound change");
            count=Edit(targets,d=>
            {
                string? Preview()=>d.Choices.SelectedItem?.GetType().GetProperty("Source")?.GetValue(d.Choices.SelectedItem)?.ToString();
                d.BatchTargets.SelectedItems.Add(targets[0]);
                d.Choices.SelectedIndex=0;
                Require(Preview()=="첫째","one selection previews its own default");
                d.BatchTargets.SelectedItems.Add(targets[1]);
                Require(Preview()=="조건별 기본음" && d.Apply.IsEnabled,"mixed selection restores by condition");
                Click(d.Apply);
            });
            Require(count==2 && group.Rules[0].Alert.Sound==null && group.Rules[1].Alert.Sound==null &&
                group.Rules[2].Alert.Sound=="tone/2","reset only selected sounds");
            Console.WriteLine("PASS condition-specific batch defaults");
            Console.WriteLine("PASS filtered multiselect changes only selected sounds in "+(boss?"debuffs":"buffs"));
        }
        var settings=new AlertSettings();
        var stages=BossPresets.Stages.Where(s=>s.Dungeon=="브리 레흐").ToArray();
        var stage=stages[0];
        var pattern=stage.Events[0];
        var options=new PatternAlert(false,"tone/2","직접 지정");
        settings.SetPattern(stage,pattern,options);
        var patterns=SoundTarget.ForDungeon(settings,stage,_=>"기본음");
        Require(patterns.Length==stages.Sum(s=>s.Events.Length) &&
            BossPresets.Stages.Where(s=>s.Dungeon=="탈라 가흐").All(s=>
                SoundTarget.ForDungeon(settings,s,_=>"기본음").Length==s.Events.Length),"all gates but only selected difficulty");
        Require(Edit(patterns,d=>{ Click(d.BatchAll);d.Choices.SelectedValue=PatternAlert.Silent; })==0 &&
            settings.Pattern(stage,pattern)==options,"cancel leaves patterns unchanged");
        Require(Edit(patterns,d=>
        {
            d.BatchTargets.SelectedItems.Add(patterns[0]);
            d.BatchTargets.SelectedItems.Add(patterns[stage.Events.Length]);
            d.Choices.SelectedValue=PatternAlert.Silent;
            Click(d.Apply);
        })==2 && settings.Pattern(stage,pattern)==(options with {Sound=PatternAlert.Silent}) &&
            settings.Pattern(stages[1],stages[1].Events[0]).Sound==PatternAlert.Silent &&
            settings.Pattern(stage,stage.Events[1])==PatternAlert.Default,"silence checked patterns across gates");
        Require(Edit(patterns,d=>{Click(d.BatchAll);d.Choices.SelectedIndex=0;Click(d.Apply);})==patterns.Length &&
            settings.Pattern(stage,pattern)==(options with {Sound=null}) &&
            settings.Pattern(stages[1],stages[1].Events[0])==PatternAlert.Default,"default sound keeps disabled pattern and message");
        Console.WriteLine("PASS multi-gate pattern sound scope, cancel, silent and restore default");
    }
}
