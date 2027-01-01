using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GameOverlayCapture.Models;
using GameOverlayCapture.Services;

namespace GameOverlayCapture;

public partial class PatternAlertWindow
{
    internal sealed record SoundTarget(string Name,string Summary,ImageSource? Icon,Action<string?> SetSound,string? DefaultSound=null)
    {
        internal static SoundTarget ForEffect(EffectGroup group,EffectRule rule,string sound,string? defaultSound=null) =>
            new(rule.Name,Describe(rule.Alert,sound),rule.Icon,id=>
            {
                int index=group.Rules.FindIndex(r=>r.Id==rule.Id);
                if(index<0) return;
                var current=group.Rules[index];
                group.Rules[index]=current with {Alert=current.Alert with {Sound=id}};
            },defaultSound);

        internal static SoundTarget[] ForDungeon(AlertSettings profile,BossStage selected,Func<PatternAlert,string> soundTitle) =>
            BossPresets.Stages.Where(stage=>stage.Dungeon==selected.Dungeon &&
                (selected.Dungeon!="탈라 가흐" || stage.Id==selected.Id))
                .SelectMany(stage=>profile.Events(stage).Select(pattern=>
                {
                    var alert=profile.Pattern(stage,pattern);
                    return new SoundTarget($"{pattern.Hp}%  ·  {pattern.Pattern}",
                        $"{stage.Stage}  ·  {Describe(alert,soundTitle(alert))}",null,
                        id=>profile.SetPattern(stage,pattern,profile.Pattern(stage,pattern) with {Sound=id}));
                })).ToArray();

        private static string Describe(PatternAlert alert,string sound)=>alert.Enabled ? sound : "꺼짐  ·  "+sound;
    }

    private readonly SoundTarget[] batch=[];
    private readonly HashSet<SoundTarget> selection=[];
    private bool filteringBatch,awaitingChoice;

    internal PatternAlertWindow(string context,SoundTarget[] targets,int volume,List<AlertSound> sounds,
        string fallback,string defaultLabel)
        :this(volume,sounds,fallback,defaultLabel,PatternAlert.Default,null,null)
    {
        batch=targets;
        Title="알람음 일괄 변경";
        Width=810;
        MinWidth=720;
        Location.Text=context;
        Pattern.Text="선택한 항목의 알람음만 변경합니다";
        MessageHeader.Visibility=Message.Visibility=Defaults.Visibility=Play.Visibility=Visibility.Collapsed;
        SoundHeader.Margin=new Thickness(0,0,0,7);
        SoundHeader.Height=25;
        BatchPanel.Visibility=Visibility.Visible;
        BatchTargets.ItemsSource=batch;
        awaitingChoice=true;
        Choices.SelectedIndex=-1;
        UpdateBatchDefault();
        Update();
    }

    private void UpdateBatchDefault()
    {
        if(batch[0].DefaultSound!=null)
        {
            IEnumerable<SoundTarget> targets=selection.Count>0 ? selection : batch;
            var defaults=targets.Select(t=>t.DefaultSound).Distinct().Take(2).ToArray();
            SetDefaultSound(defaults.Length==1 ? defaults[0] : null);
        }
    }

    private void UpdateBatch()
    {
        BatchCount.Text=$"{selection.Count} / {batch.Length}개 선택";
        BatchClear.IsEnabled=selection.Count>0;
        BatchAll.IsEnabled=BatchTargets.SelectedItems.Count<BatchTargets.Items.Count;
        Apply.IsEnabled=!awaitingChoice && selection.Count>0;
        Apply.Content=selection.Count>0 ? $"{selection.Count}개에 적용" : "적용";
    }

    private void FilterBatch(object sender,TextChangedEventArgs e)
    {
        if(batch.Length==0) return;
        string query=BatchSearch.Text.Replace(" ","");
        var visible=batch.Where(t=>t.Name.Replace(" ","").Contains(query,StringComparison.OrdinalIgnoreCase) ||
            t.Summary.Replace(" ","").Contains(query,StringComparison.OrdinalIgnoreCase)).ToArray();
        filteringBatch=true;
        try
        {
            BatchTargets.ItemsSource=visible;
            foreach(var target in visible.Where(selection.Contains)) BatchTargets.SelectedItems.Add(target);
        }
        finally { filteringBatch=false; }
        BatchAll.Content=query.Length==0 ? "전체 선택" : "결과 선택";
        NoTargets.Visibility=visible.Length==0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateBatch();
    }

    private void ChangeBatchSelection(object sender,SelectionChangedEventArgs e)
    {
        if(filteringBatch) return;
        foreach(SoundTarget item in e.RemovedItems) selection.Remove(item);
        foreach(SoundTarget item in e.AddedItems) selection.Add(item);
        UpdateBatchDefault();
        UpdateBatch();
    }

    private void SelectBatch(object sender,RoutedEventArgs e)=>BatchTargets.SelectAll();

    private void ClearBatch(object sender,RoutedEventArgs e)
    {
        selection.Clear();
        BatchTargets.UnselectAll();
        UpdateBatchDefault();
        UpdateBatch();
    }

    // The caller checks the profile after the modal closes. Search and
    // playback never mutate rules, and hidden checked rows stay selected.
    internal int CommitSounds()
    {
        if(DialogResult!=true) return 0;
        foreach(var target in selection) target.SetSound(selected.Id);
        return selection.Count;
    }
}
