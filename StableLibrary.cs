using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Newtonsoft.Json;
using osu.Game.Rulesets.Scoring;
using osuTK.Graphics;

namespace OsuReplayTourney;

public static class ThemePalette
{
    public static readonly (string Name, string Hex)[] Presets =
    {
        ("Gray", "#1C1D22"),
        ("Red", "#B82532"),
        ("Yellow", "#D4A017"),
        ("Blue", "#1D63B8"),
        ("Green", "#1E8A56"),
        ("Orange", "#C95D1E"),
        ("Pink", "#C43B7B"),
        ("Cyan", "#168599"),
    };

    public static Color4 ParseHex(string? hex, Color4 fallback)
    {
        if (string.IsNullOrWhiteSpace(hex)) return fallback;
        string s = hex.Trim();
        if (!s.StartsWith('#')) s = "#" + s;
        if (s.Length != 7 && s.Length != 4) return fallback;
        try
        {
            if (s.Length == 4)
                s = $"#{s[1]}{s[1]}{s[2]}{s[2]}{s[3]}{s[3]}";
            byte r = Convert.ToByte(s.Substring(1, 2), 16);
            byte g = Convert.ToByte(s.Substring(3, 2), 16);
            byte b = Convert.ToByte(s.Substring(5, 2), 16);
            return new Color4(r, g, b, 255);
        }
        catch { return fallback; }
    }

    public static Color4 Scale(Color4 c, float factor)
        => new(
            Math.Clamp(c.R * factor, 0f, 1f),
            Math.Clamp(c.G * factor, 0f, 1f),
            Math.Clamp(c.B * factor, 0f, 1f),
            1f);

    /// <summary>Derives a rich dark stage backdrop tone from any chosen accent/theme color.</summary>
    public static Color4 StageBackdrop(string? hex)
    {
        var baseCol = ParseHex(hex, new Color4(28, 29, 34, 255));
        float maxCh = Math.Max(baseCol.R, Math.Max(baseCol.G, baseCol.B));
        float target = maxCh > 0.35f ? 0.28f / maxCh : 0.90f;
        return Scale(baseCol, target);
    }

    public static Color4 ChromePanel(string? hex)
    {
        var baseCol = ParseHex(hex, new Color4(28, 29, 34, 255));
        float maxCh = Math.Max(baseCol.R, Math.Max(baseCol.G, baseCol.B));
        float target = maxCh > 0.35f ? 0.34f / maxCh : 1.0f;
        return Scale(baseCol, target);
    }

    public static Color4 StatsBar(string? hex)
    {
        var stage = StageBackdrop(hex);
        return Scale(stage, 0.72f);
    }

    public static Color4 Accent(string? hex)
        => ParseHex(hex, new Color4(29, 99, 184, 255));

    public static bool IsDarkDefault(string? hex)
        => string.IsNullOrWhiteSpace(hex) || hex.Equals("#1C1D22", StringComparison.OrdinalIgnoreCase);
}

public class TourneyClientConfig
{
    public const string DefaultOAuthProxyUrl = "https://replayviewer-oauth-proxy.lovefromkuroe.workers.dev";
    public const string DefaultBundledSkinKey = "__bundled_owc__";

    public string OsuPath { get; set; } = string.Empty;
    public List<string> ExtraReplayPaths { get; set; } = new();
    public string SkinName { get; set; } = DefaultBundledSkinKey;
    public ScoringMode ScoringMode { get; set; } = ScoringMode.Standardised;
    public int TeamSize { get; set; } = 2;
    public string TournamentTitle { get; set; } = "REPLAY VIEWER";
    public string RedTeamName { get; set; } = "Team Red";
    public string BlueTeamName { get; set; } = "Team Blue";
    public int BestOf { get; set; } = 7;
    public double MasterVolume { get; set; } = 0.5;
    public string OAuthProxyUrl { get; set; } = DefaultOAuthProxyUrl;
    public string ThemeColorHex { get; set; } = "#1C1D22";
    public bool UseMapBackground { get; set; } = false;
    public double BackgroundDimPercent { get; set; } = 70.0;
}

public class StableInstallInfo
{
    public string Path { get; init; } = string.Empty;
    public bool Valid { get; init; }
    public string Reason { get; init; } = string.Empty;
    public string SongsDir { get; init; } = string.Empty;
    public string SkinsDir { get; init; } = string.Empty;
    public string ReplaysDir { get; init; } = string.Empty;
    public bool HasDb { get; init; }
    public int SongFolderCount { get; init; }
    public int SkinCount { get; init; }
    public int ReplayCount { get; init; }
    public string ActiveSkinFromCfg { get; init; } = string.Empty;
}

public class StableBeatmapEntry
{
    public string Md5 { get; init; } = string.Empty;
    public string Artist { get; init; } = string.Empty;
    public string ArtistUnicode { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string TitleUnicode { get; init; } = string.Empty;
    public string Creator { get; init; } = string.Empty;
    public string Difficulty { get; init; } = string.Empty;
    public string AudioFile { get; init; } = string.Empty;
    public string OsuFile { get; init; } = string.Empty;
    public string FolderName { get; init; } = string.Empty;
    public byte Mode { get; init; }
    public float AR { get; init; }
    public float CS { get; init; }
    public float OD { get; init; }
    public float HP { get; init; }
    public int TotalTimeMs { get; init; }
    public int BeatmapId { get; init; }
    public int BeatmapSetId { get; init; }
}

public class ReplayEntry
{
    public string FilePath { get; init; } = string.Empty;
    public string FileName { get; init; } = string.Empty;
    public byte Mode { get; init; }
    public string ModeName => Mode == 3 ? "MANIA" : "STD";
    public string BeatmapMd5 { get; init; } = string.Empty;
    public string PlayerName { get; init; } = "(Unknown)";
    public int Score { get; init; }
    public ushort MaxCombo { get; init; }
    public int Mods { get; init; }
    public string ModsShort { get; init; } = "NM";
    public double Accuracy { get; init; }
    public DateTime TimestampUtc { get; init; }
    public StableBeatmapEntry? Beatmap { get; set; }
    public bool HasBeatmapFile { get; set; }
}

public class ReplayGroupEntry
{
    public string BeatmapMd5 { get; init; } = string.Empty;
    public byte Mode { get; init; }
    public string ModeName => Mode == 3 ? "MANIA" : "STD";
    public StableBeatmapEntry? Beatmap { get; init; }
    public bool HasBeatmapFile { get; init; }
    public List<ReplayEntry> Replays { get; } = new();
}

public class SkinEntry
{
    public string Key { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string FolderPath { get; init; } = string.Empty;
    public bool IsBuiltIn { get; init; }
    public bool HasMania { get; init; }

    public override string ToString() => DisplayName;
}

public class StableLibrary
{
    public static readonly string ConfigFilePath = Path.Combine(AppContext.BaseDirectory, "tourney_config.json");

    public TourneyClientConfig Config { get; private set; }
    public StableInstallInfo? CurrentInstall { get; private set; }
    public Dictionary<string, StableBeatmapEntry> BeatmapsByMd5 { get; private set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> CustomBeatmapsByMd5 { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<ReplayEntry> Replays { get; private set; } = new();
    public List<ReplayGroupEntry> ReplayGroups { get; private set; } = new();
    public List<SkinEntry> Skins { get; private set; } = new();

    public bool IsConfigured => CurrentInstall?.Valid == true;

    public StableLibrary()
    {
        Config = LoadConfig();
        if (!string.IsNullOrWhiteSpace(Config.OsuPath))
        {
            var info = InspectOsuPath(Config.OsuPath);
            if (info.Valid)
                LoadInstall(info.Path, save: false);
        }
        else
        {
            Skins = BuildDefaultSkinsList();
        }
    }

    private static TourneyClientConfig LoadConfig()
    {
        try
        {
            if (File.Exists(ConfigFilePath))
            {
                var loaded = JsonConvert.DeserializeObject<TourneyClientConfig>(File.ReadAllText(ConfigFilePath));
                if (loaded != null)
                {
                    if (string.Equals(loaded.TournamentTitle, "OSU! REPLAY TOURNAMENT", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(loaded.TournamentTitle, "OSU! REPLAY VIEWER", StringComparison.OrdinalIgnoreCase))
                        loaded.TournamentTitle = "REPLAY VIEWER";
                    if (string.IsNullOrWhiteSpace(loaded.OAuthProxyUrl))
                        loaded.OAuthProxyUrl = TourneyClientConfig.DefaultOAuthProxyUrl;
                    loaded.ExtraReplayPaths ??= new List<string>();
                    if (string.IsNullOrWhiteSpace(loaded.ThemeColorHex))
                        loaded.ThemeColorHex = "#1C1D22";
                    loaded.BackgroundDimPercent = Math.Clamp(loaded.BackgroundDimPercent, 0, 100);
                    return loaded;
                }
            }
        }
        catch { }
        return new TourneyClientConfig();
    }

    public void SaveConfig()
    {
        try
        {
            string json = JsonConvert.SerializeObject(Config, Formatting.Indented);
            File.WriteAllText(ConfigFilePath, json);
        }
        catch { }
    }

    public StableInstallInfo LoadInstall(string osuPath, bool save = true)
    {
        var info = InspectOsuPath(osuPath);
        if (!info.Valid)
            throw new DirectoryNotFoundException(info.Reason);

        CurrentInstall = info;
        Config.OsuPath = info.Path;

        // Parse osu!.db
        BeatmapsByMd5 = new Dictionary<string, StableBeatmapEntry>(StringComparer.OrdinalIgnoreCase);
        string dbPath = Path.Combine(info.Path, "osu!.db");
        if (File.Exists(dbPath))
        {
            try { BeatmapsByMd5 = ParseOsuDb(dbPath); }
            catch { }
        }

        // Scan skins
        Skins = ScanSkins(info.SkinsDir);

        // Default to bundled owc Skin Remake when no skin is saved yet
        if (string.IsNullOrWhiteSpace(Config.SkinName))
        {
            Config.SkinName = Skins.Any(s => s.Key == TourneyClientConfig.DefaultBundledSkinKey)
                ? TourneyClientConfig.DefaultBundledSkinKey
                : "__lazer_default__";
        }

        RefreshReplays();

        if (save)
            SaveConfig();

        return info;
    }

    public List<string> GetAllReplayDirectories()
    {
        var dirs = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddIfValid(string? p)
        {
            if (string.IsNullOrWhiteSpace(p)) return;
            try
            {
                string full = Path.GetFullPath(p.Trim().Trim('"'));
                if (Directory.Exists(full) && seen.Add(full))
                    dirs.Add(full);
            }
            catch { }
        }

        if (CurrentInstall != null)
        {
            AddIfValid(CurrentInstall.ReplaysDir);
            AddIfValid(CurrentInstall.Path);
        }

        if (Config.ExtraReplayPaths != null)
        {
            foreach (string extra in Config.ExtraReplayPaths)
                AddIfValid(extra);
        }

        return dirs;
    }

    public bool AddExtraReplayPath(string rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath)) return false;
        string norm;
        try { norm = Path.GetFullPath(rawPath.Trim().Trim('"')); }
        catch { return false; }

        if (!Directory.Exists(norm))
            throw new DirectoryNotFoundException($"Replay folder does not exist: {norm}");

        Config.ExtraReplayPaths ??= new List<string>();
        if (Config.ExtraReplayPaths.Any(p => string.Equals(Path.GetFullPath(p), norm, StringComparison.OrdinalIgnoreCase)))
            return false;

        if (CurrentInstall != null && string.Equals(Path.GetFullPath(CurrentInstall.ReplaysDir), norm, StringComparison.OrdinalIgnoreCase))
            return false;

        Config.ExtraReplayPaths.Add(norm);
        SaveConfig();
        return true;
    }

    public bool RemoveExtraReplayPath(string path)
    {
        if (Config.ExtraReplayPaths == null) return false;
        int removed = Config.ExtraReplayPaths.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        if (removed > 0)
        {
            SaveConfig();
            return true;
        }
        return false;
    }

    public Task<int> RefreshReplaysAsync()
    {
        return Task.Run(() =>
        {
            RefreshReplays();
            return Replays.Count;
        });
    }

    public void RefreshReplays()
    {
        var dirs = GetAllReplayDirectories();
        var bmSnapshot = BeatmapsByMd5;
        var customSnapshot = new Dictionary<string, string>(CustomBeatmapsByMd5, StringComparer.OrdinalIgnoreCase);
        var songsDir = CurrentInstall?.SongsDir ?? string.Empty;

        // Per-refresh MD5 existence cache avoids repeated File.Exists() calls for replays sharing the same map
        var md5HasFileCache = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        bool CheckBeatmapExists(string md5)
        {
            if (md5HasFileCache.TryGetValue(md5, out bool cached)) return cached;
            bool exists = false;
            if (customSnapshot.TryGetValue(md5, out string? custom) && File.Exists(custom))
                exists = true;
            else if (!string.IsNullOrEmpty(songsDir) && bmSnapshot.TryGetValue(md5, out var bm))
                exists = File.Exists(Path.Combine(songsDir, bm.FolderName, bm.OsuFile));
            md5HasFileCache[md5] = exists;
            return exists;
        }

        var list = new List<ReplayEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string dir in dirs)
        {
            try
            {
                foreach (string file in Directory.EnumerateFiles(dir, "*.osr", SearchOption.TopDirectoryOnly))
                {
                    if (!seen.Add(file)) continue;
                    var entry = TryReadReplayHeader(file, bmSnapshot, CheckBeatmapExists);
                    if (entry != null && (entry.Mode == 0 || entry.Mode == 3))
                        list.Add(entry);
                }
            }
            catch { }
        }

        var sorted = list.OrderByDescending(r => r.TimestampUtc).ToList();
        var groups = BuildGroups(sorted);
        Replays = sorted;
        ReplayGroups = groups;
    }

    public ReplayEntry? AddExternalReplay(string osrPath)
    {
        var entry = TryReadReplayHeader(osrPath);
        if (entry == null || (entry.Mode != 0 && entry.Mode != 3))
            return null;

        Replays.RemoveAll(r => r.FilePath.Equals(osrPath, StringComparison.OrdinalIgnoreCase));
        Replays.Insert(0, entry);
        RebuildGroups();
        return entry;
    }

    public string? AddCustomBeatmap(string osuPath)
    {
        if (!File.Exists(osuPath)) return null;
        byte[] bytes = File.ReadAllBytes(osuPath);
        string md5 = Convert.ToHexString(MD5.HashData(bytes)).ToLowerInvariant();
        CustomBeatmapsByMd5[md5] = osuPath;
        foreach (var r in Replays)
        {
            if (r.BeatmapMd5.Equals(md5, StringComparison.OrdinalIgnoreCase))
                r.HasBeatmapFile = true;
        }
        RebuildGroups();
        return md5;
    }

    public string? ResolveBeatmapFilePath(string md5)
    {
        if (CustomBeatmapsByMd5.TryGetValue(md5, out string? custom) && File.Exists(custom))
            return custom;

        if (CurrentInstall != null && BeatmapsByMd5.TryGetValue(md5, out var bm))
        {
            string full = Path.Combine(CurrentInstall.SongsDir, bm.FolderName, bm.OsuFile);
            if (File.Exists(full))
                return full;
        }
        return null;
    }

    private void RebuildGroups()
    {
        ReplayGroups = BuildGroups(Replays);
    }

    private static List<ReplayGroupEntry> BuildGroups(List<ReplayEntry> replays)
    {
        var map = new Dictionary<string, ReplayGroupEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in replays)
        {
            string k = $"{r.Mode}:{r.BeatmapMd5}";
            if (!map.TryGetValue(k, out var grp))
            {
                grp = new ReplayGroupEntry
                {
                    BeatmapMd5 = r.BeatmapMd5,
                    Mode = r.Mode,
                    Beatmap = r.Beatmap,
                    HasBeatmapFile = r.HasBeatmapFile,
                };
                map[k] = grp;
            }
            grp.Replays.Add(r);
        }

        return map.Values
            .OrderByDescending(g => g.Replays.Count)
            .ThenByDescending(g => g.HasBeatmapFile)
            .ToList();
    }

    private ReplayEntry? TryReadReplayHeader(string path)
        => TryReadReplayHeader(path, BeatmapsByMd5, md5 => ResolveBeatmapFilePath(md5) != null);

    private static ReplayEntry? TryReadReplayHeader(
        string path,
        Dictionary<string, StableBeatmapEntry> beatmapsByMd5,
        Func<string, bool> checkBeatmapExists)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096, FileOptions.SequentialScan);
            using var br = new BinaryReader(fs, Encoding.UTF8);
            byte mode = br.ReadByte();
            _ = br.ReadInt32(); // version
            string bmMd5 = ReadOsuString(br).ToLowerInvariant();
            string player = ReadOsuString(br);
            if (string.IsNullOrWhiteSpace(player)) player = "(Unknown)";
            _ = ReadOsuString(br); // replay md5
            ushort c300 = br.ReadUInt16();
            ushort c100 = br.ReadUInt16();
            ushort c50 = br.ReadUInt16();
            ushort geki = br.ReadUInt16();
            ushort katu = br.ReadUInt16();
            ushort miss = br.ReadUInt16();
            int score = br.ReadInt32();
            ushort maxCombo = br.ReadUInt16();
            _ = br.ReadByte(); // perfect
            int mods = br.ReadInt32();
            _ = ReadOsuString(br); // lifebar
            long ticks = br.ReadInt64();

            double acc;
            if (mode == 3)
            {
                int total = geki + c300 + katu + c100 + c50 + miss;
                acc = total > 0 ? (300.0 * (geki + c300) + 200.0 * katu + 100.0 * c100 + 50.0 * c50) / (300.0 * total) * 100.0 : 100.0;
            }
            else
            {
                int total = c300 + c100 + c50 + miss;
                acc = total > 0 ? (300.0 * c300 + 100.0 * c100 + 50.0 * c50) / (300.0 * total) * 100.0 : 100.0;
            }

            beatmapsByMd5.TryGetValue(bmMd5, out var bm);
            bool hasFile = checkBeatmapExists(bmMd5);

            DateTime ts = ticks > 621355968000000000L && ticks < DateTime.MaxValue.Ticks
                ? new DateTime(ticks, DateTimeKind.Utc)
                : File.GetLastWriteTimeUtc(path);

            return new ReplayEntry
            {
                FilePath = path,
                FileName = Path.GetFileName(path),
                Mode = mode,
                BeatmapMd5 = bmMd5,
                PlayerName = player,
                Score = score,
                MaxCombo = maxCombo,
                Mods = mods,
                ModsShort = FormatMods(mods),
                Accuracy = Math.Round(acc, 2),
                TimestampUtc = ts,
                Beatmap = bm,
                HasBeatmapFile = hasFile,
            };
        }
        catch
        {
            return null;
        }
    }

    public static string FormatMods(int bits)
    {
        if (bits == 0) return "NM";
        var sb = new List<string>();
        void Add(int bit, string tag) { if ((bits & (1 << bit)) != 0) sb.Add(tag); }
        Add(0, "NF");
        Add(1, "EZ");
        Add(3, "HD");
        Add(4, "HR");
        if ((bits & (1 << 9)) != 0) sb.Add("NC");
        else if ((bits & (1 << 6)) != 0) sb.Add("DT");
        Add(8, "HT");
        Add(10, "FL");
        Add(12, "SO");
        if ((bits & (1 << 14)) != 0) sb.Add("PF");
        else if ((bits & (1 << 5)) != 0) sb.Add("SD");
        Add(30, "MR");
        Add(29, "V2");
        return sb.Count > 0 ? string.Join("", sb) : "NM";
    }

    public static List<StableInstallInfo> DetectInstallations()
    {
        var candidates = new List<string>();

        // Walk parents of exe directory (e.g. F:\osu!\OsuReplayTourney\bin\... -> F:\osu!)
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 6 && dir != null; i++)
        {
            candidates.Add(dir.FullName);
            dir = dir.Parent;
        }

        // Windows Registry osu! handler
        if (OperatingSystem.IsWindows())
        {
            foreach (string sub in new[] { @"osu\shell\open\command", @"osu!\shell\open\command" })
            {
                try
                {
                    using var key = Registry.ClassesRoot.OpenSubKey(sub);
                    string? val = key?.GetValue(null)?.ToString();
                    if (!string.IsNullOrEmpty(val))
                    {
                        var m = Regex.Match(val, @"""([^""]+osu!\.exe)""", RegexOptions.IgnoreCase);
                        if (!m.Success) m = Regex.Match(val, @"([A-Za-z]:\\[^\s]+osu!\.exe)", RegexOptions.IgnoreCase);
                        if (m.Success)
                            candidates.Add(Path.GetDirectoryName(m.Groups[1].Value) ?? string.Empty);
                    }
                }
                catch { }
            }
        }

        candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "osu!"));
        foreach (char drive in new[] { 'C', 'D', 'E', 'F', 'G', 'H' })
        {
            candidates.Add($@"{drive}:\osu!");
            candidates.Add($@"{drive}:\Games\osu!");
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var found = new List<StableInstallInfo>();
        foreach (string c in candidates)
        {
            if (string.IsNullOrWhiteSpace(c)) continue;
            string norm;
            try { norm = Path.GetFullPath(c.Trim().Trim('"')); }
            catch { continue; }
            if (!seen.Add(norm)) continue;
            var info = InspectOsuPath(norm);
            if (info.Valid) found.Add(info);
        }

        return found.OrderByDescending(x => x.HasDb).ThenByDescending(x => x.SongFolderCount).ToList();
    }

    public static StableInstallInfo InspectOsuPath(string rawPath)
    {
        string norm;
        try { norm = Path.GetFullPath(rawPath.Trim().Trim('"')); }
        catch { return new StableInstallInfo { Path = rawPath, Valid = false, Reason = "Invalid path format" }; }

        if (!Directory.Exists(norm))
            return new StableInstallInfo { Path = norm, Valid = false, Reason = "Directory does not exist" };

        string beatmapDirCfg = "Songs";
        string activeSkin = string.Empty;

        try
        {
            var cfg = Directory.EnumerateFiles(norm, "osu!.*.cfg")
                .Where(f => !Path.GetFileName(f).Equals("osu!.cfg", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .FirstOrDefault();

            if (cfg != null)
            {
                foreach (string line in File.ReadLines(cfg))
                {
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line[..eq].Trim();
                    string v = line[(eq + 1)..].Trim();
                    if (k == "BeatmapDirectory" && !string.IsNullOrEmpty(v)) beatmapDirCfg = v;
                    else if (k == "Skin") activeSkin = v;
                }
            }
        }
        catch { }

        string songsDir = Path.IsPathRooted(beatmapDirCfg) ? beatmapDirCfg : Path.Combine(norm, beatmapDirCfg);
        string skinsDir = Path.Combine(norm, "Skins");
        string replaysDir = Path.Combine(norm, "Replays");
        bool hasDb = File.Exists(Path.Combine(norm, "osu!.db"));
        bool hasExe = File.Exists(Path.Combine(norm, "osu!.exe"));
        bool hasSongs = Directory.Exists(songsDir);
        bool valid = hasDb || hasSongs || hasExe;

        int SafeDirs(string d) => Directory.Exists(d) ? Directory.EnumerateDirectories(d).Count() : 0;
        int SafeOsr(string d) => Directory.Exists(d) ? Directory.EnumerateFiles(d, "*.osr").Count() : 0;

        return new StableInstallInfo
        {
            Path = norm,
            Valid = valid,
            Reason = valid ? string.Empty : "No osu!.exe, osu!.db, or Songs folder found here",
            SongsDir = songsDir,
            SkinsDir = skinsDir,
            ReplaysDir = replaysDir,
            HasDb = hasDb,
            SongFolderCount = SafeDirs(songsDir),
            SkinCount = SafeDirs(skinsDir),
            ReplayCount = SafeOsr(replaysDir) + SafeOsr(norm),
            ActiveSkinFromCfg = activeSkin,
        };
    }

    private static List<SkinEntry> BuildDefaultSkinsList()
    {
        var list = new List<SkinEntry>();
        string bundledOwc = Path.Combine(AppContext.BaseDirectory, "BundledSkins", "owc Skin Remake");
        if (Directory.Exists(bundledOwc) && File.Exists(Path.Combine(bundledOwc, "skin.ini")))
        {
            list.Add(new SkinEntry
            {
                Key = TourneyClientConfig.DefaultBundledSkinKey,
                DisplayName = "owc Skin Remake (Default)",
                FolderPath = bundledOwc,
                IsBuiltIn = true,
                HasMania = false,
            });
        }
        list.Add(new SkinEntry { Key = "__lazer_default__", DisplayName = "osu!(lazer) Argon (Built-in)", IsBuiltIn = true, HasMania = true });
        list.Add(new SkinEntry { Key = "__lazer_triangles__", DisplayName = "osu!(lazer) Triangles (Built-in)", IsBuiltIn = true, HasMania = true });
        list.Add(new SkinEntry { Key = "__lazer_classic__", DisplayName = "osu!classic (Built-in)", IsBuiltIn = true, HasMania = true });
        return list;
    }

    private static List<SkinEntry> ScanSkins(string skinsDir)
    {
        var list = BuildDefaultSkinsList();
        if (!Directory.Exists(skinsDir)) return list;

        try
        {
            foreach (string dir in Directory.EnumerateDirectories(skinsDir).OrderBy(d => Path.GetFileName(d), StringComparer.OrdinalIgnoreCase))
            {
                string folder = Path.GetFileName(dir);
                string display = folder;
                bool hasMania = false;
                string ini = Path.Combine(dir, "skin.ini");
                if (File.Exists(ini))
                {
                    try
                    {
                        string text = File.ReadAllText(ini);
                        if (text.Contains("[Mania]", StringComparison.OrdinalIgnoreCase))
                            hasMania = true;
                        var m = Regex.Match(text, @"^\s*Name\s*:\s*(.+)$", RegexOptions.Multiline | RegexOptions.IgnoreCase);
                        if (m.Success && !string.IsNullOrWhiteSpace(m.Groups[1].Value))
                            display = m.Groups[1].Value.Trim();
                    }
                    catch { }
                }

                list.Add(new SkinEntry
                {
                    Key = folder,
                    DisplayName = display,
                    FolderPath = dir,
                    IsBuiltIn = false,
                    HasMania = hasMania,
                });
            }
        }
        catch { }

        return list;
    }

    private static Dictionary<string, StableBeatmapEntry> ParseOsuDb(string dbPath)
    {
        var map = new Dictionary<string, StableBeatmapEntry>(StringComparer.OrdinalIgnoreCase);
        using var fs = new FileStream(dbPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 65536, FileOptions.SequentialScan);
        using var br = new BinaryReader(fs, Encoding.UTF8);

        int ver = br.ReadInt32();
        _ = br.ReadInt32(); // folders
        _ = br.ReadBoolean(); // unlocked
        _ = br.ReadInt64(); // unlock date
        _ = ReadOsuString(br); // player
        int count = br.ReadInt32();
        int pairBytes = ver >= 20250107 ? 10 : 14;

        for (int i = 0; i < count; i++)
        {
            if (ver < 20191106) _ = br.ReadInt32();
            string artist = ReadOsuString(br);
            string artistU = ReadOsuString(br);
            string title = ReadOsuString(br);
            string titleU = ReadOsuString(br);
            string creator = ReadOsuString(br);
            string diff = ReadOsuString(br);
            string audio = ReadOsuString(br);
            string md5 = ReadOsuString(br).ToLowerInvariant();
            string osuFile = ReadOsuString(br);
            _ = br.ReadByte(); // status
            _ = br.ReadUInt16(); // circles
            _ = br.ReadUInt16(); // sliders
            _ = br.ReadUInt16(); // spinners
            _ = br.ReadInt64(); // last mod

            float ar, cs, hp, od;
            if (ver < 20140609)
            {
                ar = br.ReadByte();
                cs = br.ReadByte();
                hp = br.ReadByte();
                od = br.ReadByte();
            }
            else
            {
                ar = br.ReadSingle();
                cs = br.ReadSingle();
                hp = br.ReadSingle();
                od = br.ReadSingle();
            }

            _ = br.ReadDouble(); // slider vel
            if (ver >= 20140609)
            {
                for (int m = 0; m < 4; m++)
                {
                    int n = br.ReadInt32();
                    if (n > 0) fs.Seek((long)n * pairBytes, SeekOrigin.Current);
                }
            }

            _ = br.ReadInt32(); // drain
            int total = br.ReadInt32();
            _ = br.ReadInt32(); // preview
            int nt = br.ReadInt32();
            if (nt > 0) fs.Seek((long)nt * 17, SeekOrigin.Current);

            int diffId = br.ReadInt32();
            int setId = br.ReadInt32();
            _ = br.ReadInt32(); // thread
            fs.Seek(4, SeekOrigin.Current); // grades
            _ = br.ReadInt16(); // local offset
            _ = br.ReadSingle(); // stack leniency
            byte mode = br.ReadByte();
            _ = ReadOsuString(br); // source
            _ = ReadOsuString(br); // tags
            _ = br.ReadInt16(); // online offset
            _ = ReadOsuString(br); // font
            _ = br.ReadBoolean(); // unplayed
            _ = br.ReadInt64(); // last played
            _ = br.ReadBoolean(); // osz2
            string folder = ReadOsuString(br);
            _ = br.ReadInt64(); // last checked
            fs.Seek(5, SeekOrigin.Current);
            if (ver < 20140609) fs.Seek(2, SeekOrigin.Current);
            _ = br.ReadInt32(); // last mod
            _ = br.ReadByte(); // mania scroll

            if (!string.IsNullOrEmpty(md5))
            {
                map[md5] = new StableBeatmapEntry
                {
                    Md5 = md5,
                    Artist = artist,
                    ArtistUnicode = string.IsNullOrEmpty(artistU) ? artist : artistU,
                    Title = title,
                    TitleUnicode = string.IsNullOrEmpty(titleU) ? title : titleU,
                    Creator = creator,
                    Difficulty = diff,
                    AudioFile = audio,
                    OsuFile = osuFile,
                    FolderName = folder,
                    Mode = mode,
                    AR = ar,
                    CS = cs,
                    OD = od,
                    HP = hp,
                    TotalTimeMs = total,
                    BeatmapId = diffId,
                    BeatmapSetId = setId,
                };
            }
        }

        return map;
    }

    private static string ReadOsuString(BinaryReader br)
    {
        byte ind = br.ReadByte();
        if (ind == 0x00) return string.Empty;
        if (ind != 0x0B) throw new InvalidDataException($"Invalid osu! string marker 0x{ind:X2}");
        int len = br.Read7BitEncodedInt();
        return len > 0 ? Encoding.UTF8.GetString(br.ReadBytes(len)) : string.Empty;
    }
}
