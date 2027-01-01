using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace GameOverlayCapture.Services;

internal sealed record UpdateRelease(string Version,string Build,long Size,string Sha256,string Signature)
{
#if MABISENSE_PREVIEW
    internal static bool Preview=>true;
    private const string PublicKey="RUNTMSAAAAC/hYIJeccXvoaufDsaPKvhQLUKIkMXFef7cL2mV2kyngGQdYL7H2/qh8PO2lpgvHeMa1iTsrVJr15PBw6wdDC6";
    internal const string Feed=Releases+"download/preview-latest/update.json";
    internal string Folder=>$"MabiSense-Preview-v{Version}-win-x64";
    internal string Url=>$"{Releases}download/preview-latest/{Folder}-build.{Build}.zip";
#else
    internal static bool Preview=>false;
    private const string PublicKey="RUNTMSAAAABAnMSKZg09BiRisuvOnhI8OD0ZAxf2IQ0q3s+RQbouSxgIgCxH4vbWHl/qIgUyTxbCGdLUYx/Xp/tjvXSRX2P6";
    internal const string Feed=Releases+"latest/download/update.json";
    internal string Folder=>$"MabiSense-v{Version}-win-x64";
    internal string Url=>$"{Releases}download/v{Version}-build.{Build}/{Folder}.zip";
#endif
    private const string Releases="https://github.com/horrorkist/MabiSense/releases/";
    internal static string CurrentVersion=>typeof(App).Assembly.GetName().Version!.ToString(3);
    internal static string? CurrentBuild=>typeof(App).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(a=>a.Key=="ReleaseBuild")?.Value;

    internal bool NewerThan(string version,string build)
    {
        int compare=System.Version.Parse(Version).CompareTo(System.Version.Parse(version));
        return compare>0 || compare==0 && System.Version.Parse(Build)>System.Version.Parse(build);
    }

    // Only the embedded public key and a fixed GitHub repository are trusted.
    // The signed fields determine the URL, the single archive root and the size limit.
    internal static UpdateRelease Parse(byte[] bytes)
    {
        using var key=CngKey.Import(Convert.FromBase64String(PublicKey),CngKeyBlobFormat.EccPublicBlob);
        using var signer=new ECDsaCng(key);
        return Verify(bytes,signer);
    }

    internal static UpdateRelease Verify(byte[] bytes,ECDsa signer)
    {
        if(bytes.Length>8192) throw new InvalidDataException();
        var r=JsonSerializer.Deserialize<UpdateRelease>(bytes) ?? throw new InvalidDataException();
        if(!Regex.IsMatch(r.Version??"", @"\A[0-9]{1,6}\.[0-9]{1,6}\.[0-9]{1,6}\z") ||
           !Regex.IsMatch(r.Build??"", @"\A[1-9][0-9]{0,8}\.[1-9][0-9]{0,8}\z") ||
           r.Size is <1 or >268435456 || !Regex.IsMatch(r.Sha256??"", @"\A[a-f0-9]{64}\z"))
            throw new InvalidDataException();
        byte[] payload=Encoding.ASCII.GetBytes(FormattableString.Invariant($"MabiSense-win-x64|{r.Version}|{r.Build}|{r.Size}|{r.Sha256}"));
        if(!signer.VerifyData(payload,Convert.FromBase64String(r.Signature),HashAlgorithmName.SHA256))
            throw new CryptographicException();
        return r;
    }

    internal void CheckArchive(Stream archive)
    {
        if(archive.Length!=Size || !SHA256.HashData(archive).SequenceEqual(Convert.FromHexString(Sha256)))
            throw new InvalidDataException("Archive hash mismatch");
        archive.Position=0;
    }

    internal async Task Download(HttpClient client,string path,CancellationToken token)
    {
        using var response=await client.GetAsync(Url,HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if(response.Content.Headers.ContentLength is long length && length!=Size) throw new InvalidDataException();
        using var source=await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var output=new FileStream(path,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,81920,true);
        var buffer=new byte[81920];
        int n;
        while((n=await source.ReadAsync(buffer.AsMemory(),token).ConfigureAwait(false))>0)
        {
            if(output.Position+n>Size) throw new InvalidDataException();
            await output.WriteAsync(buffer.AsMemory(0,n),token).ConfigureAwait(false);
        }
        if(output.Length!=Size) throw new InvalidDataException();
    }
}
