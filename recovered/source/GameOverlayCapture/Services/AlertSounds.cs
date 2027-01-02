using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GameOverlayCapture.Models;
using NAudio.Vorbis;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace GameOverlayCapture.Services;

internal sealed record AlertSound(string Id, string Title, string Source, string? FilePath = null, string? Resource = null)
{
    public override string ToString()=>Title;
    public string Format => Resource!=null ? "OGG" : FilePath == null ? "기본" : Path.GetExtension(FilePath)[1..].ToUpperInvariant();
    public string Detail => FilePath ?? (Resource!=null ? "내장 · "+Id["library/".Length..] : Title);
    internal Stream OpenResource()=>typeof(AlertSound).Assembly.GetManifestResourceStream(Resource!)
        ?? throw new InvalidDataException("내장 알람음을 찾을 수 없습니다.");
}

internal sealed class SoundCatalog(string directory, string comparisonDirectory)
{
    public string Folder { get; } = directory;

    internal const string CombatId="library/AddOns/BigWigs/Alarm.ogg";
    internal const string ChargeId="library/AddOns/NSRT/Charge.ogg";
    internal const string BuffId="library/AddOns/BigWigs/Info.ogg";
    internal const string DebuffId="library/AddOns/NSRT/Debuff.ogg";
    internal const string TuairimId="library/AddOns/BigWigs/Long.ogg";

    internal static AlertSound? FindCombat(string id,List<AlertSound> sounds) =>
        sounds.Find(s=>s.Id.Equals(id,StringComparison.OrdinalIgnoreCase)) ??
        (CombatId.Equals(id,StringComparison.OrdinalIgnoreCase) ? sounds.Find(s=>s.Id=="tone/1") : null);

    internal static string EffectDefault(bool boss,List<AlertSound> sounds,EffectTiming? timing=null)
    {
        if(!boss && timing==EffectTiming.Expiry && sounds.Exists(s=>s.Id.Equals(ChargeId,StringComparison.OrdinalIgnoreCase)))
            return ChargeId;
        return sounds.Find(s=>s.Id.Equals(boss?DebuffId:BuffId,StringComparison.OrdinalIgnoreCase))?.Id
            ?? (boss?"tone/3":"tone/2");
    }

    internal static string ResolveTuairim(string id,List<AlertSound> sounds) =>
        id.Equals(TuairimId,StringComparison.OrdinalIgnoreCase) &&
        !sounds.Exists(s=>s.Id.Equals(id,StringComparison.OrdinalIgnoreCase)) ? "tone/1" : id;

    private static bool Supported(string file) => Path.GetExtension(file).ToLowerInvariant() is ".ogg" or ".wav" or ".mp3";

    private const string AudioPrefix="MabiSense.Audio/";
    internal static IReadOnlyList<AlertSound> Bundled { get; }=typeof(SoundCatalog).Assembly.GetManifestResourceNames()
        .Where(name=>name.Replace('\\','/').StartsWith(AudioPrefix,StringComparison.Ordinal))
        .Select(name=>Describe(name[AudioPrefix.Length..].Replace('\\','/'),"library","DBM",null,name))
        .OrderBy(sound=>sound.Id,StringComparer.OrdinalIgnoreCase).ToArray();

    private static AlertSound Describe(string name,string key,string category,string? file,string? resource=null)
    {
        string? folder=Path.GetDirectoryName(name);
        string source=string.IsNullOrEmpty(folder) ? category : category+"  /  "+Path.GetFileName(folder);
        return new(key+"/"+name,Path.GetFileNameWithoutExtension(name),source,file,resource);
    }

    public List<AlertSound> Scan()
    {
        List<AlertSound> sounds = [
            new("tone/1", "맑은 신호", "MabiSense"),
            new("tone/2", "짧은 신호", "MabiSense"),
            new("tone/3", "낮은 신호", "MabiSense")
        ];
        AddFiles(Folder, "local", "내 알람음");
        int start=sounds.Count;
        AddFiles(comparisonDirectory, "library", "DBM");
        // Retain saved library IDs and prefer existing loose files. The v0.16.0
        // updater accepts exactly six loose OGGs and cannot install extra paths.
        var seen=sounds.Skip(start).Select(s=>s.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        sounds.AddRange(Bundled.Where(s=>seen.Add(s.Id)));
        sounds.Sort(start,sounds.Count-start,Comparer<AlertSound>.Create((a,b)=>StringComparer.OrdinalIgnoreCase.Compare(a.Id,b.Id)));
        return sounds;

        void AddFiles(string root, string key, string category)
        {
            if (!Directory.Exists(root)) return;
            var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 8,
                AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint };
            foreach (string file in Directory.EnumerateFiles(root, "*", options).Where(Supported).Order(StringComparer.OrdinalIgnoreCase))
            {
                string name = Path.GetRelativePath(root, file).Replace('\\', '/');
                sounds.Add(Describe(name,key,category,file));
            }
        }
    }

    public string Import(string source)
    {
        if (!Supported(source)) throw new InvalidDataException("OGG, WAV, MP3 파일을 선택하세요.");
        Directory.CreateDirectory(Folder);
        string fileName = Path.GetFileName(source);
        string target = Path.Combine(Folder, fileName);
        if (!string.Equals(Path.GetFullPath(source), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
        {
            for (int i=2; File.Exists(target); i++)
                target = Path.Combine(Folder, $"{Path.GetFileNameWithoutExtension(source)} {i}{Path.GetExtension(source)}");
            File.Copy(source, target, overwrite:false);
        }
        return "local/" + Path.GetFileName(target);
    }
}

// Only files discovered by the catalog can be opened. Profile data never becomes a file path.
internal sealed class AlertPreview : IDisposable
{
    private WaveOutEvent? output;
    private WaveStream? stream;
    private VolumeSampleProvider? gain;
    public event Action<Exception?>? Finished;
    public string? Playing { get; private set; }

    internal static ISampleProvider Open(AlertSound sound, out WaveStream? stream)
    {
        stream = null;
        if(sound.Resource!=null)
        {
            var input=sound.OpenResource();
            try { stream=new VorbisWaveReader(input,true); }
            catch { input.Dispose(); throw; }
            return stream.ToSampleProvider();
        }
        if (sound.FilePath is not string path)
        {
            var (frequency, length) = sound.Id switch {
                "tone/1" => (960, 390), "tone/2" => (1380, 170), _ => (520, 490)
            };
            var signal = new SignalGenerator(44100,1) { Frequency=frequency, Gain=.5, Type=SignalGeneratorType.Sin };
            var envelope = new FadeInOutSampleProvider(signal);
            envelope.BeginFadeOut(length);
            return envelope.Take(TimeSpan.FromMilliseconds(length));
        }
        stream = Path.GetExtension(path).ToLowerInvariant() switch {
            ".ogg" => new VorbisWaveReader(path),
            ".wav" => new WaveFileReader(path),
            ".mp3" => new Mp3FileReaderBase(path, format => new AcmMp3FrameDecompressor(format)),
            _ => throw new InvalidDataException("지원하지 않는 파일 형식입니다.")
        };
        return stream.ToSampleProvider();
    }

    public void SetVolume(int volume)
    {
        if (gain != null) gain.Volume = volume/100f;
    }

    public void Play(AlertSound sound, int volume)
    {
        Stop();
        try
        {
            gain = new VolumeSampleProvider(Open(sound, out stream));
            SetVolume(volume);
            var device = output = new WaveOutEvent { DesiredLatency=90 };
            device.PlaybackStopped += (_,e) =>
            {
                if (output != device) return;
                Stop();
                Finished?.Invoke(e.Exception);
            };
            device.Init(new SampleToWaveProvider16(gain));
            Playing = sound.Id;
            device.Play();
        }
        catch { Stop(); throw; }
    }

    public void Stop()
    {
        var old = output;
        output = null;
        Playing = null;
        old?.Dispose();
        stream?.Dispose();
        stream = null;
        gain = null;
    }

    public void Dispose() => Stop();
}

// Each category owns its output. Stopping or replacing a sound must never
// dispose another category's stream, even when they use the same file.
internal sealed class AlertChannels
{
    internal AlertPreview Combat { get; } = new();
    internal AlertPreview Boost { get; } = new();
    internal AlertPreview Party { get; } = new();
    internal AlertPreview Skill { get; } = new();
    internal AlertPreview Halo { get; } = new();
    internal AlertPreview GlennMessage { get; } = new();
    internal AlertPreview Buff { get; } = new();
    internal AlertPreview Debuff { get; } = new();
    private long buffReady, debuffReady;

    // Audio-only rules need a focus check even when no notice window is open.
    private readonly HashSet<AlertPreview> live=[];
    private readonly System.Windows.Threading.DispatcherTimer watch=new() {Interval=TimeSpan.FromMilliseconds(50)};
    private readonly Func<bool> canPlay;

    internal AlertChannels(Action<Exception?> finished,Func<bool> canPlay)
    {
        this.canPlay=canPlay;
        watch.Tick+=(_,_)=>CheckFocus();
        Combat.Finished+=finished;
        Boost.Finished+=finished;
        Party.Finished+=finished;
        Skill.Finished+=finished;
        Halo.Finished+=finished;
        GlennMessage.Finished+=finished;
        Buff.Finished+=finished;
        Debuff.Finished+=finished;
    }

    private void CheckFocus()
    {
        live.RemoveWhere(channel=>channel.Playing==null);
        if(live.Count>0 && !canPlay())
        {
            foreach(var channel in live) channel.Stop();
            live.Clear();
            buffReady=debuffReady=0;
        }
        if(live.Count==0) watch.Stop();
    }

    internal bool Play(AlertPreview channel,AlertSound sound,int volume,bool demo)
    {
        if(!demo && !canPlay()) return false;
        channel.Play(sound,volume);
        if(demo) live.Remove(channel);
        else
        {
            live.Add(channel);
            watch.Start();
        }
        return true;
    }

    internal bool PlayEffect(AlertSound sound,int volume,bool debuff,bool demo)
    {
        ref long ready=ref (debuff ? ref debuffReady : ref buffReady);
        long now=Environment.TickCount64;
        if(!demo && now<ready) return false;
        if(!Play(debuff ? Debuff : Buff,sound,volume,demo)) return false;
        ready=now+250;
        return true;
    }

    internal void SetVolume(int volume)
    {
        Combat.SetVolume(volume);
        Boost.SetVolume(volume);
        Party.SetVolume(volume);
        Skill.SetVolume(volume);
        Halo.SetVolume(volume);
        GlennMessage.SetVolume(volume);
        Buff.SetVolume(volume);
        Debuff.SetVolume(volume);
    }

    internal void StopEffects()
    {
        Boost.Stop();
        Party.Stop();
        Buff.Stop();
        Debuff.Stop();
        buffReady=debuffReady=0;
    }
}
