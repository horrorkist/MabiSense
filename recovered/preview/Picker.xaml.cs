using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Microsoft.Win32;
using RectI=System.Windows.Int32Rect;

namespace CapturePreview;

public partial class Picker:Window
{
    BitmapSource source=null!;
    RegionDetector? detector;
    RectI? manual, suggestion, hover;
    Point? drag;
    bool applied,typing,invalid;
    RectI? Selected=>applied?suggestion:manual;
    RectI? Display=>Selected??hover;
    bool IsSquare=>Square.IsChecked==true;
    double Scale=>Math.Min(Stage.ActualWidth/source.PixelWidth,Stage.ActualHeight/source.PixelHeight);
    double LeftPad=>(Stage.ActualWidth-source.PixelWidth*Scale)/2;
    double TopPad=>(Stage.ActualHeight-source.PixelHeight*Scale)/2;
    static SolidColorBrush BrushOf(string color)=>new((Color)ColorConverter.ConvertFromString(color));

    public Picker()
    {
        InitializeComponent();
        Icon=Mark.Source=Artwork.Logo(64);
        Sample(this,new());
    }

    void Sample(object sender,RoutedEventArgs e)
    {
        var example=Artwork.Sample();
        LoadImage(example,"예제 화면",new RegionDetector(example));
        Select(new(423,517,94,94));
    }

    void LoadImage(BitmapSource bitmap,string title,RegionDetector? analysis)
    {
        source=bitmap;
        Scene.Source=bitmap;
        detector=analysis;
        Label.Text=$"{title}    ·    {bitmap.PixelWidth} × {bitmap.PixelHeight} px";
        Reset(this,new());
    }

    async void Open(object sender,RoutedEventArgs e)
    {
        var file=new OpenFileDialog{Filter="스크린샷|*.jpg;*.jpeg;*.png;*.bmp"};
        if(file.ShowDialog(this)!=true) return;
        try
        {
            var bitmap=ReadImage(file.FileName);
            LoadImage(bitmap,System.IO.Path.GetFileName(file.FileName),null);
            var result=await Task.Run(()=>new RegionDetector(bitmap));
            if(source!=bitmap) return;
            detector=result;
            if(manual is RectI r) Select(r); else Paint();
        }
        catch(Exception ex) { MessageBox.Show(this,ex.Message,"이미지 열기"); }
    }

    static BitmapSource ReadImage(string path)
    {
        using var input=File.OpenRead(path);
        var decoder=BitmapDecoder.Create(input,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnDemand);
        var frame=decoder.Frames[0];
        if((long)frame.PixelWidth*frame.PixelHeight>16000000 || frame.PixelWidth>10000 || frame.PixelHeight>10000)
            throw new InvalidDataException("이미지를 1,600만 화소 이하, 한 변 10,000px 이하로 줄여주세요.");
        var bitmap=new WriteableBitmap(new FormatConvertedBitmap(frame,PixelFormats.Bgra32,null,0));
        bitmap.Freeze();
        return bitmap;
    }

    void Select(RectI rect)
    {
        manual=rect;
        hover=null;
        applied=invalid=false;
        suggestion=Suggest.IsChecked==true?detector?.Suggest(rect.X+rect.Width/2,rect.Y+rect.Height/2,rect,IsSquare):null;
        if(suggestion==manual) suggestion=null;
        Paint();
    }

    void Changed(object sender,RoutedEventArgs e)
    {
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
        manual=suggestion=hover=null;
        applied=invalid=false;
        drag=null;
        Surface.ReleaseMouseCapture();
        Surface.Focus();
        Paint();
    }

    void Toggle(object sender,RoutedEventArgs e)
    {
        if(invalid||suggestion==null) return;
        applied=!applied;
        Paint();
        Surface.Focus();
    }

    void Finish(object sender,RoutedEventArgs e)
    {
        if(invalid || Selected is not RectI r) return;
        Select(r);
        Status.Text=$"확정됨  ·  X {r.X}   Y {r.Y}   W {r.Width}   H {r.Height}   ·   실제 오버레이는 생성되지 않습니다.";
    }

    void Manual(object sender,TextChangedEventArgs e)
    {
        if(typing||source==null) return;
        typing=true;
        try
        {
            if(IsSquare && (sender==W||sender==H)) (sender==W?H:W).Text=((TextBox)sender).Text;
            if(int.TryParse(X.Text,out int x)&&int.TryParse(Y.Text,out int y)&&int.TryParse(W.Text,out int w)&&int.TryParse(H.Text,out int h)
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
        if(e.Key==Key.Escape) Reset(this,new());
        else if(e.Key==Key.Enter) Finish(this,new());
        else if(Keyboard.FocusedElement is TextBox) return;
        else if(e.Key==Key.Tab && suggestion!=null) Toggle(this,new());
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

    Point Pixel(MouseEventArgs e)
    {
        var p=e.GetPosition(Surface);
        return new(Math.Floor((p.X-LeftPad)/Scale),Math.Floor((p.Y-TopPad)/Scale));
    }
    bool Inside(Point p)=>p.X>=0&&p.Y>=0&&p.X<source.PixelWidth&&p.Y<source.PixelHeight;
    void Start(object sender,MouseButtonEventArgs e)
    {
        var p=Pixel(e);
        if(!Inside(p)) return;
        Surface.Focus();
        drag=p;
        Surface.CaptureMouse();
    }
    void Move(object sender,MouseEventArgs e)
    {
        var p=Pixel(e);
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
            var found=Inside(p)?detector?.Suggest((int)p.X,(int)p.Y,null,IsSquare):null;
            if(hover!=found) {hover=found;Paint();}
        }
    }
    void Leave(object sender,MouseEventArgs e)
    {
        if(drag==null&&hover!=null) {hover=null;Paint();}
    }
    void End(object sender,MouseButtonEventArgs e)
    {
        var p=Pixel(e);
        if(drag is Point a && (a-p).Length<3 && Suggest.IsChecked==true &&
            detector?.Suggest((int)p.X,(int)p.Y,null,IsSquare) is RectI box) Select(box);
        drag=null;
        Surface.ReleaseMouseCapture();
    }
    void Resized(object sender,SizeChangedEventArgs e) { if(source!=null) Paint(); }

    void Outline(RectI r,bool recommended)
    {
        double w=r.Width*Scale,h=r.Height*Scale;
        double x=LeftPad+r.X*Scale,y=TopPad+r.Y*Scale;
        var brush=BrushOf(recommended?"#FFCA72":"#64EBD0");
        void Add(FrameworkElement shape,double left,double top)
        {
            shape.IsHitTestVisible=false;
            Canvas.SetLeft(shape,left);Canvas.SetTop(shape,top);
            Surface.Children.Add(shape);
        }
        var border=new Rectangle { Width=w+4,Height=h+4,Stroke=brush,StrokeThickness=2 };
        if(recommended) border.StrokeDashArray=new DoubleCollection{3,2};
        Add(border,x-2,y-2);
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
        if(!typing)
        {
            typing=true;
            var r=Selected;
            X.Text=r?.X.ToString()??"";Y.Text=r?.Y.ToString()??"";
            W.Text=r?.Width.ToString()??"";H.Text=r?.Height.ToString()??"";
            typing=false;
        }
        Surface.Children.Clear();
        if(Selected is RectI s) Outline(s,false);
        if((manual==null?hover:applied?null:suggestion) is RectI candidate) Outline(candidate,true);
        Crop.Source=Display is RectI c?new CroppedBitmap(source,c):null;
        SizeLabel.Text=Display is RectI b?$"{b.Width} × {b.Height} px":"";
        Confirm.IsEnabled=Selected!=null&&!invalid;
        Compare.IsEnabled=suggestion!=null&&!invalid;
        Compare.Content=applied?"직접 선택으로 복귀   Tab":"추천 적용   Tab";
        Hint.Text=Suggest.IsChecked!=true?"직접 선택 모드입니다.":detector==null?"이미지 경계를 분석하고 있습니다.":
            applied?"추천 영역을 적용했습니다. 다시 누르면 원래 선택으로 돌아갑니다.":
            suggestion is RectI box?$"추천   {box.Width} × {box.Height} px\n점선 안의 영역과 비교해 보세요.":
            hover!=null?"테두리를 찾았습니다. 클릭하면 이 영역이 선택됩니다.":
            manual==null?"아이콘이나 상태 바 위에 마우스를 올려보세요.":"가까운 다른 후보가 없습니다. 직접 선택을 유지합니다.";
        Status.Text=Selected==null?"이미지를 드래그하거나 추천 영역을 클릭하세요.":applied?"추천 영역을 보고 있습니다.":"직접 선택한 영역을 보고 있습니다.";
    }

    [STAThread]
    public static int Main(string[] args)
    {
        var app=new Application();
        if(args.Contains("--icons")) { Artwork.WriteIcons(); return 0; }
        if(!args.Contains("--verify")) return app.Run(new Picker());
        try
        {
            Artwork.WriteIcons();
            var w=new Picker{ShowInTaskbar=false,ShowActivated=false,Opacity=0};
            w.Show();w.UpdateLayout();
            w.Verify();
            w.Close();
            return 0;
        }
        catch(Exception ex) {File.WriteAllText("verify-error.txt",ex.ToString());return 1;}
    }

    void Verify()
    {
        using var report=new StreamWriter("checks.txt");
        void Check(bool ok,string label)
        {
            report.WriteLine((ok?"PASS ":"FAIL ")+label);
            if(!ok) throw new Exception(label);
        }
        for(int i=0;i<6;i++)
        {
            int x=266+84*i;
            var box=detector!.Suggest(x+36,564,null,true);
            Check(box==new RectI(x,528,72,72),$"tile {i} {box}");
        }
        var bar=detector!.Suggest(190,86);
        Check(bar==new RectI(54,74,276,26),$"health bar {bar}");
        Check(detector.Suggest(190,86,null,true)==null,"bar rejected in square mode");
        Check(detector.Suggest(5,5)==null,"no suggestion on sky");
        File.WriteAllBytes("example.png",Artwork.Png(source));
        var loaded=ReadImage("example.png");
        var analysis=Task.Run(()=>new RegionDetector(loaded)).GetAwaiter().GetResult();
        Check(analysis.Suggest(470,564)==new RectI(434,528,72,72),"PNG file and background analysis");
        var adjacent=Artwork.Draw(230,95,d=>
        {
            d.DrawRectangle(Brushes.Black,null,new(0,0,230,95));
            for(int i=0;i<3;i++)
            {
                d.DrawRectangle(Brushes.LightCyan,null,new(16+66*i,15,64,64));
                d.DrawRectangle(Brushes.Navy,null,new(18+66*i,17,60,60));
            }
        });
        var near=new RegionDetector(adjacent);
        Check(near.Suggest(111,45)==new RectI(82,15,64,64),$"separate adjacent icons with two pixel gaps {near.Suggest(111,45)}");
        Check(suggestion==new RectI(434,528,72,72),$"drag recommendation {suggestion}");
        var panel=(FrameworkElement)Content;
        var shot=new RenderTargetBitmap((int)panel.ActualWidth,(int)panel.ActualHeight,96,96,PixelFormats.Pbgra32);
        shot.Render(panel);
        File.WriteAllBytes("picker.png",Artwork.Png(shot));
        Toggle(this,new());
        Check(Selected?.Width==72,"apply suggestion");
        Toggle(this,new());
        Check(Selected?.Width==94,"restore manual");
        X.Text="-1";
        Check(!Confirm.IsEnabled,"reject invalid coordinate");
        using var stream=File.OpenRead("MabiSense.ico");
        var ico=new IconBitmapDecoder(stream,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
        Check(ico.Frames.Select(f=>f.PixelWidth).Order().SequenceEqual(new[]{16,20,24,32,40,48,64,96,128,256}),"MabiSense.ico");
    }
}
