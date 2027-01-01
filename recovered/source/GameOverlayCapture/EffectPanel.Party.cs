using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using GameOverlayCapture.Models;
using GameOverlayCapture.Native;
using GameOverlayCapture.Services;

namespace GameOverlayCapture;

public partial class EffectPanel
{
    private readonly PartyTracker partyTracker=new();
    private nint partyTarget;
    private bool loadingParty;
    private string? partyView;
    private long partySoundReady;

    private void RefreshParty()
    {
        var options=settings.Party;
        PartyStatus.Text=options.Enabled?"켬":"끔";
        PartyStatus.SetResourceReference(ForegroundProperty,options.Enabled?"Accent":"Muted");
        if(!party) return;
        PartyEnable.IsChecked=options.Enabled;
        PartyMusic.IsChecked=options.Music;
        PartyMarch.IsChecked=options.March;
        PartySelf.IsChecked=options.IncludeSelf;
        PartyOverlay.IsChecked=options.ShowOverlay;
        loadingParty=true;
        try
        {
            var choices=sounds.Prepend(new AlertSound(PatternAlert.Silent,"무음","")).ToList();
            var id=PartySoundId();
            var item=choices.Find(s=>s.Id.Equals(id,StringComparison.OrdinalIgnoreCase));
            if(item==null) choices.Add(item=new(id,"파일 없음 · "+id,""));
            PartySound.ItemsSource=choices;
            PartySound.SelectedItem=item;
        }
        finally { loadingParty=false; }
        RenderParty();
    }

    private void UpdatePartyTarget(Target? target)
    {
        var options=settings.Party;
        bool connected=target!=null && NativeMethods.IsWindowVisible(target.Handle) && !NativeMethods.IsIconic(target.Handle);
        PartyPick.IsEnabled=connected;
        PartyAuto.Content=options.Area==null?"다시 탐색":"자동 복원";
        PartyAuto.IsEnabled=options.Area!=null || connected;
        PartyPick.Content=options.Area==null?"직접 지정":"영역 변경";
        PartyAreaLabel.Text=options.Area is {} area ? $"직접 지정  ·  {area.Box.Width} × {area.Box.Height} px" : "파티 목록 자동 감지";
        PartyReading.Text=!options.Enabled?"알림 꺼짐":target==null?"마비노기 연결 대기":!connected?"게임 창 복원 대기":
            NativeMethods.GetClientRect(target.Handle,out var bounds) && !options.Fits(bounds.Width,bounds.Height)?"자동 탐색으로 전환":
            partyTracker.Rows.Length==0?"파티 목록 확인 대기":"음악이 곧 만료될 때만 알림";
    }

    private void PartyOptionsChanged(object sender,RoutedEventArgs e)
    {
        var options=settings.Party;
        options.Enabled=PartyEnable.IsChecked==true;
        options.Music=PartyMusic.IsChecked==true;
        options.March=PartyMarch.IsChecked==true;
        options.IncludeSelf=PartySelf.IsChecked==true;
        options.ShowOverlay=PartyOverlay.IsChecked==true;
        if(!options.ShowOverlay) host.Notices.ClearParty();
        if(options.Enabled && host.GameTarget is {} target && string.IsNullOrEmpty(host.DisplayProfile.GamePath))
            host.DisplayProfile.GamePath=target.Path;
        if(sender==PartyEnable) SaveChanges();
        else
        {
            changed();
            if(!Editing && partyTarget!=0 && partyTarget==host.GameTarget?.Handle)
                host.Notices.UpdateParty(host.DisplayProfile,partyTarget,partyTracker.Needs(options));
            RenderParty();
        }
    }

    private void UseAutomaticPartyArea(object sender,RoutedEventArgs e)
    {
        settings.Party.Area=null;
        SaveChanges();
    }

    private void PickPartyArea(object sender,RoutedEventArgs e)
    {
        if(host.GameTarget is not {} target) return;
        var picker=Main.PickEffect(target,"파티원 목록",null,party:true);
        if(picker.SelectedArea is not {} area) return;
        if(!area.Valid || area.Box.Width<280 || area.Box.Height<32)
        {
            PartyFeedback.Text="파티원의 이름과 아이콘이 들어가도록 280 × 32 px 이상으로 선택하세요.";
            return;
        }
        settings.Party.Area=area;
        SaveChanges();
    }

    private string PartySoundId()=>settings.Party.Sound==SoundCatalog.BuffId?
        SoundCatalog.EffectDefault(false,sounds):settings.Party.Sound;

    private void ChoosePartySound(object sender,SelectionChangedEventArgs e)
    {
        if(loadingParty || settings==null || PartySound.SelectedItem is not AlertSound item) return;
        settings.Party.Sound=item.Id;
        changed();
    }

    private void ResetParty()
    {
        partyTarget=0;
        partyTracker.Reset();
        partyView=null;
        partySoundReady=0;
        PartyFeedback.Text="";
        if(party && settings!=null) RenderParty();
    }

    private void ReadParty(BossReading reading,Target target)
    {
        if(partyTarget!=target.Handle)
        {
            ResetParty();
            partyTarget=target.Handle;
        }
        var options=settings.Party;
        var now=reading.SampledAt??Environment.TickCount64;
        var alerts=partyTracker.Observe(reading.Party??[],now);
        if(!Editing) host.Notices.UpdateParty(host.DisplayProfile,target.Handle,partyTracker.Needs(options));
        if(party && IsVisible) RenderParty();
        if(!reading.Foreground || !host.Notices.IsForeground(target.Handle)) return;
        foreach(var group in alerts.Where(a=>options.Watches(a.CatalogId) && (options.IncludeSelf || !a.IsSelf))
            .GroupBy(a=>a.CatalogId))
        {
            string slots=string.Join("·",group.Select(a=>a.Row).Distinct().Order())+"번";
            ShowParty(target.Handle,group.Key,slots,false,now);
        }
    }

    private void TestParty(object sender,RoutedEventArgs e)
    {
        var target=host.GameTarget;
        var hwnd=target!=null && DisplayGeometry.TryClient(target.Handle,out _) && NativeMethods.IsWindowVisible(target.Handle)
            ? target.Handle:new WindowInteropHelper(Main).Handle;
        int id=settings.Party.Music || !settings.Party.March?680:193;
        ShowParty(hwnd,id,"2·4번",true,Environment.TickCount64);
    }

    private void ShowParty(nint hwnd,int id,string slots,bool demo,long now)
    {
        host.Notices.PresentParty(host.DisplayProfile,hwnd,id,slots,demo,now);
        string prefix=demo?"미리보기":DateTime.Now.ToString("HH:mm:ss");
        PartyFeedback.Text=$"{prefix}  ·  {slots}  {PartyScan.Name(id)}  만료 임박";
        if(settings.Volume==0 || settings.Party.Sound==PatternAlert.Silent || (!demo && now<partySoundReady)) return;
        var sound=sounds.Find(s=>s.Id.Equals(PartySoundId(),StringComparison.OrdinalIgnoreCase));
        if(sound==null) { PartyFeedback.Text+="  ·  알람음 파일 없음";return; }
        try
        {
            stopPreview();
            host.PlayParty(sound,demo);
            if(!demo) partySoundReady=now+350;
        }
        catch(Exception ex) {PartyFeedback.Text="알람음 재생 실패 · "+ex.Message;}
    }

    private void RenderParty()
    {
        var options=settings.Party;
        var members=partyTracker.Needs(options);
        bool detected=partyTracker.Rows.Length>0;
        string key=$"{options.Enabled}/{detected}/{options.Music}/{options.March}/{options.IncludeSelf}/"+PartyWindow.Signature(members);
        if(key==partyView) return;
        partyView=key;
        PartyRows.Children.Clear();
        PartyCount.Text=members.Length>0?$"{members.Length}명":"";
        PartyEmpty.Visibility=members.Length==0?Visibility.Visible:Visibility.Collapsed;
        PartyEmpty.Text=!options.Enabled?"파티원 버프를 켜면 음악이 필요한 파티원이 표시됩니다.":
            !options.Music && !options.March?"확인할 음악을 선택하세요.":
            !detected?"게임에서 파티 목록을 펼쳐 주세요.":"현재 표시할 파티원이 없습니다.";
        foreach(var member in members)
        {
            var row=new DockPanel{MinHeight=42};
            row.Children.Add(new TextBlock
            {
                Text=member.Label,Width=68,FontSize=13,VerticalAlignment=VerticalAlignment.Center
            });
            row.Children.Add(PartyWindow.Music(member,Foreground,false));
            PartyRows.Children.Add(row);
        }
    }
}
