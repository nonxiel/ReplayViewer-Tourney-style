using System.Security.Cryptography;
using osu.Framework.Audio;
using osu.Framework.Audio.Sample;
using osu.Framework.Audio.Track;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Rendering;
using osu.Framework.Graphics.Textures;
using osu.Framework.IO.Stores;
using osu.Framework.Platform;
using osu.Game.Audio;
using osu.Game.Beatmaps;
using osu.Game.Beatmaps.Formats;
using osu.Game.Database;
using osu.Game.IO;
using osu.Game.Rulesets;
using osu.Game.Rulesets.Mania;
using osu.Game.Rulesets.Osu;
using osu.Game.Rulesets.Osu.Skinning;
using osu.Game.Scoring;
using osu.Game.Scoring.Legacy;
using osu.Game.Skinning;

namespace OsuReplayTourney;

/// <summary>
/// Loads a beatmap (.osu, audio Track, background Texture, and beatmap skin) directly
/// from an osu!stable Songs folder without importing 32,000 maps into Realm.
/// </summary>
public class StableFolderWorkingBeatmap : WorkingBeatmap
{
    private readonly string osuFilePath;
    private readonly string folderPath;
    private readonly IBeatmap beatmap;
    private readonly IStorageResourceProvider resourceProvider;
    private readonly IResourceStore<byte[]> folderStore;
    private readonly ITrackStore trackStore;
    private readonly LargeTextureStore textureStore;

    public StableFolderWorkingBeatmap(
        string osuFilePath,
        AudioManager audioManager,
        IStorageResourceProvider resourceProvider,
        IRulesetStore rulesetStore)
        : this(osuFilePath, ParseBeatmap(osuFilePath, rulesetStore), audioManager, resourceProvider)
    {
    }

    private StableFolderWorkingBeatmap(
        string osuFilePath,
        IBeatmap parsed,
        AudioManager audioManager,
        IStorageResourceProvider resourceProvider)
        : base(parsed.BeatmapInfo, audioManager)
    {
        this.osuFilePath = osuFilePath;
        this.folderPath = Path.GetDirectoryName(osuFilePath) ?? string.Empty;
        this.beatmap = parsed;
        this.resourceProvider = resourceProvider;

        var storage = new NativeStorage(folderPath);
        folderStore = new StorageBackedResourceStore(storage);
        trackStore = audioManager.GetTrackStore(folderStore);
        textureStore = new LargeTextureStore(
            resourceProvider.Renderer,
            resourceProvider.CreateTextureLoaderStore(folderStore));
    }

    private static IBeatmap ParseBeatmap(string path, IRulesetStore rulesetStore)
    {
        byte[] raw = File.ReadAllBytes(path);
        string md5 = Convert.ToHexString(MD5.HashData(raw)).ToLowerInvariant();
        using var ms = new MemoryStream(raw);
        using var reader = new LineBufferedReader(ms);
        var decoder = Decoder.GetDecoder<Beatmap>(reader);
        var bm = decoder.Decode(reader);

        bm.BeatmapInfo.MD5Hash = md5;
        bm.BeatmapInfo.Hash = md5;
        bm.BeatmapInfo.BeatmapSet = new BeatmapSetInfo();
        bm.BeatmapInfo.Length = bm.HitObjects.Count > 0 ? bm.HitObjects[^1].StartTime : 0;

        int modeId = bm.BeatmapInfo.Ruleset.OnlineID == 3 ? 3 : 0;
        bm.BeatmapInfo.Ruleset = (rulesetStore.GetRuleset(modeId) as RulesetInfo)
            ?? (modeId == 3 ? new ManiaRuleset().RulesetInfo : new OsuRuleset().RulesetInfo);

        return bm;
    }

    protected override IBeatmap GetBeatmap() => beatmap;

    public override Texture? GetBackground()
    {
        string? bg = BeatmapInfo.Metadata.BackgroundFile;
        if (string.IsNullOrWhiteSpace(bg)) return null;
        return textureStore.Get(bg);
    }

    protected override Track GetBeatmapTrack()
    {
        string? audio = BeatmapInfo.Metadata.AudioFile;
        if (!string.IsNullOrWhiteSpace(audio))
        {
            var t = trackStore.Get(audio);
            if (t != null) return t;
        }
        return GetVirtualTrack();
    }

    protected override ISkin GetSkin()
    {
        return new LegacyBeatmapSkin(BeatmapInfo, new FolderStorageResourceProvider(folderStore, resourceProvider));
    }

    public override Stream? GetStream(string storagePath) => folderStore.GetStream(storagePath);
}

/// <summary>
/// Wraps an osu!stable skin folder as a StorageResourceProvider for LegacySkin.
/// </summary>
public class FolderStorageResourceProvider : IStorageResourceProvider
{
    public IRenderer Renderer => parent.Renderer;
    public AudioManager AudioManager => parent.AudioManager;
    public IResourceStore<byte[]> Files { get; }
    public IResourceStore<byte[]> Resources => parent.Resources;
    public RealmAccess RealmAccess => parent.RealmAccess;

    private readonly IStorageResourceProvider parent;

    public FolderStorageResourceProvider(IResourceStore<byte[]> folderStore, IStorageResourceProvider parent)
    {
        Files = folderStore;
        this.parent = parent;
    }

    public IResourceStore<TextureUpload> CreateTextureLoaderStore(IResourceStore<byte[]> underlyingStore)
        => parent.CreateTextureLoaderStore(underlyingStore)!;
}

/// <summary>
/// Loads ANY osu!stable skin directly from <osuPath>\Skins\<skinName>\ using osu!(lazer)'s real LegacySkin!
/// </summary>
public class FolderLegacySkin : LegacySkin
{
    public FolderLegacySkin(string skinFolderPath, string skinDisplayName, IStorageResourceProvider resources)
        : base(
            new SkinInfo { Name = skinDisplayName },
            resources,
            new StorageBackedResourceStore(new NativeStorage(skinFolderPath)),
            "skin.ini")
    {
    }
}

/// <summary>
/// SkinProvidingContainer that allows hot-swapping the active skin live across all playfields
/// and forces OsuSkinConfiguration.CursorExpand = false so every player's cursor stays uniform.
/// </summary>
public partial class MutableSkinProvidingContainer : SkinProvidingContainer
{
    private static readonly ISkin cursorExpandOverride = new DisableCursorExpandSkin();

    public MutableSkinProvidingContainer(ISkin? initialSkin = null)
        : base(null)
    {
        SetSources(BuildSources(initialSkin));
    }

    public void SetSkin(ISkin? skin)
    {
        SetSources(BuildSources(skin));
    }

    private static ISkin[] BuildSources(ISkin? skin)
        => skin != null ? new[] { cursorExpandOverride, skin } : new[] { cursorExpandOverride };

    private sealed class DisableCursorExpandSkin : ISkin
    {
        private static readonly Bindable<bool> disabled = new(false);

        public Drawable? GetDrawableComponent(ISkinComponentLookup lookup) => null;
        public Texture? GetTexture(string componentName) => null;
        public Texture? GetTexture(string componentName, WrapMode wrapModeS, WrapMode wrapModeT) => null;
        public ISample? GetSample(ISampleInfo sampleInfo) => null;

        IBindable<TValue>? ISkin.GetConfig<TLookup, TValue>(TLookup lookup)
        {
            if (lookup is OsuSkinConfiguration cfg && cfg == OsuSkinConfiguration.CursorExpand && typeof(TValue) == typeof(bool))
                return (IBindable<TValue>)(object)disabled;
            return null;
        }
    }
}

/// <summary>
/// Uses osu!(lazer)'s official LegacyScoreDecoder to parse .osr files against our StableLibrary!
/// </summary>
public class StableLegacyScoreDecoder : LegacyScoreDecoder
{
    private readonly StableLibrary library;
    private readonly AudioManager audioManager;
    private readonly IStorageResourceProvider resourceProvider;
    private readonly IRulesetStore rulesetStore;
    private readonly Dictionary<string, WorkingBeatmap> beatmapCache = new(StringComparer.OrdinalIgnoreCase);

    public StableLegacyScoreDecoder(
        StableLibrary library,
        AudioManager audioManager,
        IStorageResourceProvider resourceProvider,
        IRulesetStore rulesetStore)
    {
        this.library = library;
        this.audioManager = audioManager;
        this.resourceProvider = resourceProvider;
        this.rulesetStore = rulesetStore;
    }

    public Score ParseFile(string osrPath, out WorkingBeatmap workingBeatmap)
    {
        using var fs = File.OpenRead(osrPath);
        var score = Parse(fs);
        workingBeatmap = GetBeatmap(score.ScoreInfo.BeatmapInfo.MD5Hash);
        return score;
    }

    protected override Ruleset GetRuleset(int rulesetId)
    {
        if (rulesetId != 0 && rulesetId != 3)
            throw new NotSupportedException($"Ruleset ID {rulesetId} is not supported (only osu!standard and osu!mania).");
        var info = rulesetStore.GetRuleset(rulesetId);
        if (info != null)
            return info.CreateInstance();
        return rulesetId == 3 ? new ManiaRuleset() : new OsuRuleset();
    }

    protected override WorkingBeatmap GetBeatmap(string md5Hash)
    {
        if (beatmapCache.TryGetValue(md5Hash, out var cached))
            return cached;

        string? osuPath = library.ResolveBeatmapFilePath(md5Hash);
        if (string.IsNullOrEmpty(osuPath))
            throw new FileNotFoundException($"Beatmap (MD5 {md5Hash}) was not found in your Songs folder. Install the beatmap or drop the .osu file.");

        var wb = new StableFolderWorkingBeatmap(osuPath, audioManager, resourceProvider, rulesetStore);
        beatmapCache[md5Hash] = wb;
        return wb;
    }
}
