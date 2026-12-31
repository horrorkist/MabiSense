using System;
using System.Threading;
using GameOverlayCapture.Native;
using GameOverlayCapture.Services;
using GameOverlayCapture.Models;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

using RectI=System.Windows.Int32Rect;

namespace GameOverlayCapture;

public partial class RegionPickerWindow : Window
{
    BitmapSource? source;
    RegionDetector? detector;
    RectI? manual, suggestion, hover;
    Point? drag;
    bool applied,typing,invalid;
    RectI? Selected=>applied?suggestion:manual??AutoPreview;
    RectI? Display=>Selected??hover;
    bool IsSquare=>Square.IsChecked==true;
    double Scale=>source==null?1:Math.Min(Stage.ActualWidth/source.PixelWidth,Stage.ActualHeight/source.PixelHeight);
    double LeftPad=>(Stage.ActualWidth-source!.PixelWidth*Scale)/2;
    double TopPad=>(Stage.ActualHeight-source!.PixelHeight*Scale)/2;
    static SolidColorBrush BrushOf(string color)=>new((Color)ColorConverter.ConvertFromString(color));

    private readonly Target target;
    private CancellationTokenSource? capture;
    private bool analysisFailed;
    public RectData? Result { get; private set; }
    public bool Ready => source != null && (effectArea || (finder==null ? detector != null : scanned));

    public RegionPickerWindow(Target target,bool lockSquare)
    {
        InitializeComponent();
        PreviewMouseDown += PointerScroll.KeepPosition;
        this.target=target;
        Square.IsChecked=lockSquare;
        Width=Math.Min(Width,SystemParameters.WorkArea.Width);
        Height=Math.Min(Height,SystemParameters.WorkArea.Height);
        Label.Text=target.Title;
        Loaded+=Refresh;
        Closed+=(_,_)=>{ capture?.Cancel(); refine?.Cancel(); };
    }

    private bool effectArea;
    private EffectArea? iconBand;
    private int fullWidth,fullHeight;
    internal EffectArea? SelectedArea=>Result is {} box ? new(box,fullWidth,fullHeight) : null;
    internal BitmapSource? SelectedIcon=>source!=null && Result is {} box ?
        new CroppedBitmap(source,new RectI(box.X,box.Y,box.Width,box.Height)) : null;

    private bool gaugeArea;
    private bool partyArea;
    internal void ConfigureEffect(string title,EffectArea? area,bool gauge=false,bool party=false)
    {
        gaugeArea=gauge;
        partyArea=party;
        iconBand=area;
        effectArea=area==null;
        if(area!=null) RenderOptions.SetBitmapScalingMode(Scene,BitmapScalingMode.NearestNeighbor);
        PickerHeading.Text=title+(area==null?" 영역 지정":" 직접 캡처");
        Shortcuts.ToolTip="드래그로 영역 선택  ·  F5로 화면 갱신\nEnter로 확정  ·  Esc로 취소";
        Suggest.IsChecked=effectArea;
        Square.Visibility=Visibility.Collapsed;
        if(effectArea) Suggest.Content="목록 테두리 자동 맞춤";
        if(gauge || party)
        {
            Suggest.IsChecked=false;
            Suggest.Visibility=Visibility.Collapsed;
        }
        Confirm.Content=area==null?"영역 사용":"아이콘 사용";
    }

    private void Cancel(object sender,RoutedEventArgs e) => Close();

    private async void Refresh(object sender,RoutedEventArgs e)
    {
        if (!RefreshButton.IsEnabled) return;
        capture?.Cancel();
        using var request = new CancellationTokenSource();
        capture=request;
        var token=request.Token;
        analysisFailed=false;
        RefreshButton.IsEnabled=false;
        source=null;
        detector=null;
        candidates=[];
        scanned=false;
        Scene.Source=null;
        Loading.Visibility=Visibility.Visible;
        Loading.Text="대상 창을 불러오는 중입니다…";
        Reset(sender,e);
        try
        {
            var bitmap=await Task.Run(()=>WindowSnapshot.CaptureAsync(target,token),token);
            if(token.IsCancellationRequested) return;
            fullWidth=bitmap.PixelWidth;
            fullHeight=bitmap.PixelHeight;
            if(iconBand is {} band)
            {
                if(!band.Valid || band.Width!=fullWidth || band.Height!=fullHeight)
                    throw new InvalidOperationException("게임 창 크기와 감지 영역을 확인하세요.");
                var r=band.Box;
                bitmap=new CroppedBitmap(bitmap,new RectI(r.X,r.Y,r.Width,r.Height));
                bitmap.Freeze();
            }
            source=bitmap;
            Scene.Source=bitmap;
            Loading.Visibility=Visibility.Collapsed;
            Label.Text=$"{target.Title}   ·   {bitmap.PixelWidth} × {bitmap.PixelHeight} px";
            RefreshButton.IsEnabled=true;
            Paint();
            if(finder!=null)
            {
                await ScanBossAsync(bitmap,token);
                return;
            }
            if(effectArea) return;
            if ((long)bitmap.PixelWidth*bitmap.PixelHeight>20000000)
            {
                analysisFailed=true;
                Paint();
                return;
            }
            var result=await Task.Run(()=>new RegionDetector(bitmap,token),token);
            if(token.IsCancellationRequested) return;
            detector=result;
            if(!invalid)
            {
                if(manual is RectI r) Select(r);
                else
                {
                    if(Surface.IsMouseOver && Suggest.IsChecked==true)
                    {
                        var p=ToPixel(Mouse.GetPosition(Surface));
                        if(Inside(p)) hover=detector.Suggest((int)p.X,(int)p.Y,null,IsSquare);
                    }
                    Paint();
                }
            }
        }
        catch(Exception ex) when (!token.IsCancellationRequested)
        {
            if(source==null)
            {
                Loading.Text="대상 창을 불러오지 못했습니다.\n창을 복원하고 F5를 누르세요.";
                Hint.Text="화면을 갱신하거나 취소하고 대상 창을 다시 선택하세요.";
                Status.Text=ex.Message;
            }
            else
            {
                analysisFailed=true;
                scanned=true;
                if(!invalid) Paint();
            }
        }
        catch(Exception) when(token.IsCancellationRequested) {}
        finally
        {
            if(capture==request)
            {
                RefreshButton.IsEnabled=true;
                capture=null;
            }
        }
    }

    void Select(RectI rect)
    {
        refine?.Cancel();
        manual=rect;
        hover=null;
        applied=invalid=false;
        suggestion=Suggest.IsChecked==true?SuggestAt(rect.X+rect.Width/2,rect.Y+rect.Height/2,rect):null;
        if(suggestion==manual) suggestion=null;
        Paint();
    }

    void Changed(object sender,RoutedEventArgs e)
    {
        if(source==null) return;
        if(finder!=null && manual is RectI original)
        {
            Select(original);
            if(Suggest.IsChecked==true) RefineBoss(original);
            Surface.Focus();
            return;
        }
        if(Selected is RectI r)
        {
            if(IsSquare) r.Width=r.Height=Math.Min(r.Width,r.Height);
            Select(r);
        }
        else Reset(this,new());
        Surface.Focus();
    }

    void Reset(object sender,RoutedEventArgs e)
    {
        refine?.Cancel();
        manual=suggestion=hover=null;
        if(finder!=null && Suggest.IsChecked==true && candidates.Length!=0) hover=candidates[0].Box;
        applied=invalid=false;
        drag=null;
        Surface.ReleaseMouseCapture();
        Surface.Focus();
        Paint();
    }

    void Toggle(object sender,RoutedEventArgs e)
    {
        if(Refining) return;
        if(AutoPreview is RectI preview)
        {
            int index=Array.FindIndex(candidates,c=>c.Box==preview);
            if(index>=0) hover=candidates[(index+1)%candidates.Length].Box;
            Paint();
            Surface.Focus();
            return;
        }
        if(invalid||suggestion==null) return;
        applied=!applied;
        Paint();
        Surface.Focus();
    }

    void Finish(object sender,RoutedEventArgs e)
    {
        if(invalid || Refining || source==null || Selected is not RectI r) return;
        if(!NativeMethods.GetClientRect(target.Handle,out var client) ||
           client.Width!=fullWidth || client.Height!=fullHeight ||
           NativeMethods.IsIconic(target.Handle) || NativeMethods.GetWindowThreadProcessId(target.Handle,out uint pid)==0 || pid!=target.Pid)
        {
            Status.Text="대상 창이 변경됐습니다. F5로 화면을 갱신하고 다시 선택하세요.";
            return;
        }
        if(iconBand!=null && (r.Width is <8 or >80 || r.Height is <8 or >80))
        { Status.Text="아이콘 하나만 선택하세요. 한 변은 8~80px입니다."; return; }
        Result=new(r.X,r.Y,r.Width,r.Height);
        DialogResult=true;
    }

    void Manual(object sender,TextChangedEventArgs e)
    {
        if(typing||source==null) return;
        typing=true;
        try
        {
            if(IsSquare && (sender==WidthTextBox||sender==HeightTextBox)) (sender==WidthTextBox?HeightTextBox:WidthTextBox).Text=((TextBox)sender).Text;
            if(int.TryParse(XTextBox.Text,out int x)&&int.TryParse(YTextBox.Text,out int y)&&int.TryParse(WidthTextBox.Text,out int w)&&int.TryParse(HeightTextBox.Text,out int h)
               && x>=0&&y>=0&&w>0&&h>0&&x<=source.PixelWidth-w&&y<=source.PixelHeight-h&&(!IsSquare||w==h))
                Select(new(x,y,w,h));
            else
            {
                invalid=true;
                Confirm.IsEnabled=Compare.IsEnabled=false;
                Status.Text="이미지 안의 유효한 위치와 크기를 입력하세요.";
            }
        }
        finally {typing=false;}
    }

    void Keys(object sender,KeyEventArgs e)
    {
        if(e.Key==Key.Escape) Cancel(this,new());
        else if(e.Key==Key.F5) Refresh(this,new());
        else if(source==null) return;
        else if(e.Key==Key.Enter) Finish(this,new());
        else if(Keyboard.FocusedElement is TextBox) return;
        else if(e.Key==Key.Tab && (suggestion!=null || AutoPreview!=null)) Toggle(this,new());
        else if(Selected is RectI r && e.Key is Key.Up or Key.Down or Key.Left or Key.Right)
        {
            int step=Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)?10:1;
            int dx=e.Key==Key.Left?-step:e.Key==Key.Right?step:0;
            int dy=e.Key==Key.Up?-step:e.Key==Key.Down?step:0;
            r.X=Math.Clamp(r.X+dx,0,source.PixelWidth-r.Width);
            r.Y=Math.Clamp(r.Y+dy,0,source.PixelHeight-r.Height);
            Select(r);
        }
        else return;
        e.Handled=true;
    }

    Point ToPixel(Point p)
    {
        return new(Math.Floor((p.X-LeftPad)/Scale),Math.Floor((p.Y-TopPad)/Scale));
    }
    bool Inside(Point p)=>source!=null&&p.X>=0&&p.Y>=0&&p.X<source.PixelWidth&&p.Y<source.PixelHeight;
    void Start(object sender,MouseButtonEventArgs e)
    {
        if(source==null || Scale<=0) return;
        var p=ToPixel(e.GetPosition(Surface));
        if(!Inside(p)) return;
        Surface.Focus();
        drag=p;
        Surface.CaptureMouse();
    }
    void Move(object sender,MouseEventArgs e)
    {
        if(source==null || Scale<=0) return;
        var p=ToPixel(e.GetPosition(Surface));
        if(drag is Point a)
        {
            int dx=(int)(Math.Clamp(p.X,0,source.PixelWidth)-a.X);
            int dy=(int)(Math.Clamp(p.Y,0,source.PixelHeight)-a.Y);
            if(IsSquare)
            {
                int n=Math.Min(Math.Abs(dx),Math.Abs(dy));
                dx=Math.Sign(dx)*n; dy=Math.Sign(dy)*n;
            }
            if(Math.Abs(dx)>=3&&Math.Abs(dy)>=3) Select(new((int)a.X+Math.Min(0,dx),(int)a.Y+Math.Min(0,dy),Math.Abs(dx),Math.Abs(dy)));
        }
        else if(manual==null&&Suggest.IsChecked==true&&!invalid)
        {
            var found=Inside(p)?SuggestAt((int)p.X,(int)p.Y,null):null;
            if(finder!=null && found==null) return;
            if(hover!=found) {hover=found;Paint();}
        }
    }
    void Leave(object sender,MouseEventArgs e)
    {
        if(finder==null && drag==null&&hover!=null) {hover=null;Paint();}
    }
    void End(object sender,MouseButtonEventArgs e)
    {
        if(source==null || Scale<=0) return;
        var p=ToPixel(e.GetPosition(Surface));
        if(drag is Point a && (a-p).Length<3 && Inside(p) && Suggest.IsChecked==true &&
            SuggestAt((int)p.X,(int)p.Y,null) is RectI box) Select(box);
        else if(effectArea && drag!=null && manual is RectI region && Suggest.IsChecked==true)
        {
            var snapped=EffectRegion.Refine(source,region);
            if(snapped!=null && region!=snapped)
            {
                suggestion=snapped;
                applied=true;
                Paint();
            }
        }
        else if(drag!=null && manual is RectI drawn && finder!=null && Suggest.IsChecked==true)
            RefineBoss(drawn);
        drag=null;
        Surface.ReleaseMouseCapture();
    }
    void Resized(object sender,SizeChangedEventArgs e) { if(source!=null&&!invalid) Paint(); }

    void Outline(RectI r,bool recommended,bool secondary=false)
    {
        double w=r.Width*Scale,h=r.Height*Scale;
        double x=LeftPad+r.X*Scale,y=TopPad+r.Y*Scale;
        var brush=recommended ? BrushOf("#FFCA72") : TryFindResource("Glow") as SolidColorBrush ?? BrushOf("#64EBD0");
        void Add(FrameworkElement shape,double left,double top)
        {
            shape.IsHitTestVisible=false;
            Canvas.SetLeft(shape,left);Canvas.SetTop(shape,top);
            Surface.Children.Add(shape);
        }
        var border=new Rectangle { Width=w+4,Height=h+4,Stroke=brush,StrokeThickness=2 };
        if(recommended) border.StrokeDashArray=new DoubleCollection{3,2};
        if(secondary) border.Opacity=.52;
        Add(border,x-2,y-2);
        if(!secondary && recommended && (AutoPreview==r || SelectedName==r))
        {
            int index=Array.FindIndex(candidates,c=>c.Box==r);
            string caption=SelectedName==r ? "이름" : SelectedName!=null ? "체력" : $"추천 {index+1}";
            Add(new Border{Background=brush,CornerRadius=new(4),Padding=new(7,2,7,2),
                Child=new TextBlock{Text=caption,FontWeight=FontWeights.Bold,Foreground=BrushOf("#102737")}},
                Math.Clamp(x-2,0,Math.Max(0,Stage.ActualWidth-66)),y>31?y-28:y+h+5);
        }
        if(recommended) return;
        foreach(double px in new[]{x-1,x+w+1})
            foreach(double py in new[]{y-1,y+h+1})
                Add(new Rectangle { Width=7,Height=7,RadiusX=1,RadiusY=1,Fill=brush },px-3.5,py-3.5);
        Add(new Border{ Background=brush,CornerRadius=new(4),Padding=new(7,3,7,3),
            Child=new TextBlock{Text=$"{r.Width} × {r.Height}",FontSize=12,FontWeight=FontWeights.Bold,Foreground=BrushOf("#102737")}},
            Math.Clamp(x-2,0,Math.Max(0,Stage.ActualWidth-106)),y>34?y-32:y+6);
    }
    void Paint()
    {
        if(!typing&&!invalid)
        {
            typing=true;
            var r=Selected;
            XTextBox.Text=r?.X.ToString()??"";YTextBox.Text=r?.Y.ToString()??"";
            WidthTextBox.Text=r?.Width.ToString()??"";HeightTextBox.Text=r?.Height.ToString()??"";
            typing=false;
        }
        XTextBox.IsEnabled=YTextBox.IsEnabled=WidthTextBox.IsEnabled=HeightTextBox.IsEnabled=source!=null;
        Square.IsEnabled=Suggest.IsEnabled=ResetButton.IsEnabled=source!=null;
        Surface.Children.Clear();
        if(finder!=null && Suggest.IsChecked==true && manual==null && !invalid)
            foreach(var other in candidates)
                if(other.Box!=hover) Outline(other.Box,true,true);
        if(Selected is RectI s && AutoPreview==null) Outline(s,false);
        if((manual==null?hover:applied?null:suggestion) is RectI candidate) Outline(candidate,true);
        Crop.Source=source!=null && Display is RectI c?new CroppedBitmap(source,c):null;
        SizeLabel.Text=Display is RectI b?$"{b.Width} × {b.Height} px":"";
        Confirm.IsEnabled=Selected!=null&&!invalid;
        Compare.IsEnabled=suggestion!=null&&!invalid;
        Compare.Content=applied?"직접 선택으로 복귀   Tab":"추천 적용   Tab";
        if(finder!=null) { PaintBoss(); return; }
        if(partyArea)
        {
            Status.Text="파티 제목부터 마지막 파티원의 이름과 오른쪽 버프 아이콘까지 선택하세요.";
            Hint.Text="파티원이 늘어날 공간을 포함해 가로 280px 이상으로 지정하세요.";
            return;
        }
        if(gaugeArea)
        {
            Status.Text="투아림 게이지의 숫자 세 자리와 %가 들어가도록 선택하세요.";
            Hint.Text="권장 크기 80 × 32 px  ·  최소 40 × 13 px";
            return;
        }
        if(effectArea)
        {
            Status.Text="반투명 목록의 모서리를 따라 전체 영역을 드래그하세요.";
            Hint.Text=suggestion!=null ? (applied?"테두리 맞춤 적용":"직접 선택") :
                "목록 위치가 바뀌면 영역을 다시 지정하세요.";
            return;
        }
        if(iconBand!=null) Status.Text="아이콘 하나만 드래그하세요. 옆의 이름과 남은 시간은 제외합니다.";
        Hint.Text=analysisFailed?"추천을 사용할 수 없습니다. 직접 드래그하세요.":Suggest.IsChecked!=true?"직접 선택 모드입니다.":detector==null?"이미지 경계를 분석하고 있습니다.":
            applied?"추천 영역 적용됨":
            suggestion is RectI box?$"추천   {box.Width} × {box.Height} px":
            hover!=null?"클릭하여 추천 영역 선택":
            manual==null?"아이콘이나 상태 바 위에 마우스를 올려보세요.":"다른 추천 영역 없음";
        if(iconBand==null) Status.Text=source==null?"선택한 창의 화면을 가져오는 중입니다.":Selected==null?"이미지를 드래그하거나 추천 영역을 클릭하세요.":applied?"추천 영역":"직접 선택";
    }

}
