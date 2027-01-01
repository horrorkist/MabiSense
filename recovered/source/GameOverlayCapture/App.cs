using System;
using System.Linq;
using System.Windows;
using System.Windows.Threading;

namespace GameOverlayCapture;

public partial class App : Application
{
    private Services.SingleInstance? instance;

    protected override void OnExit(ExitEventArgs e)
    {
        instance?.Dispose();
        base.OnExit(e);
    }

	protected override void OnStartup(StartupEventArgs e)
	{
		base.OnStartup(e);
        if(e.Args.FirstOrDefault()=="--install-update")
        {
            Shutdown(Services.UpdateInstaller.Run(e.Args));
            return;
        }
		// Exercise bundled XAML, icon resources and native dependencies without reading user profiles.
        if (e.Args.Contains("--check-ui"))
        {
            try
            {
                var test = new MainWindow(System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N")), false)
                    { ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
                test.Show();
                test.AlertTab.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                test.UpdateLayout();
                if (!test.Alerts.IsVisible || test.Alerts.Dungeons.Items.Count != 3 || test.Alerts.Sounds.Items.Count < 3)
                    throw new InvalidOperationException("Alarm controls failed to load.");
                var library=test.Alerts.Sounds.Items.OfType<Services.AlertSound>().Where(s=>s.Id.StartsWith("library/")).ToArray();
                if(Services.SoundCatalog.Bundled.Count!=144 || library.Length<144)
                    throw new InvalidOperationException("Incomplete audio library.");
                var safe=library.Single(s=>s.Id=="library/AddOns/DBM-VEM/safenow.ogg");
                var voice=Services.AlertPreview.Open(safe,out var audio);
                using(audio)
                    if(voice.Read(new float[4096],0,4096)==0) throw new InvalidOperationException("Missing voice.");
                var tone = (Services.AlertSound)test.Alerts.Sounds.Items[0];
                var signal = Services.AlertPreview.Open(tone, out var reader);
                using (reader)
                    if (signal.Read(new float[128],0,128) == 0) throw new InvalidOperationException("Empty alert tone.");
                if (!test.Alerts.Boss.IsVisible || test.Alerts.Boss.Rules.Items.Count==0 || Services.BossPresets.Stages.Length!=8)
                    throw new InvalidOperationException("Missing boss patterns.");
                test.Alerts.SoundLibrary.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                if (!test.Alerts.Sounds.IsVisible || test.Alerts.Boss.IsVisible)
                    throw new InvalidOperationException("Missing sound library.");
                test.EffectTab.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                test.UpdateLayout();
                if (!test.Effects.IsVisible || test.Alerts.IsVisible || !test.Effects.BuffPage.IsSelected)
                    throw new InvalidOperationException("Missing effects tab.");
                if(!Services.EffectCatalog.All.Any(e=>e.Id==1164 && e.Boss) || !Services.EffectCatalog.All.Any(e=>e.Id==59 && !e.Boss))
                    throw new InvalidOperationException("Missing status icons.");
                var warning=new BossNotice();
                warning.Close();
                using var icon = GetResourceStream(new Uri("assets/MabiSense.ico",UriKind.Relative)).Stream;
                using var trayIcon = new System.Drawing.Icon(icon, System.Windows.Forms.SystemInformation.SmallIconSize);
                var dialog = new RegionPickerWindow(new Services.Target(0,0,"UI", "", "", ""),false);
                if (test.Title != "MabiSense" || !dialog.Title.StartsWith("MabiSense", StringComparison.Ordinal)
                    || test.Icon == null || dialog.Icon == null || dialog.Mark.Source == null || trayIcon.Handle == IntPtr.Zero)
                    throw new InvalidOperationException("MabiSense UI resources failed to load.");
                dialog.Close();
                _ = global::Windows.Graphics.Capture.GraphicsCaptureSession.IsSupported();
                test.Close();
                Shutdown(0);
            }
            catch { Shutdown(1); }
            return;
        }
        base.DispatcherUnhandledException += delegate(object _, DispatcherUnhandledExceptionEventArgs args)
		{
			MessageBox.Show($"처리되지 않은 오류가 발생했습니다:\n\n{args.Exception}", "MabiSense - 오류", MessageBoxButton.OK, MessageBoxImage.Hand);
			args.Handled = true;
		};
		AppDomain.CurrentDomain.UnhandledException += delegate(object _, UnhandledExceptionEventArgs args)
		{
			MessageBox.Show($"치명적 오류로 프로그램이 종료됩니다:\n\n{args.ExceptionObject}", "MabiSense - 치명적 오류", MessageBoxButton.OK, MessageBoxImage.Hand);
		};
        instance=Services.SingleInstance.Start();
        if(instance==null) { Shutdown(0); return; }
        MainWindow? mainWindow=null;
        bool requested=false;
        instance.Requested+=()=>
        {
            if(mainWindow==null) requested=true;
            else mainWindow.OpenExisting();
        };
        try { mainWindow=new MainWindow(); }
        catch(Exception error) when(error is System.IO.IOException or UnauthorizedAccessException)
        {
            MessageBox.Show("설정 파일을 열 수 없습니다. 폴더 접근 권한과 여유 공간을 확인해 주세요.\n"+error.Message,
                "MabiSense",MessageBoxButton.OK,MessageBoxImage.Error);
            Shutdown(1);
            return;
        }
        MainWindow=mainWindow;
        if(requested) mainWindow.OpenExisting();
		else if (Enumerable.Contains(e.Args, "--minimized"))
		{
			mainWindow.ShowInTaskbar = false;
		}
		else
		{
			mainWindow.Show();
		}
        new Services.UpdateService(mainWindow).Attach(e.Args);
	}
}
