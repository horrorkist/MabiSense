using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using GameOverlayCapture.Models;

namespace GameOverlayCapture.Services;

public sealed class ProfileService(string directory, double legacyScale)
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    public string FileName => Path.Combine(directory, "library-v2.json");
    public string? Notice { get; private set; }
    private bool readOnly;

    // This preference takes effect immediately, without saving pending edits
    // in the current profile. Existing installations have no opt-out marker.
    private string UpdateOptOut => Path.Combine(directory, "auto-update.disabled");
    internal bool AutoUpdateEnabled
    {
        get => !File.Exists(UpdateOptOut);
        set
        {
            if (value) File.Delete(UpdateOptOut);
            else
            {
                Directory.CreateDirectory(directory);
                using var marker = File.Open(UpdateOptOut, FileMode.OpenOrCreate, FileAccess.Write);
            }
        }
    }

    internal static string PreviewDirectory(string roaming)
        => Migrate(Path.Combine(roaming,"MabiSense"),Path.Combine(roaming,"MabiSense-Preview"),true);

    internal static string UserDirectory(string roaming)
        => Migrate(Path.Combine(roaming,"GameOverlayCapture"),Path.Combine(roaming,"MabiSense"),false);

    private static string Migrate(string previous,string destination,bool preview)
    {
        string pending=Path.Combine(destination,"migration.pending");
        string migrated=Path.Combine(destination,"migration.done");
        if(!Directory.Exists(previous) || File.Exists(migrated) ||
            !File.Exists(pending) && new[]{"library-v2.json","library-v2.json.bak","profiles.json"}.Any(name=>File.Exists(Path.Combine(destination,name))))
            return destination;

        // An interrupted migration resumes before Load can read a partial library.
        var options=new EnumerationOptions { RecurseSubdirectories=true,
            AttributesToSkip=FileAttributes.ReparsePoint, IgnoreInaccessible=false };
        Directory.CreateDirectory(destination);
        File.WriteAllText(pending,"");
        foreach(string file in Directory.EnumerateFiles(previous,"*",options))
        {
            string relative=Path.GetRelativePath(previous,file);
            if(preview && relative is not ("library-v2.json" or "library-v2.json.bak" or "profiles.json" or "layout-guide.seen")
               && !relative.StartsWith(@"Sounds\",StringComparison.OrdinalIgnoreCase)) continue;
            string target=Path.Combine(destination,relative);
            if(File.Exists(target)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            string staging=target+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                File.Copy(file,staging);
                File.Move(staging,target);
            }
            finally { if(File.Exists(staging)) File.Delete(staging); }
        }
        File.Move(pending,migrated);
        return destination;
    }

    public Library Load()
    {
        string legacy = Path.Combine(directory, "profiles.json");
        try
        {
            if (File.Exists(FileName)) return ReadLibrary(FileName);
            if (File.Exists(FileName + ".bak")) throw new InvalidDataException();
            if (!File.Exists(legacy)) return new() { Profiles=[GameProfile.Create()] };
            var migrated = new Library { Profiles = [ReadProfile(legacy)] };
            File.Copy(legacy, legacy + ".original-" + Guid.NewGuid().ToString("N"));
            Save(migrated);
            Notice = "이전 레이아웃을 가져왔습니다. 원본 파일은 그대로 유지됩니다.";
            return migrated;
        }
        catch (NotSupportedException ex)
        {
            readOnly = true;
            Notice = ex.Message + " 읽기 전용으로 시작합니다.";
            return new();
        }
        catch (Exception ex)
        {
            try
            {
                var backup = ReadLibrary(FileName + ".bak");
                if (File.Exists(FileName)) File.Move(FileName, FileName + ".damaged-" + Guid.NewGuid().ToString("N"));
                Save(backup);
                Notice = "최근 백업을 복원했습니다. 이전 파일을 별도 보관했습니다.";
                return backup;
            }
            catch
            {
                readOnly = true;
                Notice = "설정을 불러올 수 없어 읽기 전용으로 시작합니다. " + ex.Message;
                return new();
            }
        }
    }

    private static Library ReadLibrary(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var root = doc.RootElement;
        if (root.TryGetProperty("Version",out var version) && version.GetInt32() > 2)
            throw new NotSupportedException("최신 버전으로 저장한 파일입니다.");
        if (root.GetProperty("Version").GetInt32() != 2 || !root.TryGetProperty("Profiles", out _))
            throw new InvalidDataException("지원하지 않는 저장 형식입니다.");
        var library = root.Deserialize<Library>()!;
        if (library.Selected < 0 || library.Selected >= library.Profiles.Count) throw new InvalidDataException();
        foreach (var profile in library.Profiles) Validate(profile);
        return library;
    }

    public GameProfile ReadProfile(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var root = doc.RootElement;
        GameProfile result = new();
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("Layers", out _))
            result = root.Deserialize<GameProfile>()!;
        else
        {
            var singles = root.ValueKind == JsonValueKind.Array ? root : root.GetProperty("StandaloneOverlays");
            foreach (var element in singles.EnumerateArray())
                result.Layers.Add(LegacyLayer(element));
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("Groups", out var groups))
            {
                foreach (var element in groups.EnumerateArray())
                {
                    var group = LegacyLayer(element);
                    group.IsGroup = true;
                    group.Label = element.GetProperty("Name").GetString() ?? "그룹";
                    var remaining = group.Members.ToDictionary(x => x.Id);
                    group.Members.Clear();
                    if (element.TryGetProperty("ItemOrder", out var order))
                        foreach (var key in order.EnumerateArray())
                            if (remaining.Remove(key.GetString()!, out var member)) group.Members.Add(member);
                    group.Members.AddRange(remaining.Values);
                    if (group.Members.Count == 0 && element.TryGetProperty("Cooldowns", out var obsolete)
                        && obsolete.GetArrayLength() > 0) continue;
                    result.Layers.Add(group);
                }
            }
        }
        Validate(result);
        return result;
    }

    private Layer LegacyLayer(JsonElement element)
    {
        if (!element.TryGetProperty("Members",out _) && !element.TryGetProperty("SourceRect",out _) &&
            !element.TryGetProperty("WindowRect",out _)) throw new InvalidDataException("올바른 레이아웃이 아닙니다.");
        var layer = element.Deserialize<Layer>()!;
        layer.WindowRect = CoordinateService.FromDip(layer.WindowRect, legacyScale);
        return layer;
    }

    public static void Validate(GameProfile profile)
    {
        profile.Alerts ??= new();
        profile.Alerts.Normalize();
        DisplaySettings.Validate(profile);
        if (string.IsNullOrWhiteSpace(profile.Name) || profile.GamePath == null ||
            profile.All.Select(x => x.Id).Distinct().Count() != profile.All.Count())
            throw new InvalidDataException("프로필 이름 또는 항목 ID 오류");
        foreach (var item in profile.All)
        {
            var r = item.SourceRect;
            var w = item.WindowRect;
            if (string.IsNullOrEmpty(item.Id) || string.IsNullOrWhiteSpace(item.Label) ||
                item.GamePath == null || item.TargetWindowTitle == null || item.ProcessName == null ||
                item.TargetWindowClass == null || item.Opacity is < 0 or > 1 ||
                r.Width is < 1 or > 32768 || r.Height is < 1 or > 32768 ||
                r.X is < 0 or > 32768 || r.Y is < 0 or > 32768 ||
                w.Width is < 1 or > 32768 || w.Height is < 1 or > 32768 ||
                Math.Abs((long)w.X) > 1000000 || Math.Abs((long)w.Y) > 1000000 ||
                item.Columns is < 1 or > 256 || item.Gap is < 0 or > 4096 || item.CellSize is < 20 or > 8192 ||
                (!item.IsGroup && item.Members.Count != 0) || item.Members.Any(m => m.IsGroup || m.SourceRect.Width != m.SourceRect.Height) ||
                CoordinateService.Bounds(item) is { Width: > 32768 } or { Height: > 32768 })
                throw new InvalidDataException("항목의 크기 또는 배치를 확인하세요. " + item.Label);
        }
    }

    public void Save(Library library)
    {
        if (readOnly) throw new IOException("읽기 전용입니다. 프로필을 내보내세요.");
        foreach (var profile in library.Profiles) Validate(profile);
        Directory.CreateDirectory(directory);
        string temp = FileName + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(library, Options));
            if (File.Exists(FileName)) File.Replace(temp, FileName, FileName + ".bak");
            else File.Move(temp, FileName);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    public static void Export(GameProfile profile, string path)
    {
        Validate(profile);
        File.WriteAllText(path, JsonSerializer.Serialize(profile, Options));
    }

    public static T Copy<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value))!;
}
