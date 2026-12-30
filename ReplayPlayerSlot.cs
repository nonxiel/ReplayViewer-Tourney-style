using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Bindables;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Input.Events;
using osu.Framework.Timing;
using osu.Game.Beatmaps;
using osu.Game.Graphics;
using osu.Game.Graphics.Sprites;
using osu.Game.Graphics.UserInterface;
using osu.Game.Rulesets;
using osu.Game.Rulesets.Mods;
using osu.Game.Rulesets.Objects;
using osu.Game.Rulesets.Scoring;
using osu.Game.Scoring;
using osu.Game.Screens;
using osu.Game.Screens.Play;
using osu.Game.Screens.Play.Leaderboards;
using osu.Game.Skinning;
using osuTK;
using osuTK.Graphics;

namespace OsuReplayTourney;

/// <summary>
/// Slave IFrameBasedClock + IAdjustableClock wrapper around MasterGameplayClockContainer.
/// Mirrors osu!(lazer)'s SpectatorPlayerClock: satisfies FramedBeatmapClock's IAdjustableClock requirement
/// while making child Reset()/Stop()/Seek(0) calls no-ops so players never disrupt the shared Master clock!
/// </summary>
public class ReadOnlySlaveClock : IFrameBasedClock, IAdjustableClock
{
    private readonly IFrameBasedClock source;

    public ReadOnlySlaveClock(IFrameBasedClock source) => this.source = source;

    public double CurrentTime => source.CurrentTime;
    public double Rate { get => source.Rate; set { } }
    public bool IsRunning => source.IsRunning;
    public double ElapsedFrameTime => source.ElapsedFrameTime;
    public double FramesPerSecond => source.FramesPerSecond;
    public void ProcessFrame() { }
    public void Reset() { }
    public void Start() { }
    public void Stop() { }
    public bool Seek(double position) => true;
    public void ResetSpeedAdjustments() { }
}

/// <summary>
/// A real osu!(lazer) ReplayPlayer locked to an external MasterGameplayClockContainer
/// so N vs N playfields stay 100% synchronized and expose live ScoreV1/ScoreV2 via ScoreProcessor.
/// </summary>
public partial class TourneyReplayPlayer : ReplayPlayer
{
    public event Action? OnPlayerMiss;

    private readonly Score initialScore;
    private readonly IFrameBasedClock sharedClock;
    private readonly ReadOnlySlaveClock slaveClock;
    private readonly AudioAdjustments clockAdjustmentsFromMods = new();
    private int cachedObjectCount;

    public IAggregateAudioAdjustment ClockAdjustmentsFromMods => clockAdjustmentsFromMods;

    [Cached(typeof(IGameplayLeaderboardProvider))]
    private readonly EmptyGameplayLeaderboardProvider emptyLeaderboard = new();

    public TourneyReplayPlayer(Score score, IFrameBasedClock sharedClock)
        : base(score, new PlayerConfiguration
        {
            AllowPause = false,
            ShowResults = false,
            AllowRestart = false,
            AllowUserInteraction = false,
            AllowSkipping = false,
            AutomaticallySkipIntro = false,
            ShowLeaderboard = false,
            ShowFailingOverlay = false,
        })
    {
        this.initialScore = score;
        this.sharedClock = sharedClock;
        this.slaveClock = new ReadOnlySlaveClock(sharedClock);
    }

    [BackgroundDependencyLoader]
    private void load()
    {
        if (!LoadedBeatmapSuccessfully)
            return;

        cachedObjectCount = Math.Max(1, GameplayState?.Beatmap?.HitObjects?.Count ?? initialScore.ScoreInfo?.BeatmapInfo?.TotalObjectCount ?? 1);
        ScoreProcessor.ApplyNewJudgementsWhenFailed = true;
        ScoreProcessor.NewJudgement += onNewJudgement;
        HUDOverlay?.HoldToQuit?.Expire();
        ReplayOverlay?.Expire();
    }

    private void onNewJudgement(osu.Game.Rulesets.Judgements.JudgementResult result)
    {
        if (result.Type == HitResult.Miss || result.Type == HitResult.LargeTickMiss)
            OnPlayerMiss?.Invoke();
    }

    protected override GameplayClockContainer CreateGameplayClockContainer(WorkingBeatmap beatmap, double gameplayStart)
    {
        var gcc = new GameplayClockContainer(slaveClock, applyOffsets: false, requireDecoupling: false);
        clockAdjustmentsFromMods.BindAdjustments(gcc.AdjustmentsFromMods);
        return gcc;
    }

    protected override void Update()
    {
        if (sharedClock.IsRunning)
            GameplayClockContainer?.Start();
        else
            GameplayClockContainer?.Stop();

        base.Update();
    }

    protected override bool CheckModsAllowFailure() => false;

    protected override void PerformFail()
    {
        var info = Score?.ScoreInfo ?? initialScore.ScoreInfo;
        if (info != null)
            ScoreProcessor?.FailScore(info);
    }

    public long GetLiveScore(ScoringMode mode)
    {
        if (!IsLoaded || ScoreProcessor == null)
            return 0;

        long standardised = ScoreProcessor.TotalScore.Value;
        if (mode == ScoringMode.Standardised)
            return standardised;

        int rulesetId = Score?.ScoreInfo?.Ruleset?.OnlineID ?? initialScore.ScoreInfo?.Ruleset?.OnlineID ?? 0;
        if (rulesetId == 3)
            return standardised; // osu!mania Classic is already 1,000,000 max

        int objCount = cachedObjectCount > 0
            ? cachedObjectCount
            : Math.Max(1, Score?.ScoreInfo?.BeatmapInfo?.TotalObjectCount ?? 1);
        double ratio = Math.Max(0, standardised) / 1_000_000.0;
        double estClassicMax = Math.Max(1_000_000.0, 300.0 * objCount + 36.0 * objCount * objCount);
        return (long)Math.Round(ratio * ratio * estClassicMax);
    }

    public double GetLiveAccuracy() => (!IsLoaded || ScoreProcessor == null) ? 100.0 : ScoreProcessor.Accuracy.Value * 100.0;
    public int GetLiveCombo() => (!IsLoaded || ScoreProcessor == null) ? 0 : ScoreProcessor.Combo.Value;
    public int GetHighestCombo() => (!IsLoaded || ScoreProcessor == null) ? (initialScore.ScoreInfo?.MaxCombo ?? 0) : Math.Max(ScoreProcessor.HighestCombo.Value, ScoreProcessor.Combo.Value);
    public int GetMissCount() => (!IsLoaded || ScoreProcessor == null) ? 0 : (ScoreProcessor.Statistics.TryGetValue(HitResult.Miss, out int m) ? m : 0);

    public PlayerResultSnapshot CaptureResult(ScoringMode mode, bool isRed, string modsLabel)
    {
        var info = Score?.ScoreInfo ?? initialScore.ScoreInfo;
        string username = info?.User?.Username ?? "(Unknown)";
        long liveScore = GetLiveScore(mode);

        // Read live judgement counts from ScoreProcessor (or fallback to .osr ScoreInfo if player wasn't played through)
        int maxCount = 0, great = 0, good = 0, ok = 0, meh = 0, miss = 0;
        double acc = 100.0;
        int maxCombo = 0;
        ScoreRank rank = ScoreRank.D;

        if (IsLoaded && ScoreProcessor != null && ScoreProcessor.Statistics.Values.Sum() > 0)
        {
            var st = ScoreProcessor.Statistics;
            st.TryGetValue(HitResult.Perfect, out maxCount);
            st.TryGetValue(HitResult.Great, out great);
            st.TryGetValue(HitResult.Good, out good);
            st.TryGetValue(HitResult.Ok, out ok);
            st.TryGetValue(HitResult.Meh, out meh);
            st.TryGetValue(HitResult.Miss, out miss);
            acc = ScoreProcessor.Accuracy.Value * 100.0;
            maxCombo = Math.Max(ScoreProcessor.HighestCombo.Value, ScoreProcessor.Combo.Value);
            rank = ScoreProcessor.Rank.Value;
        }
        else if (info != null)
        {
            var st = info.Statistics;
            st.TryGetValue(HitResult.Perfect, out maxCount);
            st.TryGetValue(HitResult.Great, out great);
            st.TryGetValue(HitResult.Good, out good);
            st.TryGetValue(HitResult.Ok, out ok);
            st.TryGetValue(HitResult.Meh, out meh);
            st.TryGetValue(HitResult.Miss, out miss);
            acc = info.Accuracy * 100.0;
            maxCombo = info.MaxCombo;
            rank = info.Rank;
            if (liveScore == 0)
                liveScore = mode == ScoringMode.Classic && info.LegacyTotalScore.HasValue ? info.LegacyTotalScore.Value : info.TotalScore;
        }

        return new PlayerResultSnapshot
        {
            IsRed = isRed,
            Username = username,
            ModsLabel = string.IsNullOrWhiteSpace(modsLabel) ? "NM" : modsLabel,
            Score = liveScore,
            Accuracy = acc,
            MaxCombo = maxCombo,
            Rank = rank,
            CountPerfect = maxCount,
            CountGreat = great,
            CountGood = good,
            CountOk = ok,
            CountMeh = meh,
            CountMiss = miss,
        };
    }
}

public class PlayerResultSnapshot
{
    public bool IsRed { get; init; }
    public string Username { get; init; } = string.Empty;
    public string ModsLabel { get; init; } = "NM";
    public long Score { get; init; }
    public double Accuracy { get; init; }
    public int MaxCombo { get; init; }
    public ScoreRank Rank { get; init; }
    public int CountPerfect { get; init; }
    public int CountGreat { get; init; }
    public int CountGood { get; init; }
    public int CountOk { get; init; }
    public int CountMeh { get; init; }
    public int CountMiss { get; init; }
}

/// <summary>
/// One player tile in the synchronized N vs N tournament grid.
/// Isolates Ruleset / Beatmap / Mods per player (supporting Freemod!) and supports live Skin swapping.
/// </summary>
public partial class ReplayPlayerSlot : CompositeDrawable
{
    public readonly bool IsRedTeam;
    public readonly int SlotIndex;
    public Action<bool, int>? RequestAssign;

    public TourneyReplayPlayer? ActivePlayer { get; private set; }
    public Score? LoadedScore { get; private set; }
    public string LoadedModsLabel { get; private set; } = "NM";

    private readonly AudioContainer audioContainer;
    private readonly BindableDouble volumeAdjustment = new(0);
    private readonly MutableSkinProvidingContainer skinContainer;
    private readonly DrawSizePreservingFillContainer gameplayContent;
    private readonly Container emptyPlaceholder;
    private readonly Container bottomNameplate;
    private readonly OsuSpriteText nameText;
    private readonly OsuSpriteText modsBadgeText;
    private readonly LoadingLayer loadingLayer;
    private readonly Color4 normalNameColour;
    private int lastObservedMissCount;

    public bool MuteAudio
    {
        get => volumeAdjustment.Value <= 0.001;
        set => volumeAdjustment.Value = value ? 0.0 : 1.0;
    }

    public ReplayPlayerSlot(bool isRedTeam, int slotIndex, ISkin? initialSkin)
    {
        IsRedTeam = isRedTeam;
        SlotIndex = slotIndex;
        RelativeSizeAxes = Axes.Both;
        Masking = true;

        normalNameColour = isRedTeam ? Color4Extensions.FromHex("#FF8A9B") : Color4Extensions.FromHex("#7CD4FF");

        InternalChildren = new Drawable[]
        {
            new Box
            {
                RelativeSizeAxes = Axes.Both,
                Colour = Color4Extensions.FromHex("#0A0A0D"),
            },
            audioContainer = new AudioContainer
            {
                RelativeSizeAxes = Axes.Both,
                Child = skinContainer = new MutableSkinProvidingContainer(initialSkin)
                {
                    RelativeSizeAxes = Axes.Both,
                    Child = gameplayContent = new DrawSizePreservingFillContainer
                    {
                        RelativeSizeAxes = Axes.Both,
                        TargetDrawSize = new Vector2(1366, 768),
                    },
                },
            },
            emptyPlaceholder = new EmptySlotButton(isRedTeam, slotIndex, () => RequestAssign?.Invoke(isRedTeam, slotIndex))
            {
                RelativeSizeAxes = Axes.Both,
            },
            // Bottom-right italicized username (no drop shadow) with miss scale-up & red flash
            bottomNameplate = new Container
            {
                AutoSizeAxes = Axes.Both,
                Anchor = Anchor.BottomRight,
                Origin = Anchor.BottomRight,
                X = -14,
                Y = -12,
                Alpha = 0,
                Child = new FillFlowContainer
                {
                    AutoSizeAxes = Axes.Both,
                    Direction = FillDirection.Horizontal,
                    Spacing = new Vector2(8, 0),
                    Anchor = Anchor.BottomRight,
                    Origin = Anchor.BottomRight,
                    Children = new Drawable[]
                    {
                        modsBadgeText = new OsuSpriteText
                        {
                            Anchor = Anchor.BottomLeft,
                            Origin = Anchor.BottomLeft,
                            Y = -3,
                            Font = OsuFont.Torus.With(size: 12, weight: FontWeight.Bold),
                            Colour = Color4Extensions.FromHex("#FFE8AD").Opacity(0.9f),
                        },
                        new Container
                        {
                            AutoSizeAxes = Axes.Both,
                            Anchor = Anchor.BottomLeft,
                            Origin = Anchor.BottomLeft,
                            Child = nameText = new OsuSpriteText
                            {
                                Anchor = Anchor.BottomRight,
                                Origin = Anchor.BottomRight,
                                Font = OsuFont.Torus.With(size: 24, weight: FontWeight.Bold),
                                Shear = new Vector2(0.18f, 0),
                                Colour = normalNameColour,
                            },
                        },
                    },
                },
            },
            loadingLayer = new LoadingLayer(true),
        };

        audioContainer.AddAdjustment(AdjustableProperty.Volume, volumeAdjustment);
    }

    public void SetSkin(ISkin? skin) => skinContainer.SetSkin(skin);

    public void LoadReplay(Score score, WorkingBeatmap workingBeatmap, IFrameBasedClock sharedClock, string modsLabel)
    {
        ClearReplay();

        LoadedScore = score;
        LoadedModsLabel = string.IsNullOrWhiteSpace(modsLabel) ? "NM" : modsLabel;
        lastObservedMissCount = 0;
        emptyPlaceholder.Hide();
        loadingLayer.Show();

        string playerName = score.ScoreInfo.User.Username;
        nameText.Text = playerName;
        nameText.Colour = normalNameColour;
        nameText.Scale = Vector2.One;
        modsBadgeText.Text = modsLabel == "NM" ? string.Empty : modsLabel;
        bottomNameplate.Show();

        var player = new TourneyReplayPlayer(score, sharedClock);
        player.OnPlayerMiss += () => Schedule(TriggerMissFlash);
        ActivePlayer = player;

        var stack = new OsuScreenStack
        {
            RelativeSizeAxes = Axes.Both,
        };

        gameplayContent.Child = new PlayerIsolationContainer(workingBeatmap, score.ScoreInfo.Ruleset, score.ScoreInfo.Mods)
        {
            RelativeSizeAxes = Axes.Both,
            Child = stack,
        };

        stack.Push(player);
        Schedule(() => loadingLayer.Hide());
    }

    private void TriggerMissFlash()
    {
        nameText.ClearTransforms();

        nameText
            .ScaleTo(1.32f, 140, Easing.OutCubic)
            .Then(120)
            .ScaleTo(1.0f, 650, Easing.OutQuad);

        nameText
            .FadeColour(Color4Extensions.FromHex("#FF2424"), 90, Easing.OutQuad)
            .Then(180)
            .FadeColour(normalNameColour, 700, Easing.OutCubic);
    }

    public PlayerResultSnapshot? CaptureResult(ScoringMode mode)
    {
        if (ActivePlayer == null) return null;
        return ActivePlayer.CaptureResult(mode, IsRedTeam, LoadedModsLabel);
    }

    public void ClearReplay()
    {
        ActivePlayer = null;
        LoadedScore = null;
        lastObservedMissCount = 0;
        gameplayContent.Clear();
        bottomNameplate.Hide();
        loadingLayer.Hide();
        emptyPlaceholder.Show();
    }

    public long UpdateAndReadLiveScore(ScoringMode mode)
    {
        if (ActivePlayer == null)
            return 0;

        // Also detect miss increments safely even on fast seek/frame jumps
        if (ActivePlayer.IsLoaded)
        {
            int misses = ActivePlayer.GetMissCount();
            if (misses > lastObservedMissCount)
                TriggerMissFlash();
            lastObservedMissCount = misses;
        }

        return ActivePlayer.GetLiveScore(mode);
    }

    // Prevent individual ReplayPlayer tiles from stealing global clicks/keys
    public override bool PropagatePositionalInputSubTree => ActivePlayer == null;
    public override bool PropagateNonPositionalInputSubTree => false;

    private partial class EmptySlotButton : ClickableContainer
    {
        private readonly Box hoverBg;

        public EmptySlotButton(bool isRed, int index, Action onClick)
        {
            Action = onClick;
            Color4 col = isRed ? Color4Extensions.FromHex("#AA1414") : Color4Extensions.FromHex("#1462AA");
            Children = new Drawable[]
            {
                hoverBg = new Box
                {
                    RelativeSizeAxes = Axes.Both,
                    Colour = col.Opacity(0.10f),
                },
                new FillFlowContainer
                {
                    AutoSizeAxes = Axes.Both,
                    Direction = FillDirection.Vertical,
                    Spacing = new Vector2(0, 6),
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                    Children = new Drawable[]
                    {
                        new OsuSpriteText
                        {
                            Anchor = Anchor.TopCentre,
                            Origin = Anchor.TopCentre,
                            Text = $"{(isRed ? "TEAM RED" : "TEAM BLUE")}  #{index + 1}",
                            Font = OsuFont.Torus.With(size: 18, weight: FontWeight.Bold),
                            Colour = isRed ? Color4Extensions.FromHex("#FF7A7A") : Color4Extensions.FromHex("#66CCFF"),
                        },
                        new OsuSpriteText
                        {
                            Anchor = Anchor.TopCentre,
                            Origin = Anchor.TopCentre,
                            Text = "Click to pick replay or drop .osr onto window",
                            Font = OsuFont.Torus.With(size: 13),
                            Colour = Color4.White.Opacity(0.55f),
                        },
                    },
                },
            };
        }

        protected override bool OnHover(HoverEvent e)
        {
            hoverBg.FadeTo(0.24f, 150);
            return base.OnHover(e);
        }

        protected override void OnHoverLost(HoverLostEvent e)
        {
            hoverBg.FadeTo(0.10f, 150);
            base.OnHoverLost(e);
        }
    }

    /// <summary>
    /// Exact PlayerArea.PlayerIsolationContainer pattern from osu.Game so each player has isolated Beatmap / Ruleset / Mods.
    /// </summary>
    private partial class PlayerIsolationContainer : Container
    {
        [Cached]
        [Cached(typeof(IBindable<RulesetInfo>))]
        private readonly Bindable<RulesetInfo> ruleset = new();

        [Cached]
        [Cached(typeof(IBindable<WorkingBeatmap>))]
        private readonly Bindable<WorkingBeatmap> beatmap = new();

        [Cached]
        [Cached(typeof(IBindable<IReadOnlyList<Mod>>))]
        private readonly Bindable<IReadOnlyList<Mod>> mods = new();

        public PlayerIsolationContainer(WorkingBeatmap workingBeatmap, RulesetInfo rulesetInfo, IReadOnlyList<Mod> modList)
        {
            beatmap.Value = workingBeatmap;
            ruleset.Value = rulesetInfo;
            mods.Value = modList;
        }

        protected override IReadOnlyDependencyContainer CreateChildDependencies(IReadOnlyDependencyContainer parent)
        {
            var deps = new DependencyContainer(base.CreateChildDependencies(parent));
            deps.CacheAs(ruleset.BeginLease(false));
            deps.CacheAs(beatmap.BeginLease(false));
            deps.CacheAs(mods.BeginLease(false));
            return deps;
        }
    }
}
