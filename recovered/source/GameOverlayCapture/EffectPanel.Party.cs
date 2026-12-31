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
        PartySupport.IsChecked=options.Support;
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
        PartyAuto.Visibility=options.Area==null?Visibility.Collapsed:Visibility.Visible;
        PartyPick.Content=options.Area==null?"영역 지정":"영역 변경";
        PartyAreaLabel.Text=options.Area is {} area ? $"직접 지정  ·  {area.Box.Width} × {area.Box.Height} px" : "좌측 상단 파티 목록 자동 감지";
        PartyReading.Text=!options.Enabled?"알림 꺼짐":target==null?"마비노기 연결 대기":!connected?"게임 창 복원 대기":
            NativeMethods.GetClientRect(target.Handle,out var bounds) && !options.Fits(bounds.Width,bounds.Height)?"파티 목록이 창 밖에 있습니다. 영역을 다시 지정하세요.":
            partyTracker.Rows.Length==0?"파티 목록 확인 대기":"음악 미적용 또는 아이콘이 깜빡일 때 알림";
    }

    private void PartyOptionsChanged(object sender,RoutedEventArgs e)
    {
        var options=settings.Party;
        partyTracker.RecheckMusic(!options.Music && PartyMusic.IsChecked==true,
            !options.March && PartyMarch.IsChecked==true,!options.IncludeSelf && PartySelf.IsChecked==true);
        options.Enabled=PartyEnable.IsChecked==true;
        options.Music=PartyMusic.IsChecked==true;
        options.March=PartyMarch.IsChecked==true;
        options.Support=PartySupport.IsChecked==true;
        options.IncludeSelf=PartySelf.IsChecked==true;
        options.ShowOverlay=PartyOverlay.IsChecked==true;
        if(!options.ShowOverlay) host.Notices.ClearParty();
        if(options.Enabled && host.GameTarget is {} target && string.IsNullOrEmpty(host.DisplayProfile.GamePath))
            host.DisplayProfile.GamePath=target.Path;
        if(sender==PartyEnable) SaveChanges();
        else { changed(); RenderParty(); }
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
        if(!Editing) host.Notices.UpdateParty(host.DisplayProfile,target.Handle,partyTracker.Rows);
        if(party && IsVisible) RenderParty();
        foreach(var group in alerts.Where(a=>options.Watches(a.CatalogId) && (options.IncludeSelf || !a.IsSelf))
            .GroupBy(a=>(a.CatalogId,a.Missing)))
        {
            string slots=string.Join("·",group.Select(a=>a.Row).Distinct().Order())+"번";
            ShowParty(target.Handle,group.Key.CatalogId,slots,group.First().Name,group.Key.Missing,false,now);
        }
    }

    private void TestParty(object sender,RoutedEventArgs e)
    {
        var target=host.GameTarget;
        var hwnd=target!=null && DisplayGeometry.TryClient(target.Handle,out _) && NativeMethods.IsWindowVisible(target.Handle)
            ? target.Handle:new WindowInteropHelper(Main).Handle;
        int id=settings.Party.Music?680:settings.Party.March?193:511;
        ShowParty(hwnd,id,"2·4번",PartyScan.Name(id),false,true,Environment.TickCount64);
    }

    private void ShowParty(nint hwnd,int id,string slots,string name,bool missing,bool demo,long now)
    {
        host.Notices.PresentParty(host.DisplayProfile,hwnd,id,slots,name,missing,demo,now);
        string prefix=demo?"미리보기":DateTime.Now.ToString("HH:mm:ss");
        PartyFeedback.Text=$"{prefix}  ·  {slots}  {name}  {(missing?"미적용":"만료 임박")}";
        if(settings.Volume==0 || settings.Party.Sound==PatternAlert.Silent || (!demo && now<partySoundReady)) return;
        var sound=sounds.Find(s=>s.Id.Equals(PartySoundId(),StringComparison.OrdinalIgnoreCase));
        if(sound==null) { PartyFeedback.Text+="  ·  알람음 파일 없음";return; }
        try
        {
            stopPreview();
            host.PlayParty(sound);
            if(!demo) partySoundReady=now+350;
        }
        catch(Exception ex) {PartyFeedback.Text="알람음 재생 실패 · "+ex.Message;}
    }

    private void RenderParty()
    {
        var options=settings.Party;
        var members=partyTracker.Rows;
        string key=$"{options.Enabled}/{options.IncludeSelf}/"+PartyWindow.Signature(members);
        if(key==partyView) return;
        partyView=key;
        PartyRows.Children.Clear();
        PartyCount.Text=members.Length>0?$"{members.Length}명":"";
        PartyEmpty.Visibility=members.Length==0?Visibility.Visible:Visibility.Collapsed;
        PartyEmpty.Text=options.Enabled?"게임에서 파티 목록을 펼쳐 주세요.":"파티원 버프 알림을 켜면 이곳에 적용 상태가 표시됩니다.";
        foreach(var member in members)
        {
            var row=new Grid {MinHeight=42,Opacity=member.IsSelf && !options.IncludeSelf ? .62 : 1};
            foreach(var size in new[]{new GridLength(68),new GridLength(1.35,GridUnitType.Star),
                new GridLength(1,GridUnitType.Star),new GridLength(1.5,GridUnitType.Star)})
                row.ColumnDefinitions.Add(new(){Width=size});
            void Cell(FrameworkElement element,int column)
            {
                element.VerticalAlignment=VerticalAlignment.Center;
                Grid.SetColumn(element,column);
                row.Children.Add(element);
            }
            TextBlock Label(string text,bool alert=false)
            {
                var label=new TextBlock{Text=text,FontWeight=alert?FontWeights.Bold:FontWeights.Normal,
                    FontSize=13,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
                if(alert)label.SetResourceReference(ForegroundProperty,"AccentText");
                return label;
            }
            void Slot(int column,int? id,int required)
            {
                if(id is not int value)
                {
                    bool missing=member.MissingIds.Contains(required);
                    Cell(Label(missing?"미적용":"확인 중",missing),column);
                    return;
                }
                var cell=new DockPanel{Margin=new(0,0,5,0)};
                cell.Children.Add(PartyIcon(value));
                bool expiring=member.ExpiringIds.Contains(value);
                cell.Children.Add(Label(expiring?"만료 임박":column==1?PartyScan.Name(value):"적용 중",expiring));
                Cell(cell,column);
            }
            Image PartyIcon(int id)=>new(){Source=PartyScan.Icon(id),Width=20,Height=20,Margin=new(0,0,6,0),ToolTip=PartyScan.Name(id)};
            Cell(Label(member.Row+(member.IsSelf?"번 · 나":"번")),0);
            if(member.Life!=PartyLife.Alive)
            {
                row.Opacity=.48;
                for(int col=1;col<4;col++) Cell(Label("—"),col);
                PartyRows.Children.Add(row);
                continue;
            }
            Slot(1,member.MusicId,680);
            Slot(2,member.March?193:null,193);
            var support=new WrapPanel();
            foreach(var id in member.SupportIds)
            {
                var icon=PartyIcon(id);
                support.Children.Add(icon);
                if(member.ExpiringIds.Contains(id)) support.Children.Add(Label("임박  ",true));
            }
            if(member.SupportIds.Length==0) support.Children.Add(Label("—"));
            Cell(support,3);
            PartyRows.Children.Add(row);
        }
    }
}
