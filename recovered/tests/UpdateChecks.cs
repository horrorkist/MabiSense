using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using GameOverlayCapture.Services;

internal static class UpdateChecks
{
    private static void Check(bool condition,string name)
    {
        if(!condition) throw new Exception(name);
        Console.WriteLine("PASS "+name);
    }

    private static bool Fails(Action action)
    {
        try { action(); return false; }
        catch(Exception ex) when(ex is InvalidDataException or IOException or CryptographicException or UnauthorizedAccessException) { return true; }
    }

    private sealed class Response(byte[] bytes):HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)=>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(bytes)});
    }

    internal static void Run(string archive,bool trial)
    {
        UpdateSettingsChecks.Run();
        string folder=Path.GetDirectoryName(Path.GetFullPath(archive))!;
        var bytes=File.ReadAllBytes(Path.Combine(folder,"update.json"));
        using var key=trial ? CngKey.Import(File.ReadAllBytes(Path.Combine(folder,"trial.pub")),CngKeyBlobFormat.EccPublicBlob) : null;
        using var signer=key==null ? null : new ECDsaCng(key);
        UpdateRelease Read(byte[] data)=>signer==null ? UpdateRelease.Parse(data) : UpdateRelease.Verify(data,signer);
        var r=Read(bytes);
        if(UpdateRelease.Preview)
        {
            Check(UpdateRelease.Feed.EndsWith("/download/preview-latest/update.json") &&
                r.Url.EndsWith("/download/preview-latest/"+Path.GetFileName(archive)),"isolated preview feed and asset");
            var roaming=Directory.CreateTempSubdirectory();
            try
            {
                var stable=Directory.CreateDirectory(Path.Combine(roaming.FullName,"MabiSense")).FullName;
                string file=Path.Combine(stable,"library-v2.json");
                File.WriteAllText(file,"original");
                File.WriteAllText(Path.Combine(stable,"migration.done"),"");
                string preview=ProfileService.PreviewDirectory(roaming.FullName);
                string copy=Path.Combine(preview,"library-v2.json");
                Check(preview!=stable && File.ReadAllText(copy)=="original","preview starts with an independent profile");
                File.WriteAllText(copy,"edited");
                ProfileService.PreviewDirectory(roaming.FullName);
                Check(File.ReadAllText(file)=="original" && File.ReadAllText(copy)=="edited","independent settings survive restarts");
            }
            finally { roaming.Delete(true); }
        }
        Check(r.Version==UpdateRelease.CurrentVersion && r.Build==UpdateRelease.CurrentBuild,"signed manifest and embedded build agree");
        Check(!r.NewerThan(r.Version,r.Build) && r.NewerThan(r.Version,"0.1") &&
            !r.NewerThan("99.0.0","1.1") && r.NewerThan("0.15.9","999.1") &&
            (r with {Build="11.10"}).NewerThan(r.Version,"11.9"),"numeric version and build ordering");
        Check(Fails(()=>Read(JsonSerializer.SerializeToUtf8Bytes(r with {Size=r.Size+1}))) &&
            Fails(()=>Read(JsonSerializer.SerializeToUtf8Bytes(r with {Version="../target"}))) &&
            Fails(()=>Read(JsonSerializer.SerializeToUtf8Bytes(r with {Build="9.9.9"}))),"tampered metadata rejected");
        if(trial) Check(Fails(()=>UpdateRelease.Parse(bytes)),"production key rejects test signatures");

        var sandbox=Directory.CreateTempSubdirectory("MabiSense-update-test-");
        try
        {
            string root=sandbox.FullName,stage=Path.Combine(root,"stage"),exe=Path.Combine(root,"MabiSense.exe");
            Directory.CreateDirectory(stage);
            string zip=Path.Combine(stage,"update.zip");
            using(var http=new HttpClient(new Response([1,2,3])))
                Check(Fails(()=>r.Download(http,zip,default).GetAwaiter().GetResult()),"reject short HTTP downloads");
            using(var fake=new MemoryStream([1,2,3]))
                Check(Fails(()=>(r with {Size=3}).CheckArchive(fake)),"reject corrupted archive");
            File.Copy(archive,zip,true);
            string readme=Path.Combine(root,"README.txt"),personal=Path.Combine(root,"DBM_Alerts","personal.wav");
            Directory.CreateDirectory(Path.GetDirectoryName(personal)!);
            File.WriteAllText(personal,"user");
            File.WriteAllText(readme,"old");
            File.WriteAllText(exe,"old");
            void Stage()
            {
                foreach(string name in new[]{"new","backup"})
                {
                    string dir=Path.Combine(stage,name);
                    if(Directory.Exists(dir)) Directory.Delete(dir,true);
                }
                UpdateInstaller.Extract(r,stage);
            }
            bool Intact()=>File.ReadAllText(personal)=="user" && File.ReadAllText(readme)=="old" &&
                new FileInfo(exe).Length==3 && !File.Exists(Path.Combine(root,"Notices","AUDIO-SOURCES.txt"));
            Stage();
            using(var locked=File.Open(exe,FileMode.Open,FileAccess.Read,FileShare.None))
                Check(Fails(()=>UpdateInstaller.Replace(root,stage,()=>true)),"locked executable aborts installation");
            Check(Intact(),"partial writes rolled back");
            Stage();
            bool tried=false;
            Check(Fails(()=>UpdateInstaller.Replace(root,stage,()=>{ tried=true; return false; })) && tried && Intact(),
                "early launch failure rolls back all replacements");
            Stage();
            UpdateInstaller.Replace(root,stage,()=>
            {
                using var app=UpdateInstaller.Start(exe,"--check-ui");
                return app.WaitForExit(60000) && app.ExitCode==0;
            });
            Check(File.ReadAllText(personal)=="user" && File.ReadAllText(readme).Contains(r.Version),
                "actual published application starts after replacement and personal files survive");
        }
        finally
        {
            // Windows can briefly keep the image mapped after the startup probe exits.
            for(int attempt=0;;attempt++)
            {
                try { sandbox.Delete(true); break; }
                catch(IOException ex) when(attempt<10 && (ex.HResult & 0xffff)==32)
                {
                    Thread.Sleep(150);
                }
            }
        }
    }
}
