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
            if(manual && MessageBox.Show(window,$"v{release.Version} (빌드 {release.Build})로 업데이트할까요?\n마비노기가 실행 중이면 종료 후 마비센스를 재시작해요.",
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
            while(!Cancelled() && (window.GameRunningForUpdate || !window.PrepareForUpdate()))
            {
                window.SetUpdateStatus(window.GameRunningForUpdate ? "게임 종료 후 업데이트할게요." : "편집을 마치고 저장하면 업데이트할게요.",true);
                await Task.Delay(2500,token);
            }
            if(Cancelled()) return;
            window.SetUpdateStatus("업데이트 파일 확인 중…",true);
            string helper=Path.Combine(stage,Exe);
            await Task.Run(()=>File.Copy(Environment.ProcessPath!,helper),token);
            using var ready=new EventWaitHandle(false,EventResetMode.ManualReset,Signal(id,"ready"));
            using var commit=new EventWaitHandle(false,EventResetMode.ManualReset,Signal(id,"commit"));
            using var worker=Start(helper,"--install-update",Environment.ProcessId.ToString(),window.IsVisible?"--show":"--minimized");
            try
            {
                var timer=Stopwatch.StartNew();
                while(!ready.WaitOne(0))
                {
                    if(worker.HasExited || timer.Elapsed>TimeSpan.FromSeconds(60)) throw new InvalidDataException();
                    await Task.Delay(100,token);
                }
                if(Cancelled()) return;
                if(window.GameRunningForUpdate || !window.PrepareForUpdate())
                {
                    result="게임이나 편집을 마친 뒤 다시 확인하세요.";
                    return;
                }
                pending=null;
                handedOff=true;
                commit.Set();
                window.ExitForUpdate();
            }
            finally
            {
                if(!handedOff && !worker.HasExited) await worker.WaitForExitAsync();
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
