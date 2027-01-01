using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using static GameOverlayCapture.Services.UpdateInstaller;

namespace GameOverlayCapture.Services;

internal sealed class UpdateService(MainWindow window)
{
    private readonly CancellationTokenSource stop=new();
    private bool busy;
    private string? pending;

    internal void Attach(string[] args)
    {
        window.Closed+=(_,_)=> { stop.Cancel(); if(pending!=null) Cleanup(pending); };
        window.UpdateCheckRequested+=()=>Check(true);
        if(UpdateRelease.Preview && args is not ["--update-failed",..])
        {
            var timer=new System.Windows.Threading.DispatcherTimer { Interval=TimeSpan.FromMinutes(1) };
            timer.Tick+=(_,_)=> { if(window.AutoUpdateEnabled && !stop.IsCancellationRequested) Check(false); };
            window.Closed+=(_,_)=>timer.Stop();
            timer.Start();
        }
        if(args.Length==4 && args[0] is "--updated" or "--update-failed" &&
           Guid.TryParseExact(args[1],"N",out var guid) && int.TryParse(args[2],out int pid))
        {
            string id=guid.ToString("N");
            if(EventWaitHandle.TryOpenExisting(Signal(id,"started"),out var started))
            {
                using(started) started.Set();
                window.SetUpdateStatus(args[0]=="--updated" ? "업데이트를 완료했어요." : "업데이트 실패 · 이전 버전으로 돌아왔어요.",false);
                _=RemoveHelper(pid,id);
                return;
            }
        }
        if(window.AutoUpdateEnabled) Check(false);
    }

    private static async Task RemoveHelper(int pid,string id)
    {
        string stage=Path.Combine(AppContext.BaseDirectory,Prefix+id);
        try
        {
            using var process=Process.GetProcessById(pid);
            if(!string.Equals(process.MainModule?.FileName,Path.Combine(stage,Exe),StringComparison.OrdinalIgnoreCase)) return;
            await process.WaitForExitAsync();
        }
        catch(ArgumentException) {}
        catch { return; }
        Cleanup(stage);
    }

    // Consent is scoped to a single download. Both the preflight and final
    // handoff must honor it, while still protecting unsaved edits.
    internal sealed class RestartGate(MainWindow main,bool manual)
    {
        private bool approved=manual;
        private void Approve()
        {
            approved=true;
            main.SetUpdateStatus("마비센스 재시작 준비 중…",true);
        }

        internal bool Ready(bool gameRunning)
        {
            if(gameRunning && !approved)
            {
                main.SetUpdateStatus("다운로드 완료 · 게임을 켜 둔 채 마비센스만 재시작할 수 있어요.",true,Approve);
                return false;
            }
            if(main.PrepareForUpdate()) return true;
            main.SetUpdateStatus("편집을 마치고 저장하면 업데이트할게요.",true);
            return false;
        }
    }

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("SingleFile","IL3000",
        Justification="An empty assembly location is the intentional guard against updating unpackaged development builds.")]
    private async void Check(bool manual)
    {
        if(busy) return;
        if(UpdateRelease.CurrentBuild is not {} build || typeof(App).Assembly.Location.Length!=0 ||
            !string.Equals(Path.GetFileName(Environment.ProcessPath),Exe,StringComparison.OrdinalIgnoreCase))
        {
            if(manual) window.SetUpdateStatus("배포용 실행 파일에서 업데이트할 수 있어요.",false);
            return;
        }
        busy=true;
        string result="업데이트 확인 실패 · 나중에 다시 시도하세요.";
        string id=Guid.NewGuid().ToString("N");
        string stage=Path.Combine(AppContext.BaseDirectory,Prefix+id);
        bool handedOff=false;
        var token=stop.Token;
        bool Cancelled()=>token.IsCancellationRequested || (!manual && !window.AutoUpdateEnabled);
        try
        {
            window.SetUpdateStatus("최신 버전 확인 중…",true);
            using var client=new HttpClient {MaxResponseContentBufferSize=8192,Timeout=TimeSpan.FromSeconds(12)};
            client.DefaultRequestHeaders.UserAgent.ParseAdd("MabiSense/"+UpdateRelease.CurrentVersion);
            byte[] bytes=await client.GetByteArrayAsync(UpdateRelease.Feed,token);
            var release=UpdateRelease.Parse(bytes);
            if(!release.NewerThan(UpdateRelease.CurrentVersion,build))
            {
                result="최신 버전이에요.";
                return;
            }
            result="업데이트를 취소했어요.";
            if(Cancelled()) return;
            if(manual && MessageBox.Show(window,$"v{release.Version} (빌드 {release.Build})로 업데이트하고 마비센스만 재시작할까요?\n게임은 계속 실행되고 오버레이와 알림이 잠시 멈춰요.",
                "MabiSense",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes) return;
            window.SetUpdateStatus($"v{release.Version} 다운로드 중…",true);
            Directory.CreateDirectory(stage);
            pending=stage;
            await File.WriteAllBytesAsync(Path.Combine(stage,"update.json"),bytes,token);
            using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                timeout.CancelAfter(TimeSpan.FromMinutes(4));
                await release.Download(client,Path.Combine(stage,"update.zip"),timeout.Token);
            }
            var restart=new RestartGate(window,manual);
            while(!Cancelled() && !restart.Ready(window.GameRunningForUpdate))
                await Task.Delay(500,token);
            if(Cancelled()) return;
            window.SetUpdateStatus("업데이트 파일 확인 중…",true);
            string helper=Path.Combine(stage,Exe);
            await Task.Run(()=>File.Copy(Environment.ProcessPath!,helper),token);
            using var ready=new EventWaitHandle(false,EventResetMode.ManualReset,Signal(id,"ready"));
            using var commit=new EventWaitHandle(false,EventResetMode.ManualReset,Signal(id,"commit"));
            using var abort=new EventWaitHandle(false,EventResetMode.ManualReset,Signal(id,"abort"));
            using var worker=Start(helper,"--install-update",Environment.ProcessId.ToString(),window.IsVisible?"--show":"--minimized");
            try
            {
                var timer=Stopwatch.StartNew();
                while(!ready.WaitOne(0))
                {
                    if(worker.HasExited || timer.Elapsed>TimeSpan.FromSeconds(60)) throw new InvalidDataException();
                    await Task.Delay(100,token);
                }
                // The game or a modal editor may have opened during verification.
                while(!Cancelled() && !restart.Ready(window.GameRunningForUpdate))
                {
                    if(worker.HasExited) throw new IOException("Installer stopped");
                    await Task.Delay(500,token);
                }
                if(Cancelled()) return;
                if(worker.HasExited) throw new IOException("Installer stopped");
                pending=null;
                handedOff=true;
                commit.Set();
                window.ExitForUpdate();
            }
            finally
            {
                if(!handedOff && !worker.HasExited)
                {
                    abort.Set();
                    await worker.WaitForExitAsync();
                }
            }
        }
        catch(UnauthorizedAccessException) { result="설치 폴더에 쓰기 권한이 없어요. 새 폴더에 압축을 풀어 주세요."; }
        catch(InvalidDataException) { result="파일 검증 실패 · 기존 버전을 유지했어요."; }
        catch(System.Security.Cryptography.CryptographicException) { result="서명 검증 실패 · 기존 버전을 유지했어요."; }
        catch(Exception) { result="업데이트 실패 · 나중에 다시 시도하세요."; }
        finally
        {
            if(!handedOff && pending!=null) Cleanup(pending);
            pending=null;
            busy=false;
            if(!token.IsCancellationRequested) window.SetUpdateStatus(result,false);
        }
    }
}
