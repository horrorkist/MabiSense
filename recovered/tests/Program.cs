using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using GameOverlayCapture;
using GameOverlayCapture.Models;
using GameOverlayCapture.Native;
using GameOverlayCapture.Services;
using GameOverlayCapture.ViewModels;

static class Program
{
    static readonly string dir = Path.Combine(Environment.CurrentDirectory,"check-"+Guid.NewGuid().ToString("N"));
    static void Check(bool ok,string name)
    {
        if (!ok) throw new Exception(name);
        Console.WriteLine("PASS " + name);
    }
    static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => {}, DispatcherPriority.ApplicationIdle);
    static void Snapshot(Window w,string name)
    {
        w.UpdateLayout();
        Pump();
        var bitmap = new RenderTargetBitmap((int)w.ActualWidth,(int)w.ActualHeight,96,96,PixelFormats.Pbgra32);
        bitmap.Render(w);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(Path.Combine(dir,name+".png"));
        encoder.Save(stream);
    }
    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            var app = new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
            if(args is ["--check-updates",var archive,var mode])
            {
                if((mode=="preview")!=UpdateRelease.Preview) throw new InvalidOperationException("Update channel mismatch");
                UpdateChecks.Run(archive,mode=="trial");
                return 0;
            }
            if(args is ["--instance-probe",var token])
            {
                using var duplicate=SingleInstance.Start("MabiSense.Test."+Guid.Parse(token));
                return duplicate==null ? 0 : 1;
            }
            if(args is ["--instance"])
            {
                Directory.CreateDirectory(dir);
                InstanceChecks();
                return 0;
            }
            if(args is ["--dark-panels"])
            {
                SkillCooldownChecks.Run();
                HaloChecks.Run();
                GlennMessageChecks.Run();
                PetakChecks.Run();
                CustomPatternChecks.Run();
                EffectChecks.ChargeImmunity();
                EffectChecks.DarkPanels();
                return 0;
            }
            if(args is ["--reopen-placement"])
            {
                var probe=new MainWindow(Environment.CurrentDirectory,false)
                    {ShowInTaskbar=false,ShowActivated=false,Opacity=0};
                probe.Show();
                Pump();
                NativeMethods.GetWindowRect(new WindowInteropHelper(probe).Handle,out var r);
                Console.WriteLine(JsonSerializer.Serialize(new RectData(r.Left,r.Top,r.Width,r.Height)));
                probe.Close();
                return 0;
            }
            if(args is ["--placement"])
            {
                Directory.CreateDirectory(dir);
                Console.WriteLine(dir);
                WindowPlacement();
                return 0;
            }
            if(args is ["--display"])
            {
                Directory.CreateDirectory(dir);
                Console.WriteLine(dir);
                DisplayChecks.Run(dir,Snapshot,Pump);
                return 0;
            }
            if(args is ["--release-sounds",var release,..])
            {
                var sounds=new SoundCatalog(Path.Combine(release,"Sounds"),Path.Combine(release,"DBM_Alerts")).Scan();
                var library=sounds.Where(s=>s.Id.StartsWith("library/")).ToDictionary(s=>s.Id,StringComparer.OrdinalIgnoreCase);
                var bundled=SoundCatalog.Bundled.ToDictionary(s=>s.Id,StringComparer.OrdinalIgnoreCase);
                Check(library.Count==144 && bundled.Count==144 && library.Values.Count(s=>s.FilePath!=null)==6,
                    "144 distinct library IDs including six loose overrides");
                Check(library["library/AddOns/DBM-VEM/safenow.ogg"].Resource!=null,"saved safenow ID resolves to bundled audio");
                if(args.Length==3)
                {
                    var hashes=File.ReadLines(args[2]).ToDictionary(line=>"library/"+line[66..],line=>line[..64]);
                    Check(hashes.Count==bundled.Count,"complete source catalog");
                    foreach(var (id,sound) in bundled)
                    {
                        using var input=sound.OpenResource();
                        if(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(input))!=hashes[id])
                            throw new InvalidDataException("Bundled hash mismatch: "+id);
                    }
                }
                foreach(var sound in library.Values)
                {
                    var signal=AlertPreview.Open(sound,out var reader);
                    using(reader)
                    {
                        var buffer=new float[4096];
                        int read;
                        bool audible=false;
                        while((read=signal.Read(buffer,0,buffer.Length))>0)
                            audible|=buffer.Take(read).Any(x=>Math.Abs(x)>.001f);
                        Check(audible,"packaged audio "+sound.Id);
                    }
                }
                return 0;
            }
            if(args is ["--muir-frame",var muirPath])
            {
                BossChecks.MuirFrame(muirPath);
                return 0;
            }
            if(args is ["--winter-frame",var winterPath])
            {
                BossChecks.WinterFrame(winterPath);
                return 0;
            }
            if(args is ["--party-frame",var partyPath])
            {
                PartyChecks.Reference(partyPath);
                return 0;
            }
            if(args is ["--effect-frame",var path])
            {
                EffectChecks.Logic();
                EffectChecks.Reference(path);
                PartyChecks.Reference(path);
                return 0;
            }
            if(args is ["--effects"])
            {
                Directory.CreateDirectory(dir);
                Console.WriteLine(dir);
                BulkSoundChecks.Run();
                PartyChecks.Run();
                EffectChecks.Logic();
                EffectChecks.Live(dir,StartTarget,Snapshot,Pump);
                return 0;
            }
            if (args is ["--ocr"])
            {
                Directory.CreateDirectory(dir);
                Console.WriteLine(dir);
                BossChecks.Run();
                BossChecks.Live(dir,StartTarget,Snapshot,Pump);
                return 0;
            }
            if (args.Length>0)
            {
                RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
                var w = new Window { Title=args[0], Width=320, Height=240, Left=480, Top=180,
                    Topmost=true, ShowActivated=false, ShowInTaskbar=false, Background=Brushes.CadetBlue };
                w.Show();
                if(args[0].StartsWith("HUD"))
                {
                    var image=new BitmapImage(new Uri(Path.GetFullPath("../preview/example.png")));
                    var dpi=VisualTreeHelper.GetDpi(w);
                    NativeMethods.GetClientRect(new WindowInteropHelper(w).Handle,out var client);
                    w.Width+=(image.PixelWidth-client.Width)/dpi.DpiScaleX;
                    w.Height+=(image.PixelHeight-client.Height)/dpi.DpiScaleY;
                    w.Content=new Image { Source=image, Stretch=Stretch.Fill };
                    w.UpdateLayout();
                }
                if(args[0].StartsWith("Capture"))
                {
                    NativeMethods.GetClientRect(new WindowInteropHelper(w).Handle,out var bounds);
                    var pixels = new int[bounds.Width*bounds.Height];
                    for(int y=0;y<bounds.Height;y++)
                    for(int x=0;x<bounds.Width;x++)
                    {
                        bool tile=x>=128 && x<200 && y>=96 && y<168;
                        bool inner=x>=130 && x<198 && y>=98 && y<166;
                        pixels[y*bounds.Width+x]=x>=32 && x<68 && y>=32 && y<68 ? 0x5F9EA0 :
                            inner ? 0x174255 : tile ? 0xF0FFFF : 0x223248;
                    }
                    w.Content=new Image { Source=BitmapSource.Create(bounds.Width,bounds.Height,96,96,PixelFormats.Bgr32,null,pixels,bounds.Width*4),Stretch=Stretch.Fill };
                    w.UpdateLayout();
                }
                // Start the parent capture only after WPF has painted the test pattern.
                w.Dispatcher.InvokeAsync(async () => {
                    await System.Threading.Tasks.Task.Delay(450);
                    Console.WriteLine(new WindowInteropHelper(w).Handle);
                    Console.Out.Flush();
                }, DispatcherPriority.ApplicationIdle);
                var timeout = new DispatcherTimer { Interval=TimeSpan.FromSeconds(30) };
                timeout.Tick += (_,_)=>app.Shutdown();
                timeout.Start();
                if(args[0].StartsWith("BossFixture")) BossChecks.Fixture(w,app);
                else System.Threading.Tasks.Task.Run(Console.ReadLine).ContinueWith(_=>app.Dispatcher.InvokeAsync(app.Shutdown));
                return app.Run();
            }
            Directory.CreateDirectory(dir);
            Console.WriteLine(dir);
            var a = new Target(10,11,"Same","Class","path","process");
            Check(TargetWindowService.Match(new Layer { TargetWindowTitle="Same",GamePath="path" },[a,a with {Handle=20}])==null,"ambiguous targets stay disconnected");
            Check(TargetWindowService.SelectGame("",[a,a],null)==a &&
                TargetWindowService.SelectGame("",[a,a with {Handle=20}],null)==null &&
                TargetWindowService.SelectGame("path",[],[a,a with {Handle=20}])==null &&
                TargetWindowService.SelectGame("path",[a with {Path="other"}],[a])==a,"unique overlay or linked game only");
            var mabi=new Target(31,32,"마비노기","Mabinogi","","Client");
            var other=mabi with {Handle=33,Pid=34,Path=@"C:\Game\Client.exe"};
            Check(TargetWindowService.SelectGame("old-path",[],[a,mabi])==mabi &&
                TargetWindowService.SelectGame("old-path",[],[mabi,other])==null,
                "stale profile path falls back only to an unambiguous client");
            Check(TargetWindowService.SelectGame("",[a,mabi],null)==mabi &&
                TargetWindowService.SelectGame("",[a,mabi,other],null)==null,
                "ignore auxiliary capture windows without guessing between two clients");
            Check(TargetWindowService.SelectGame("",[],[a,mabi])==mabi &&
                TargetWindowService.SelectGame("",[],[a with {Title="마비노기"},a with {ProcessName="Client"}])==null &&
                TargetWindowService.SelectGame("",[],[mabi,other])==null &&
                TargetWindowService.SelectGame("",[mabi],[mabi,other])==mabi &&
                TargetWindowService.SelectGame(other.Path,[],[mabi,other])==other,
                "auto-select unique Mabinogi client, preserve overlay and linked client priority");
            Storage();
            InstanceChecks();
            WindowPlacement();
            LayerNameChecks.Run();
            DisplayChecks.Run(dir,Snapshot,Pump);
            ReorderChecks.Run();
            AlertChecks.Run(dir, Snapshot, Pump);
            BulkSoundChecks.Run();
            PartyChecks.Run();
            EffectChecks.Logic();
            EffectChecks.Live(dir,StartTarget,Snapshot,Pump);
            BossChecks.Run();
            BossChecks.Live(dir,StartTarget,Snapshot,Pump);
            Screen();
            ConnectionTest();
            Console.WriteLine("ALL CHECKS PASSED");
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }
    internal static void PickArea(Button button)
    {
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var menu=button.ContextMenu;
        Check(button.Content as string=="⋯" && menu?.IsOpen==true && menu.Items.Count==1,"manual selection is behind area options");
        ((MenuItem)menu!.Items[0]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Pump();
    }

    static void Storage()
    {
        var svc = new ProfileService(dir,1.5);
        var legacy = Path.Combine(dir,"profiles.json");
        const string old = """[{"Id":"x","Label":"기존","WindowRect":{"X":20,"Y":40,"Width":100,"Height":80},"SnapToGrid":true}]""";
        File.WriteAllText(legacy,old);
        var single = svc.ReadProfile(legacy);
        Check(single.Layers[0].WindowRect == new RectData(30,60,150,120),"v0.5 legacy DIP conversion");
        const string grouped = """
        {"StandaloneOverlays":[],"Groups":[
          {"Name":"버프","Columns":2,"CellSize":64,"Gap":5,"Members":[
           {"Id":"a","Label":"가","TargetWindowTitle":"test"},
           {"Id":"b","Label":"나","TargetWindowTitle":"test"}],
           "Cooldowns":[{"Id":"c"}],"ItemOrder":["b","c","a"]},
          {"Name":"timer","Members":[],"Cooldowns":[{"Id":"c2"}]}]}
        """;
        File.WriteAllText(legacy,grouped);
        var library=svc.Load();
        var oldSettings=JsonSerializer.Deserialize<Library>("""{"WheelLines":5}""")!;
        Check(!JsonSerializer.Serialize(oldSettings).Contains("WheelLines"),"legacy wheel settings are ignored");
        var roaming=Path.Combine(dir,"roaming");
        var previous=Path.Combine(roaming,"GameOverlayCapture");
        Directory.CreateDirectory(Path.Combine(previous,"Sounds","extra"));
        File.Copy(svc.FileName,Path.Combine(previous,"library-v2.json"));
        File.WriteAllText(Path.Combine(previous,"Sounds","extra","a.wav"),"sample");
        File.WriteAllText(Path.Combine(previous,"main-window.json"),"placement");
        var current=ProfileService.UserDirectory(roaming);
        Check(current==Path.Combine(roaming,"MabiSense") &&
            new ProfileService(current,1).Load().Current.Layers.Single().Members.Count==2 &&
            File.ReadAllText(Path.Combine(current,"Sounds","extra","a.wav"))=="sample" &&
            File.ReadAllText(Path.Combine(current,"main-window.json"))=="placement","profile, window placement and sounds migrate together");
        File.WriteAllText(Path.Combine(current,"main-window.json"),"new");
        Check(File.ReadAllText(Path.Combine(ProfileService.UserDirectory(roaming),"main-window.json"))=="new" &&
            File.ReadAllText(Path.Combine(previous,"main-window.json"))=="placement","migration keeps original and never replaces new settings");
        var existing=Path.Combine(dir,"existing");
        var target=Path.Combine(existing,"MabiSense");
        Directory.CreateDirectory(target);
        Directory.CreateDirectory(Path.Combine(existing,"GameOverlayCapture"));
        File.WriteAllText(Path.Combine(existing,"GameOverlayCapture","library-v2.json"),"old");
        File.WriteAllText(Path.Combine(target,"library-v2.json"),"new");
        Check(File.ReadAllText(Path.Combine(ProfileService.UserDirectory(existing),"library-v2.json"))=="new","existing MabiSense profile wins");
        Check(library.Current.Layers.Single().Members.Select(x=>x.Id).SequenceEqual(new[]{"b","a"}),"ordered group migration");
        Check(File.ReadAllText(legacy)==grouped && Directory.GetFiles(dir,"*.original-*").Length==1,"original preserved and copied");
        string json=File.ReadAllText(svc.FileName);
        Check(!json.Contains("Cooldown") && !json.Contains("Grid") && !json.Contains("ItemOrder"),"obsolete data removed");
        library.Profiles.Add(single);
        library.Selected=1; library.AutoSave=true; library.HideInactive=false;
        svc.Save(library);
        File.WriteAllText(svc.FileName,File.ReadAllText(svc.FileName).Insert(1,"\"AutoSwitch\":true,"));
        var loaded=svc.Load();
        Check(loaded.Current.Layers.Single().WindowRect.Width==150 && loaded.AutoSave && !loaded.HideInactive,"profile/settings round trip");
        svc.Save(loaded);
        Check(!File.ReadAllText(svc.FileName).Contains("AutoSwitch"),"remove obsolete game switching preference");
        File.WriteAllText(svc.FileName,"broken");
        Check(svc.Load().Profiles.Count==2 && Directory.GetFiles(dir,"*.damaged-*").Length==1,"backup recovery");
        var export=Path.Combine(dir,"export.json");
        ProfileService.Export(single,export);
        Check(svc.ReadProfile(export).Layers.Single().Label=="기존","export / import");
        var clipped=CoordinateService.FromSelection(new Rect(10,10,100,100),1.5,new(0,0,30,40),true);
        Check(clipped==new RectData(15,15,15,15),"square clipping with scaling");
    }
    static void InstanceChecks()
    {
        var id=Guid.NewGuid();
        string name="MabiSense.Test."+id;
        using(var instance=SingleInstance.Start(name)!)
        {
            var window=new MainWindow(Path.Combine(dir,"instance"),false)
                {ShowInTaskbar=false,ShowActivated=false,Opacity=0};
            int requests=0;
            instance.Requested+=()=>{requests++;window.OpenExisting();};
            void Launch(int expected)
            {
                using var duplicate=Process.Start(new ProcessStartInfo(Environment.ProcessPath!,"--instance-probe "+id)
                    {UseShellExecute=false,CreateNoWindow=true})!;
                var clock=Stopwatch.StartNew();
                while((!duplicate.HasExited || requests<expected) && clock.ElapsedMilliseconds<8000)
                {
                    Pump();
                    System.Threading.Thread.Sleep(15);
                }
                Check(duplicate.HasExited && duplicate.ExitCode==0 && requests==expected &&
                    window.IsVisible && window.WindowState==WindowState.Normal,"activate existing instance "+expected);
            }
            Launch(1);
            var handle=new WindowInteropHelper(window).Handle;
            window.Hide();
            Launch(2);
            window.WindowState=WindowState.Minimized;
            window.Hide();
            Pump();
            Launch(3);
            Launch(4);
            Check(new WindowInteropHelper(window).Handle==handle,"activation reuses original HWND");
            window.Close();
        }
        using var again=SingleInstance.Start(name);
        Check(again!=null,"normal launch after owner exits");
    }

    static void WindowPlacement()
    {
        var path=Path.Combine(dir,"placement");
        var state=Path.Combine(path,"main-window.json");
        MainWindow Open()
        {
            var window=new MainWindow(path,false) { ShowInTaskbar=false,ShowActivated=false,Opacity=0 };
            window.Show();
            Pump();
            return window;
        }
        static RectData Bounds(Window w)
        {
            NativeMethods.GetWindowRect(new WindowInteropHelper(w).Handle,out var r);
            return new(r.Left,r.Top,r.Width,r.Height);
        }
        var first=Open();
        first.Width=962; first.Height=624;
        first.Left=SystemParameters.WorkArea.Left+16; first.Top=SystemParameters.WorkArea.Top+24;
        Pump();
        var timer=Stopwatch.StartNew();
        while(!File.Exists(state) && timer.ElapsedMilliseconds<2000)
        {
            Pump();
            System.Threading.Thread.Sleep(20);
        }
        Check(File.Exists(state) && !File.Exists(new ProfileService(path,1).FileName),
            "resize is saved independently of manual profile saving");
        first.Width=978;first.Height=630;first.Left+=12;first.Top+=8;
        Pump();
        var original=Bounds(first);
        first.Close();
        var second=Open();
        Check(Bounds(second)==original,"close flushes latest normal position and size");
        second.WindowState=WindowState.Maximized;
        Pump();
        second.Close();
        var third=Open();
        Check(third.WindowState==WindowState.Maximized,"restore maximized state");
        third.WindowState=WindowState.Normal;
        Pump();
        Check(Bounds(third)==original,"maximizing preserves normal restore bounds");
        third.WindowState=WindowState.Minimized;
        Pump();
        third.Close();
        var fourth=Open();
        Check(fourth.WindowState==WindowState.Normal && Bounds(fourth)==original,"never reopen minimized or at tray coordinates");
        fourth.Left+=17;fourth.Top+=12;
        Pump();
        var beforeHide=Bounds(fourth);
        void ToTray(object? sender,System.ComponentModel.CancelEventArgs args) {args.Cancel=true;fourth.Hide();}
        fourth.Closing+=ToTray;
        fourth.Close();
        var trayRestore=Open();
        Check(!fourth.IsVisible && Bounds(trayRestore)==beforeHide,"close to tray flushes position even when closing is cancelled");
        trayRestore.Close();
        fourth.Closing-=ToTray;
        fourth.Close();
        foreach(var screen in System.Windows.Forms.Screen.AllScreens)
        {
            var area=screen.WorkingArea;
            var initial=Open();
            var hwnd=new WindowInteropHelper(initial).Handle;
            CoordinateService.Place(hwnd,new(area.Left+24,area.Top+26,area.Width/2,area.Height/2));
            Pump();
            double dpi=CoordinateService.Scale(hwnd);
            int width=Math.Min(area.Width-48,CoordinateService.Pixels(1154,dpi));
            int height=Math.Min(area.Height-52,CoordinateService.Pixels(748,dpi));
            if(width<initial.MinWidth*dpi || height<initial.MinHeight*dpi) { initial.Close(); continue; }
            CoordinateService.Place(hwnd,new(area.Left+24,area.Top+26,width,height));
            Pump();
            var resized=Bounds(initial);
            initial.Close();
            using var json=JsonDocument.Parse(File.ReadAllText(state));
            var stored=json.RootElement;
            Check(stored.GetProperty("Scale").GetDouble()==dpi && stored.GetProperty("Width").GetInt32()==resized.Width &&
                stored.GetProperty("Height").GetInt32()==resized.Height,"persist final pixel size and DPI on "+screen.DeviceName);
            // Start with a fresh WPF dispatcher and the process's initial monitor DPI.
            var start=new ProcessStartInfo(Environment.ProcessPath!,"--reopen-placement")
                {WorkingDirectory=path,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true};
            using var probe=Process.Start(start)!;
            Check(probe.WaitForExit(12000) && probe.ExitCode==0 &&
                JsonSerializer.Deserialize<RectData>(probe.StandardOutput.ReadToEnd())==resized,
                "new process restores saved bounds on "+screen.DeviceName);
            for(int attempt=1;attempt<=2;attempt++)
            {
                var reopened=Open();
                Check(Bounds(reopened)==resized,$"restore on {screen.DeviceName} at {dpi:P0}, restart {attempt}");
                if(attempt==2)
                {
                    reopened.WindowState=WindowState.Maximized;
                    Pump();
                }
                reopened.Close();
            }
            var maximized=Open();
            Check(maximized.WindowState==WindowState.Maximized,"restore maximized on "+screen.DeviceName);
            maximized.WindowState=WindowState.Normal;
            Pump();
            Check(Bounds(maximized)==resized,"preserve normal bounds on "+screen.DeviceName);
            maximized.Close();
        }
        File.WriteAllText(state,"""{"X":-90000,"Y":-90000,"Width":960,"Height":624,"Scale":1.0,"Maximized":false}""");
        var moved=Open();
        var visible=Bounds(moved);
        Check(System.Windows.Forms.Screen.AllScreens.Any(s=>s.WorkingArea.Contains(visible.X+20,visible.Y+20)),
            "missing monitor restores title bar inside available desktop");
        moved.Close();
        File.WriteAllText(state,"invalid");
        var fallback=Open();
        Check(fallback.IsVisible && fallback.WindowState==WindowState.Normal,"invalid window settings fall back safely");
        fallback.Close();
    }

    static void Screen()
    {
        nint foreground=0;
        var main=new MainWindow(dir,false,()=>foreground) { ShowActivated=false,ShowInTaskbar=false,Left=-3000,Top=0,WindowStartupLocation=WindowStartupLocation.Manual };
        main.Show();
        Pump();
        T Field<T>(string name) where T:FrameworkElement => (T)main.FindName(name);
        void Click(string name) { Field<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(); }
        var profiles=Field<ComboBox>("Profiles");
        var rows=Field<ListBox>("Rows");
        profiles.SelectedIndex=0;
        Click("NewGroupButton");
        Check(rows.Items.Count==4,"unified rows and add group");
        rows.SelectedIndex=0;
        rows.UnselectAll(); rows.SelectedIndex=0;
        Field<TextBox>("ItemName").Text="레이드 버프";
        Click("EditButton");
        Check(((LayerRow)rows.Items[0]).Name=="레이드 버프","editor applies group rename");
        Click("UnlockButton");
        Check(rows.Items.Cast<LayerRow>().All(x=>!x.Root.Locked),"bulk unlock includes groups");
        Click("LockButton");
        Check(rows.Items.Cast<LayerRow>().All(x=>x.Root.Locked),"bulk lock includes groups");
        Snapshot(main,"workspace");
        ReorderChecks.Preview(main,Snapshot);
        Click("Manage");
        var palette=main.PaletteChoices;
        Check(palette.Items.Count==14 && palette.SelectedIndex==5 &&
            ReferenceEquals(InterfacePalette.Find("missing"),palette.SelectedItem),"14 interface colors and beige fallback");
        Check(string.Join(" ",InterfacePalette.All.Select(p=>p.Name))=="하늘유리 전자제품 인형핑크 투명회색 불꽃개발 아이보리 딸기우유 네온그린 네온핑크 라임오렌지 샌드핑크 도시남자 머스타드 라데카블루","game palette order");
        Check(main.Storage.IsVisible && main.Storage.ToolTip is string info && info.Contains("library-v2.json"),
            "backup help contains profile location");
        Snapshot(main,"settings");
        static double Contrast(Color a,Color b)
        {
            double l1=InterfacePalette.Luminance(a), l2=InterfacePalette.Luminance(b);
            return (Math.Max(l1,l2)+.05)/(Math.Min(l1,l2)+.05);
        }
        Color Resource(string key)=>((SolidColorBrush)main.FindResource(key)).Color;
        foreach(var choice in InterfacePalette.All)
        {
            palette.SelectedItem=choice;
            Pump();
            Check(main.PaletteName.Text==choice.Name && ((SolidColorBrush)main.PaletteName.Foreground).Color==Resource("Accent") &&
                Resource("Accent")== (Color)ColorConverter.ConvertFromString(choice.Accent) &&
                Contrast(Colors.White,Resource("Accent"))>=4.5 &&
                Contrast(Resource("AccentText"),Resource("Selection"))>=4.5 &&
                Contrast(Resource("Ink"),Resource("Glow"))>=4.5 &&
                Contrast(Resource("Glow"),Resource("PanelDark"))>=4.5,"live theme and contrast "+choice.Name);
        }
        palette.SelectedIndex=8;
        palette.SelectedIndex=-1;
        Check(palette.SelectedIndex==8,"keep an active theme on deselect");
        Snapshot(main,"settings-neon-pink");
        Check(main.FindName("WheelLines")==null && main.FindName("ReplayTutorial")==null,"settings omit wheel speed and replay");
        Click("DuplicateProfile");
        Check(profiles.Items.Count==3 && rows.Items.Count==4,"duplicate profile");
        Click("CreateProfile");
        var fresh=(GameProfile)profiles.SelectedItem;
        Check(profiles.Items.Count==4 && rows.Items.Count==1 && fresh.Layers.Single() is
            {Label:"메인",IsGroup:true,Members.Count:0,Layout.Place.Self:Pin.Center,Columns:10,CellSize:50,Gap:0} &&
            fresh.Display?.Items.Count==3,"create and switch to seeded profile");
        Check(fresh.Alerts.Dungeons.All(d=>d.Enabled) && fresh.Alerts.Buffs.Active && fresh.Alerts.Debuffs.Active &&
            fresh.Alerts.TuairimEnabled,"new profile button enables all alert categories");
        Click("AlertTab");
        Snapshot(main,"fresh-combat");
        Check(main.Alerts.Boss.FindName("HealthCoach")==null && main.Alerts.Boss.ResetHp.IsVisible,
            "automatic health without mandatory setup");
        Click("EffectTab");
        main.Effects.BuffPage.IsSelected=true;
        Snapshot(main,"fresh-buffs");
        Check(main.Effects.FindName("EffectCoach")==null,"buffs automatic navigation");
        Check(main.Effects.AreaText.Text=="버프 목록 자동 감지","buff discovery label");
        main.Effects.DebuffPage.IsSelected=true;
        Snapshot(main,"fresh-debuffs");
        Check(main.Effects.FindName("EffectCoach")==null,"debuffs automatic navigation");
        Check(main.Effects.AreaText.Text=="체력바 위 자동 감지" && fresh.Alerts.Debuffs.Rules.Count(r=>r.Alert.Enabled)==10,
            "debuff discovery label and optional rules off");
        main.Effects.BoostPage.IsSelected=true;
        Snapshot(main,"fresh-tuairim");
        Check(main.Effects.FindName("BoostCoach")==null,"tuairim automatic navigation");
        Check(main.Effects.BoostRegion.Text=="투아림 자동 감지" && main.Alerts.Boss.AutoEnabled,"ready to sample without manual areas");
        Click("OverlayTab");
        Snapshot(main,"empty");
        Check(main.OverlayCoach.IsVisible,"empty profile shows first overlay coach");
        Check(main.LayoutCoach.Next.IsVisible && main.LayoutCoach.Message.Text.Contains("오버레이 그룹") &&
            main.LayoutCoach.Pulse.HasAnimatedProperties,"header layout coach on fresh profile");
        var overlayHint=main.OverlayCoach;
        Check(overlayHint.Message.Text.Contains("스킬 아이콘") && overlayHint.Message.Text.Contains("자동") &&
            overlayHint.Bubble.Background==main.FindResource("Accent"),"theme-colored skill hover guidance");
        Check(overlayHint.Pulse.HasAnimatedProperties,"visible overlay coach starts pulse");
        double low=1,high=0;
        var timer=Stopwatch.StartNew();
        while(timer.ElapsedMilliseconds<1800 && high-low<.24)
        {
            Pump();
            low=Math.Min(low,overlayHint.Pulse.Opacity);
            high=Math.Max(high,overlayHint.Pulse.Opacity);
            System.Threading.Thread.Sleep(20);
        }
        Check(high-low>=.24,"visible coach pulse varies over time");
        overlayHint.ReduceMotion=true;
        Check(!overlayHint.Pulse.HasAnimatedProperties && overlayHint.IsVisible,"reduced motion keeps coach readable and still");
        overlayHint.ReduceMotion=false;
        main.Width=940; main.Height=610;
        Snapshot(main,"compact-onboarding");
        Check(overlayHint.Next.TranslatePoint(new Point(0,overlayHint.Next.ActualHeight),main).Y<main.ActualHeight-38,
            "next stays inside compact window without scrolling");
        overlayHint.Next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        main.LayoutCoach.Next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
        Check(main.Workspace.IsVisible && !main.LayoutCoach.IsVisible && fresh.Alerts.Health==null,"hints close without navigating to alarms");
        Check(!overlayHint.Pulse.HasAnimatedProperties,"dismissed coach releases animation clock");
        profiles.SelectedIndex=0;
        Check(!main.OverlayCoach.IsVisible,"configured profile hides overlay coach");
        rows.SelectedIndex=0;
        Snapshot(main,"compact");
        profiles.SelectedIndex=3;
        Check(!main.OverlayCoach.IsVisible,"overlay coach stays dismissed on profile return");
        Click("Manage");
        Check(palette.ActualWidth>=14*26 && palette.IsVisible,"all swatches fit compact settings");
        Check(fresh.Alerts.Dungeons.All(d=>d.Enabled) && fresh.Alerts.Buffs.Enabled && fresh.Alerts.Debuffs.Enabled &&
            main.Effects.BoostEnable.IsChecked==true,"new profile keeps alarm switches enabled");
        Field<TextBox>("ProfileName").Text="기본 전투";
        Click("RenameProfile");
        Check(profiles.SelectedItem?.ToString()=="기본 전투","rename profile");
        string name="Capture"+Guid.NewGuid().ToString("N");
        using var process=StartTarget(name);
        try
        {
            Check(main.FindName("Switch")==null && main.FindName("Games")==null,"game switching controls removed");
            Click("Manage");
            Click("RefreshWindows");
            var target=Field<ComboBox>("Targets").Items.Cast<Target>().Single(x=>x.Title==name);
            main.Targets.SelectedItem=target;
            int current=profiles.SelectedIndex;
            profiles.SelectedIndex=0;
            var games=main.Targets.Items.Cast<Target>().Where(TargetWindowService.IsMabinogi).ToArray();
            Check(games.Length==1 ? Equals(main.Targets.SelectedItem,games[0]) && main.Alerts.Boss.GameTarget==games[0]
                : main.Targets.SelectedItem==null,"profile switch reselects the current client immediately");
            profiles.SelectedIndex=current;
            main.Targets.SelectedItem=main.Targets.Items.Cast<Target>().Single(x=>x.Handle==target.Handle);
            Click("AlertTab");
            Check(main.Alerts.Boss.GameTarget?.Handle==target.Handle,"reuse selected overlay window");
            Click("OverlayTab");
            foreground=target.Handle;
            main.HideInactive.IsChecked=true;
            main.HideInactive.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(Field<CheckBox>("Square").IsChecked==true,"square capture is enabled by default");
            void WithPicker(Action<RegionPickerWindow> action)
            {
                Exception? failure=null;
                main.Dispatcher.InvokeAsync(async () =>
                {
                    var dialog=Application.Current.Windows.OfType<RegionPickerWindow>().Single();
                    try
                    {
                        Check(dialog.WindowState==WindowState.Maximized,"region selection starts maximized");
                        Check(dialog.Square.IsChecked==true,"picker inherits default square capture");
                        var deadline=DateTime.UtcNow.AddSeconds(6);
                        while(!dialog.Ready && DateTime.UtcNow<deadline) await System.Threading.Tasks.Task.Delay(40);
                        if(!dialog.Ready)
                            throw new Exception(((TextBlock)dialog.FindName("Status")).Text+" / "+((TextBlock)dialog.FindName("Hint")).Text);
                        action(dialog);
                    }
                    catch(Exception ex) { failure=ex; }
                    finally { if(dialog.IsVisible) dialog.Close(); }
                },DispatcherPriority.ApplicationIdle);
                Click("PickButton");
                if(failure!=null) throw failure;
            }
            WithPicker(picker=>
            {
                TextBox Box(string id)=>(TextBox)picker.FindName(id);
                Box("XTextBox").Text="20";
                Box("YTextBox").Text="20";
                Box("WidthTextBox").Text="64";
                var key=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(picker),0,Key.Enter)
                    { RoutedEvent=Keyboard.PreviewKeyDownEvent };
                picker.RaiseEvent(key);
                if (picker.IsVisible) picker.Close();
            });
            Check(rows.Items.Count==2 && ((LayerRow)rows.Items[1]).Item.SourceRect==new RectData(20,20,64,64),"capture picker manual input and confirm");
            var first=((LayerRow)rows.Items[1]).Item;
            var window=Application.Current.Windows.OfType<OverlayWindow>().Single(w=>w.Layer==first);
            var position=first.WindowRect;
            Check(DisplayGeometry.TryClient(target.Handle,out var client) && window.IsVisible &&
                NativeMethods.GetWindowRect(new WindowInteropHelper(window).Handle,out var frame) &&
                frame.Left==position.X && frame.Top==position.Y &&
                (Math.Abs(position.X-client.X-20)>=64 || Math.Abs(position.Y-client.Y-20)>=64) && IsFixtureColor(first),
                "first thumbnail visible away from source before any grouping");
            Check(CoordinateService.NewOverlay(first.SourceRect,client,[position])!=position,"avoid stacking repeated captures");
            var full=CoordinateService.NewOverlay(new(0,0,client.Width,client.Height),client,[]);
            Check(full.Width<client.Width && full.Height<client.Height,"full-window preview remains distinguishable");
            var edge=CoordinateService.NewOverlay(new(client.Width-64,client.Height-64,64,64),client,[]);
            Check(edge.X>=client.X && edge.Y>=client.Y && edge.X+64<=client.X+client.Width && edge.Y+64<=client.Y+client.Height &&
                (edge.X+128<=client.X+client.Width || edge.Y+128<=client.Y+client.Height),"edge preview inside client and away from crop");
            Check(main.GroupCoach.Next.IsVisible && main.GroupCoach.Message.Text.Contains("드래그") &&
                !main.OverlayCoach.IsVisible,"first capture explains drag and drop");
            Snapshot(main,"first-group");
            main.GroupCoach.Next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump();
            Check(!main.GroupCoach.IsVisible && main.Workspace.IsVisible,"group tip closes in place");
            Click("OverlayTab");
            var end=DateTime.UtcNow.AddMilliseconds(950);
            while (DateTime.UtcNow<end) { Pump(); System.Threading.Thread.Sleep(30); }
            var saved=new ProfileService(dir,1).Load();
            Check(saved.ThemeColor=="#842559" && main.PaletteChoices.SelectedIndex==8,"theme persists across profiles");
            Check(saved.Current.Name=="기본 전투" && saved.Current.Layers.Count==2,"debounced auto save");
            WithPicker(picker=>
            {
                TextBox Box(string name)=>(TextBox)picker.FindName(name);
                Box("XTextBox").Text="117";
                Box("YTextBox").Text="85";
                Box("WidthTextBox").Text="94";
                if (!picker.Compare.IsEnabled) Snapshot(picker,"no-recommendation");
                Check(((Button)picker.FindName("Compare")).IsEnabled,"recommendation from real window frame");
                Snapshot(picker,"picker");
                void Keypress(Key value) => picker.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(picker),0,value)
                    {RoutedEvent=Keyboard.PreviewKeyDownEvent});
                Keypress(Key.Tab);
                Check(Box("WidthTextBox").Text=="72" && Box("XTextBox").Text=="128" && Box("YTextBox").Text=="96","DPI client crop and Tab");
                Keypress(Key.Tab);
                Check(Box("WidthTextBox").Text=="94","restore manual selection");
                Keypress(Key.Tab);
                Keypress(Key.Right);
                Check(Box("XTextBox").Text=="129","one pixel nudge");
                Keypress(Key.Left);
                Keypress(Key.Enter);
            });
            Check(rows.Items.Count==3 && ((LayerRow)rows.Items[2]).Item.SourceRect==new RectData(128,96,72,72),"suggestion creates real overlay");
            Check(!main.GroupCoach.IsVisible,"later captures do not repeat group tip");
            Check(((LayerRow)rows.Items[2]).Name=="오버레이 2","capture with repeated name is numbered");
            WithPicker(picker=>picker.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(picker),0,Key.Escape)
                {RoutedEvent=Keyboard.PreviewKeyDownEvent}));
            Check(rows.Items.Count==3,"escape cancels creation");
            using(var hud=StartTarget("HUD-"+Guid.NewGuid().ToString("N")))
            {
                try
                {
                    Field<ComboBox>("Targets").SelectedIndex=-1;
                    Click("AlertTab");
                    Check(main.Alerts.Boss.GameTarget?.Handle==target.Handle,"connected overlays disambiguate two game windows");
                    Click("OverlayTab");
                    Click("RefreshWindows");
                    var targets=Field<ComboBox>("Targets");
                    targets.SelectedItem=targets.Items.Cast<Target>().Single(x=>x.Pid==hud.Id);
                    WithPicker(picker=>
                    {
                        Check(!Application.Current.Windows.OfType<OverlayWindow>().Any(w=>w.IsVisible),"existing overlays hidden during selection");
                        TextBox Box(string name)=>(TextBox)picker.FindName(name);
                        Box("XTextBox").Text="423";
                        Box("YTextBox").Text="517";
                        Box("WidthTextBox").Text="94";
                        Snapshot(picker,"hud");
                        ((Button)picker.FindName("Compare")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Check(Box("XTextBox").Text=="434" && Box("WidthTextBox").Text=="72","HUD fixture recommendation");
                        ((Button)picker.FindName("RefreshButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        var deadline=DateTime.UtcNow.AddSeconds(5);
                        while(!picker.Ready && DateTime.UtcNow<deadline) { Pump(); System.Threading.Thread.Sleep(15); }
                        Check(picker.Ready && Box("XTextBox").Text=="" && !((Button)picker.FindName("Confirm")).IsEnabled,"refresh target clears stale crop");
                        picker.Close();
                    });
                    Check(Application.Current.Windows.OfType<OverlayWindow>().Count(w=>w.IsVisible)==2,"restore overlays after picker close");
                }
                finally { hud.StandardInput.Close(); hud.WaitForExit(5000); }
            }
            ((GameProfile)profiles.SelectedItem!).GamePath=target.Path;
            profiles.SelectedIndex=0;
            profiles.SelectedIndex=3;
            Check((main.Targets.SelectedItem as Target)?.Handle==target.Handle &&
                main.Alerts.Boss.GameTarget?.Handle==target.Handle,"profile restores the same window for overlays and alerts");
            profiles.SelectedIndex=0;
            foreground=new WindowInteropHelper(main).Handle;
            void WaitForPoll()
            {
                var until=DateTime.UtcNow.AddMilliseconds(600);
                while (DateTime.UtcNow<until) { Pump(); System.Threading.Thread.Sleep(25); }
            }
            WaitForPoll();
            foreground=target.Handle;
            WaitForPoll();
            Check(profiles.SelectedIndex==0,"game focus preserves manually selected profile");
        }
        finally { process.StandardInput.Close(); process.WaitForExit(5000); }
        main.Close();
        var restored=new MainWindow(dir,false);
        Check(restored.PaletteChoices.SelectedIndex==8,"restore palette on next launch");
        restored.Close();
    }
    static Process StartTarget(string name)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!,name)
        { UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardInput=true };
        var p=Process.Start(start)!;
        if (p.StandardOutput.ReadLine()==null) throw new Exception("fixture failed");
        return p;
    }
    [DllImport("user32.dll")] static extern nint GetDC(nint handle);
    [DllImport("user32.dll")] static extern int ReleaseDC(nint handle,nint dc);
    [DllImport("gdi32.dll")] static extern uint GetPixel(nint dc,int x,int y);
    static bool IsFixtureColor(Layer layer)
    {
        for(int i=0;i<8;i++)
        {
            Pump();
            System.Threading.Thread.Sleep(55);
            var dc=GetDC(0);
            uint sample=GetPixel(dc,layer.WindowRect.X+28,layer.WindowRect.Y+28);
            ReleaseDC(0,dc);
            if (Math.Abs((sample&255)-95d)<5 && Math.Abs(((sample>>8)&255)-158d)<5 && Math.Abs((sample>>16)-160d)<5) return true;
        }
        return false;
    }
    static void ConnectionTest()
    {
        string name="Fixture"+Guid.NewGuid().ToString("N");
        var first=new Layer { TargetWindowTitle=name,Label="One" };
        var second=new Layer { TargetWindowTitle=name,Label="Two", WindowRect=new(300,150,120,120) };
        var group=new Layer { IsGroup=true,Columns=2,Gap=8,CellSize=64 };
        var lib=new Library { HideInactive=false };
        lib.Current.Layers.AddRange([first,second,group]);
        using var m=new OverlayManager(lib);
        Check(m.Status(first)=="연결 대기","wait before target launch");
        using var p=StartTarget(name);
        try
        {
            m.Targets.Refresh(); Pump();
            Console.WriteLine(m.Status(first));
            Check(m.Status(first)=="연결됨" && first.Pid==p.Id,"connect and DWM register/update");
            NativeMethods.GetWindowRect(first.Handle,out var fixture);
            Console.WriteLine($"Fixture bounds {fixture.Left} {fixture.Top} {fixture.Width} {fixture.Height}");
            Check(IsFixtureColor(new Layer {WindowRect=new(fixture.Left+22,fixture.Top+50,120,120)}),"fixture ready");
            Check(IsFixtureColor(first),"live thumbnail shows fixture color");
            var overlay=Application.Current.Windows.OfType<OverlayWindow>().Single(w=>w.Layer==first);
            nint hwnd=new WindowInteropHelper(overlay).Handle;
            Check(NativeMethods.GetClientRect(hwnd,out var rc) && rc.Width==120,"physical size");
            Check((NativeMethods.GetWindowLongPtr(hwnd,-20)&32)!=0,"locked click-through");
            first.Locked=false; m.Sync();
            Check((NativeMethods.GetWindowLongPtr(hwnd,-20)&32)==0,"edit hit testing");
            second.SourceRect=new(0,0,90,120);
            try { m.Move([first,second],group); } catch(InvalidOperationException) {}
            Check(group.Members.Count==0 && m.WindowCount==3,"atomic invalid group rejection");
            second.SourceRect=new(0,0,120,120);
            m.Move([first,second],group);
            Check(m.WindowCount==1 && m.Status(group)=="연결됨","group render");
            Check(group.WindowRect==new RectData(64,100,136,64),"adding members keeps the original group center");
            Check(IsFixtureColor(group),"live group shows fixture color");
            group.CellSize=71; group.Gap=13; group.Columns=1; m.Sync();
            Check(group.WindowRect==new RectData(96,54,71,155),"odd tiles and new row preserve center to half a pixel");
            group.CellSize=64; group.Gap=8; group.Columns=2; m.Sync();
            Check(group.WindowRect==new RectData(64,100,136,64),"restoring grid size has no rounding drift");
            m.Move([second],group,first);
            Check(group.Members.First()==second,"group reorder");
            m.Remove([group]);
            Check(first.WindowRect.X-second.WindowRect.X==72 && m.WindowCount==2,"ungroup preserves cell positions");
            first.Hidden=true; m.Sync();
            Check(m.Status(first)=="숨김","hide");
            first.Hidden=false;
        }
        finally { p.StandardInput.Close(); p.WaitForExit(5000); }
        m.Targets.Refresh();
        Check(m.Status(first)=="연결 대기","disconnect");
        using var next=StartTarget(name);
        try
        {
            m.Targets.Refresh();
            Check(m.Status(first)=="연결됨" && first.Pid==next.Id,"reconnect after restart");
        }
        finally { next.StandardInput.Close(); next.WaitForExit(5000); }
    }
}
