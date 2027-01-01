using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using GameOverlayCapture.Models;
using GameOverlayCapture.Services;

namespace GameOverlayCapture;

public partial class EffectCatalogWindow : Window
{
    private sealed record Choice(CatalogEffect Effect, string? Existing, string[] Similar)
    {
        public string Badge => Existing!=null ? "등록됨" : Similar.Length==0 ? "" :
            Effect.Boss ? "유사 아이콘" : "이름으로 구분";
        public override string ToString() => Effect.Name;
    }

    private readonly Choice[] choices;
    private readonly bool boss;
    internal EffectRule? Result { get; private set; }

    internal EffectCatalogWindow(bool boss, IReadOnlyList<EffectRule> registered)
    {
        InitializeComponent();
        this.boss=boss;
        Heading.Text=Title=boss ? "보스 디버프 추가" : "내 버프 추가";
        var entries=EffectCatalog.All.Where(e=>e.Boss==boss).ToArray();
        choices=entries.Select(e=>new Choice(e,
            registered.FirstOrDefault(r=>EffectCatalog.SameEffect(r,e.Rule,boss)) is {} hit ? (hit.Arcana==null?hit.Name:$"{hit.Arcana} · {hit.Name}") : null,
            entries.Where(o=>o.Id!=e.Id && (boss || o.Name!=e.Name) && EffectScan.SameIcon(o.Rule,e.Rule))
                   .Select(o=>o.Name==e.Name ? $"#{o.Id}" : o.Name).Distinct().ToArray())).ToArray();
        Category.ItemsSource=entries.Select(e=>e.Category).Distinct().Prepend("전체 분류").ToArray();
        Category.SelectedIndex=0;
        Loaded+=(_,_)=>Search.Focus();
    }

    private void Filter(object sender,RoutedEventArgs e)
    {
        if (choices==null) return;
        Prompt.Visibility=Search.Text.Length==0 ? Visibility.Visible : Visibility.Collapsed;
        var found=choices.Where(c=>(Category.SelectedIndex<=0 || c.Effect.Category==(string)Category.SelectedItem)
            && c.Effect.Matches(Search.Text)).ToArray();
        Count.Text=$"{found.Length} / {choices.Length}개";
        Items.ItemsSource=found;
        Items.SelectedIndex=found.Length>0 ? 0 : -1;
        Empty.Visibility=found.Length==0 ? Visibility.Visible : Visibility.Collapsed;
        if(found.Length>0) Items.ScrollIntoView(found[0]);
        UpdateHint();
    }

    private void SearchKey(object sender,KeyEventArgs e)
    {
        if(e.Key!=Key.Down || Items.SelectedIndex<0) return;
        Items.Focus();
        (Items.ItemContainerGenerator.ContainerFromIndex(Items.SelectedIndex) as ListBoxItem)?.Focus();
        e.Handled=true;
    }

    private void Selected(object sender,SelectionChangedEventArgs e)=>UpdateHint();

    private void UpdateHint()
    {
        var choice=Items.SelectedItem as Choice;
        Next.IsEnabled=choice!=null && choice.Existing==null;
        Hint.Text=choice==null ? "" :
            choice.Existing!=null ? $"‘{choice.Existing}’으로 이미 등록되어 있습니다. 기존 알람 설정을 확인하세요." :
            !boss && choice.Similar.Length>0 ? $"아이콘을 공유하는 버프는 옆에 표시된 이름으로 구분합니다. 감지할 이름은 ‘{choice.Effect.Name}’입니다." :
            choice.Effect.Rule.Arcana is {} label ? $"{label}  ·  {choice.Effect.Duration}  ·  권장 조건은 {choice.Effect.Rule.Condition}입니다." :
            choice.Effect.Id==1026 ? "매달린 남자와 세계 등 일부 방해 카드는 같은 그림입니다. 보스에 표시된 카드 종류를 구분할 수 없습니다." :
            choice.Similar.Length>0 ? $"아이콘만으로 {string.Join(", ",choice.Similar)} 효과와 구분하기 어렵습니다." :
            choice.Effect.Category=="개별 스킬 아이콘" ? "공통 효과로 표시되는 스킬입니다. 보스 바에 표시된 그림과 일치할 때만 선택하세요." :
            choice.Effect.Id is 1164 or 1165 or 1166 ? "여러 스킬이 공유하는 효과입니다. 스킬이나 시전자가 달라도 같은 아이콘을 감지합니다." :
            boss ? "보스 체력바 위 아이콘과 일치하는지 확인하세요." : "";
        SelectionNote.Visibility=Hint.Text.Length==0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void DoubleClick(object sender,MouseButtonEventArgs e)
    {
        if(e.ChangedButton==MouseButton.Left && sender is ListBoxItem {IsSelected:true}) Choose(sender,e);
    }

    private void Choose(object sender,RoutedEventArgs e)
    {
        if(Items.SelectedItem is not Choice { Existing:null } choice) return;
        var rule=choice.Effect.Rule;
        Result=rule with { Pixels=rule.Pixels.ToArray() };
        DialogResult=true;
    }
}
