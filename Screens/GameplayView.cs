using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Bindables;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Rendering;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Graphics.Textures;
using osu.Game.Beatmaps;
using osu.Game.Graphics;
using osu.Game.Graphics.Backgrounds;
using osu.Game.Graphics.Containers;
using osu.Game.Graphics.Sprites;
using osu.Game.Graphics.UserInterfaceV2;
using osu.Game.Rulesets.Objects;
using osu.Game.Rulesets.Scoring;
using osu.Game.Scoring;
using osu.Game.Screens.Play;
using osu.Game.Screens.Play.HUD;
using osu.Game.Skinning;
using osu.Game.Tournament.Screens.Gameplay.Components;
using osuTK;
using osuTK.Graphics;

namespace OsuReplayTourney.Screens;

/// <summary>
/// Authentic osu!(lazer) Replay Viewer Gameplay Screen:
/// - Real TrianglesV2 backdrop
/// - Player Avatar Header (fetches real osu! player avatars from replay usernames + LightSquare series stars)
/// - Synchronized N vs N real osu!(lazer) ReplayPlayerSlot grid (std & mania) with OWC bottom-center miss-flash usernames
/// - Single shared MasterGameplayClockContainer driving audio & all 2xN players in lockstep
/// - Real MatchScoreDisplay live Score VS bar fed directly from every player's ScoreProcessor
/// - Clean OWC-style compact bottom-right beatmap info card with full-bleed cover & crisp stats strip
/// </summary>
public partial class GameplayView : CompositeDrawable
{
    public event Action<bool, int>? OnSlotAssignRequested;
    public event Action? OnPickAnotherMapRequested;

    [Resolved]
    private IRenderer renderer { get; set; } = null!;

    private readonly StableLibrary library;
    private readonly List<ReplayPlayerSlot> redTiles = new();
    private readonly List<ReplayPlayerSlot> blueTiles = new();

    private MasterGameplayClockContainer? masterClock;
    private Container clockHost = null!;
    private Container resultOverlayHost = null!;
    private WorkingBeatmap? activeBeatmap;
    private ISkin? currentSkin;
    private int currentTeamSize;
    private bool currentIsMania;
    private double matchEndTimeMs;
    private bool resultShownForCurrentMatch;
    private string[] activeRedPlayers = Array.Empty<string>();
    private string[] activeBluePlayers = Array.Empty<string>();

    // Backdrop & Theme visuals
    private Box stageBgSolid = null!;
    private TrianglesV2 stageBgTriangles = null!;
    private Sprite stageBgMapSprite = null!;
    private Box stageBgDimBox = null!;
    private Box? centerDividerBox;
    private Box? songStatsBgBox;
    private Box? resultDimBox;

    // Header UI
    private OsuSpriteText titleText = null!;
    private TruncatingSpriteText redNameText = null!;
    private TruncatingSpriteText blueNameText = null!;
    private FillFlowContainer redAvatarsHost = null!;
    private FillFlowContainer blueAvatarsHost = null!;

    // Playfield stage & Score VS & SongBar
    private Container redGridHost = null!;
    private Container blueGridHost = null!;
    private MatchScoreDisplay scoreDisplay = null!;
    private Container songBarHost = null!;

    public bool HasMatch => activeBeatmap != null && masterClock != null;
    public bool IsPlaying => masterClock?.IsRunning == true;
    public double CurrentTimeMs => masterClock?.CurrentTime ?? 0;
    public double DurationMs => Math.Max(1000, (activeBeatmap?.BeatmapInfo.Length ?? 0) + 2500);
    public long RedTotalScore => scoreDisplay?.Team1Score.Value ?? 0;
    public long BlueTotalScore => scoreDisplay?.Team2Score.Value ?? 0;

    private double userPlaybackRate = 1.0;

    public GameplayView(StableLibrary library)
    {
        this.library = library;
        currentTeamSize = Math.Clamp(library.Config.TeamSize, 1, 6);
        RelativeSizeAxes = Axes.Both;
    }

    [BackgroundDependencyLoader]
    private void load()
    {
        InternalChildren = new Drawable[]
        {
            stageBgSolid = new Box
            {
                RelativeSizeAxes = Axes.Both,
                Colour = ThemePalette.StageBackdrop(library.Config.ThemeColorHex),
            },
            stageBgTriangles = new TrianglesV2
            {
                RelativeSizeAxes = Axes.Both,
                Colour = Color4.White.Opacity(0.04f),
                Velocity = 0.5f,
            },
            stageBgMapSprite = new Sprite
            {
                RelativeSizeAxes = Axes.Both,
                Size = Vector2.One,
                FillMode = FillMode.Fill,
                Anchor = Anchor.Centre,
                Origin = Anchor.Centre,
                Alpha = 0,
            },
            stageBgDimBox = new Box
            {
                RelativeSizeAxes = Axes.Both,
                Colour = Color4.Black,
                Alpha = 0,
            },
            clockHost = new Container
            {
                RelativeSizeAxes = Axes.Both,
                Child = BuildStageLayout(),
            },
            resultOverlayHost = new Container
            {
                RelativeSizeAxes = Axes.Both,
                Alpha = 0,
            },
        };

        RebuildEmptyGrid(currentTeamSize, false);
        PopulateHeaderPlayers();
        ApplyAppearance();
    }

    private Drawable BuildStageLayout()
    {
        return new GridContainer
        {
            RelativeSizeAxes = Axes.Both,
            RowDimensions = new[]
            {
                new Dimension(GridSizeMode.Absolute, 68),
                new Dimension(),
                new Dimension(GridSizeMode.Absolute, 78),
                new Dimension(GridSizeMode.Absolute, 74),
            },
            Content = new[]
            {
                // Row 0: Clean Player Avatar Header + Centered Title Only
                new Drawable[] { BuildMatchHeader(14f) },

                // Row 1: Edge-to-Edge Split Red (Left) | 2px Border | Blue (Right) Playfields (zero outer side gap)
                new Drawable[]
                {
                    new GridContainer
                    {
                        RelativeSizeAxes = Axes.Both,
                        ColumnDimensions = new[]
                        {
                            new Dimension(),
                            new Dimension(GridSizeMode.Absolute, 2),
                            new Dimension(),
                        },
                        Content = new[]
                        {
                            new Drawable[]
                            {
                                redGridHost = new Container { RelativeSizeAxes = Axes.Both },
                                centerDividerBox = new Box { RelativeSizeAxes = Axes.Both, Colour = ThemePalette.StageBackdrop(library.Config.ThemeColorHex) },
                                blueGridHost = new Container { RelativeSizeAxes = Axes.Both },
                            },
                        },
                    },
                },

                // Row 2: Official osu!(lazer) MatchScoreDisplay flush edge-to-edge with playfields
                new Drawable[]
                {
                    new Container
                    {
                        RelativeSizeAxes = Axes.Both,
                        Child = scoreDisplay = new MatchScoreDisplay
                        {
                            Anchor = Anchor.TopCentre,
                            Origin = Anchor.TopCentre,
                        },
                    },
                },

                // Row 3: Square Taskbar-Style Full-Width Bottom Beatmap Bar (docked edge-to-edge)
                new Drawable[]
                {
                    songBarHost = new Container
                    {
                        RelativeSizeAxes = Axes.Both,
                        Padding = new MarginPadding { Top = 4 },
                    },
                },
            },
        };
    }

    private Drawable BuildMatchHeader(float outerMargin)
    {
        return new Container
        {
            RelativeSizeAxes = Axes.Both,
            Padding = new MarginPadding { Horizontal = outerMargin, Vertical = 8 },
            Children = new Drawable[]
            {
                // LEFT: Red Player Avatar(s) + Username
                new FillFlowContainer
                {
                    AutoSizeAxes = Axes.Both,
                    Direction = FillDirection.Horizontal,
                    Spacing = new Vector2(12, 0),
                    Anchor = Anchor.CentreLeft,
                    Origin = Anchor.CentreLeft,
                    Children = new Drawable[]
                    {
                        redAvatarsHost = new FillFlowContainer
                        {
                            AutoSizeAxes = Axes.Both,
                            Direction = FillDirection.Horizontal,
                            Spacing = new Vector2(6, 0),
                            Anchor = Anchor.CentreLeft,
                            Origin = Anchor.CentreLeft,
                        },
                        redNameText = new TruncatingSpriteText
                        {
                            Anchor = Anchor.CentreLeft,
                            Origin = Anchor.CentreLeft,
                            Text = ResolveSideHeaderName(true),
                            Font = OsuFont.Torus.With(size: 22, weight: FontWeight.Bold),
                            Colour = Color4.White,
                            MaxWidth = 280,
                        },
                    },
                },

                // CENTER: Clean Title Only
                titleText = new OsuSpriteText
                {
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                    Text = library.Config.TournamentTitle,
                    Font = OsuFont.Torus.With(size: 20, weight: FontWeight.Bold),
                    Colour = Color4.White,
                },

                // RIGHT: Blue Username + Blue Player Avatar(s) (mirrored cleanly on far right)
                new FillFlowContainer
                {
                    AutoSizeAxes = Axes.Both,
                    Direction = FillDirection.Horizontal,
                    Spacing = new Vector2(12, 0),
                    Anchor = Anchor.CentreRight,
                    Origin = Anchor.CentreRight,
                    Children = new Drawable[]
                    {
                        blueNameText = new TruncatingSpriteText
                        {
                            Anchor = Anchor.CentreLeft,
                            Origin = Anchor.CentreLeft,
                            Text = ResolveSideHeaderName(false),
                            Font = OsuFont.Torus.With(size: 22, weight: FontWeight.Bold),
                            Colour = Color4.White,
                            MaxWidth = 280,
                        },
                        blueAvatarsHost = new FillFlowContainer
                        {
                            AutoSizeAxes = Axes.Both,
                            Direction = FillDirection.Horizontal,
                            Spacing = new Vector2(6, 0),
                            Anchor = Anchor.CentreLeft,
                            Origin = Anchor.CentreLeft,
                        },
                    },
                },
            },
        };
    }

    private string ResolveSideHeaderName(bool isRed)
    {
        string cfgName = isRed ? library.Config.RedTeamName : library.Config.BlueTeamName;
        string defaultCfg = isRed ? "Team Red" : "Team Blue";
        var players = isRed ? activeRedPlayers : activeBluePlayers;

        // If user explicitly customized the team name in Setup, honor it; otherwise show actual replay player name(s)!
        if (!string.IsNullOrWhiteSpace(cfgName) && !cfgName.Equals(defaultCfg, StringComparison.OrdinalIgnoreCase))
            return cfgName;

        var distinct = players.Where(p => !string.IsNullOrWhiteSpace(p) && p != "(Unknown)").Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (distinct.Length == 1) return distinct[0];
        if (distinct.Length > 1) return string.Join(" & ", distinct);
        return isRed ? "Player 1" : "Player 2";
    }

    private void PopulateHeaderPlayers()
    {
        if (redNameText == null || blueNameText == null || redAvatarsHost == null || blueAvatarsHost == null)
            return;

        redNameText.Text = ResolveSideHeaderName(true);
        blueNameText.Text = ResolveSideHeaderName(false);

        PopulateAvatarStrip(redAvatarsHost, activeRedPlayers, isRed: true);
        PopulateAvatarStrip(blueAvatarsHost, activeBluePlayers, isRed: false);
    }

    private void PopulateAvatarStrip(FillFlowContainer host, string[] players, bool isRed)
    {
        host.Clear();

        var names = players.Where(p => !string.IsNullOrWhiteSpace(p) && p != "(Unknown)").Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (names.Length == 0)
        {
            host.Add(new PlayerAvatarBadge(null, isRed, 52));
            return;
        }

        // Show up to 4 distinct player avatars cleanly scaled to fit header height
        int shown = Math.Min(names.Length, 4);
        float size = shown == 1 ? 48f : shown == 2 ? 42f : 36f;

        for (int i = 0; i < shown; i++)
        {
            string username = names[i];
            var badge = new PlayerAvatarBadge(username, isRed, size);
            host.Add(badge);

            if (renderer != null)
            {
                _ = Task.Run(async () =>
                {
                    var tex = await PlayerAvatarCache.FetchAvatarTextureAsync(username, renderer);
                    if (tex != null)
                        Schedule(() => badge.SetAvatarTexture(tex));
                });
            }
        }
    }

    public void RefreshHeaderMetadata()
    {
        if (titleText == null) return;
        titleText.Text = library.Config.TournamentTitle;
        redNameText.Text = ResolveSideHeaderName(true);
        blueNameText.Text = ResolveSideHeaderName(false);
    }

    public void ApplyAppearance()
    {
        if (stageBgSolid == null) return;

        var stageCol = ThemePalette.StageBackdrop(library.Config.ThemeColorHex);
        var statsCol = ThemePalette.StatsBar(library.Config.ThemeColorHex);
        float dimAlpha = (float)Math.Clamp(library.Config.BackgroundDimPercent / 100.0, 0.0, 1.0);

        stageBgSolid.Colour = stageCol;
        if (centerDividerBox != null) centerDividerBox.Colour = stageCol;
        if (songStatsBgBox != null) songStatsBgBox.Colour = statsCol;
        if (resultDimBox != null) resultDimBox.Alpha = dimAlpha;

        bool showMapBg = library.Config.UseMapBackground && activeBeatmap != null;
        if (showMapBg)
        {
            var bgTex = activeBeatmap!.GetBackground();
            if (bgTex != null)
            {
                stageBgMapSprite.Texture = bgTex;
                stageBgMapSprite.FillAspectRatio = (float)bgTex.DisplayWidth / Math.Max(1, bgTex.DisplayHeight);
                stageBgMapSprite.Alpha = 1;
                stageBgTriangles.Alpha = 0;
                stageBgDimBox.Alpha = dimAlpha;
                return;
            }
        }

        stageBgMapSprite.Alpha = 0;
        stageBgTriangles.Alpha = 1;
        stageBgDimBox.Alpha = 0;
    }

    public void SetTeamSize(int n)
    {
        currentTeamSize = Math.Clamp(n, 1, 6);
        if (!HasMatch)
            RebuildEmptyGrid(currentTeamSize, currentIsMania);
    }

    public void SetSkin(ISkin? skin)
    {
        currentSkin = skin;
        foreach (var t in redTiles) t.SetSkin(skin);
        foreach (var t in blueTiles) t.SetSkin(skin);
    }

    /// <summary>
    /// Loads a synchronized N vs N match into real osu!(lazer) ReplayPlayers sharing ONE MasterGameplayClockContainer!
    /// </summary>
    public void LoadMatch(
        WorkingBeatmap beatmap,
        (Score? score, string modsLabel)[] redScores,
        (Score? score, string modsLabel)[] blueScores)
    {
        UnloadMatch();

        activeBeatmap = beatmap;
        currentTeamSize = Math.Max(1, Math.Max(redScores.Length, blueScores.Length));
        currentIsMania = beatmap.BeatmapInfo.Ruleset.OnlineID == 3;
        activeRedPlayers = redScores.Where(s => s.score != null).Select(s => s.score!.ScoreInfo.User.Username).ToArray();
        activeBluePlayers = blueScores.Where(s => s.score != null).Select(s => s.score!.ScoreInfo.User.Username).ToArray();

        if (!beatmap.TrackLoaded)
            beatmap.LoadTrack();

        double firstObjTime = beatmap.Beatmap.HitObjects.Count > 0 ? beatmap.Beatmap.HitObjects[0].StartTime : 0;
        double lastObjEnd = beatmap.Beatmap.HitObjects.Count > 0
            ? beatmap.Beatmap.HitObjects.Max(h => h.GetEndTime())
            : beatmap.BeatmapInfo.Length;
        matchEndTimeMs = lastObjEnd + 1800;
        resultShownForCurrentMatch = false;
        HideResultScreen();
        double startTime = Math.Max(0, firstObjTime - 2000);

        // Wrap stage inside ONE MasterGameplayClockContainer so all 2xN players share the exact beatmap Track!
        var stage = BuildStageLayout();
        masterClock = new MasterGameplayClockContainer(beatmap, startTime)
        {
            RelativeSizeAxes = Axes.Both,
            Child = stage,
        };
        clockHost.Child = masterClock;

        PopulateHeaderPlayers();
        RebuildEmptyGrid(currentTeamSize, currentIsMania);
        BuildSongBar(beatmap);
        ApplyAppearance();

        // Load each Red & Blue ReplayPlayerSlot bound to masterClock!
        bool audioAssigned = false;
        TourneyReplayPlayer? firstPlayer = null;

        for (int i = 0; i < currentTeamSize; i++)
        {
            if (i < redScores.Length && redScores[i].score != null)
            {
                var tile = redTiles[i];
                tile.MuteAudio = audioAssigned;
                audioAssigned = true;
                tile.LoadReplay(redScores[i].score!, beatmap, masterClock, redScores[i].modsLabel);
                firstPlayer ??= tile.ActivePlayer;
            }
        }

        for (int i = 0; i < currentTeamSize; i++)
        {
            if (i < blueScores.Length && blueScores[i].score != null)
            {
                var tile = blueTiles[i];
                tile.MuteAudio = audioAssigned;
                audioAssigned = true;
                tile.LoadReplay(blueScores[i].score!, beatmap, masterClock, blueScores[i].modsLabel);
                firstPlayer ??= tile.ActivePlayer;
            }
        }

        // Bind DT/HT speed adjustments from first player to the shared master beatmap audio Track!
        if (firstPlayer != null)
            masterClock.AdjustmentsFromMods.BindAdjustments(firstPlayer.ClockAdjustmentsFromMods);

        masterClock.UserPlaybackRate.Value = userPlaybackRate;
        masterClock.Reset(startTime, true);
        masterClock.Start();
    }

    public void UnloadMatch()
    {
        if (masterClock != null)
        {
            masterClock.Stop();
            masterClock = null;
        }
        redTiles.Clear();
        blueTiles.Clear();
        activeBeatmap = null;
        activeRedPlayers = Array.Empty<string>();
        activeBluePlayers = Array.Empty<string>();
        resultShownForCurrentMatch = false;
        HideResultScreen();
        centerDividerBox = null;
        songStatsBgBox = null;
        // Dispose previous ReplayPlayers & GPU resources so switching maps stays light
        if (clockHost != null)
            clockHost.Clear(true);
    }

    public void TogglePlay()
    {
        if (masterClock == null) return;
        if (masterClock.IsRunning) masterClock.Stop();
        else masterClock.Start();
    }

    public void Restart()
    {
        if (masterClock == null || activeBeatmap == null) return;
        resultShownForCurrentMatch = false;
        HideResultScreen();
        double firstObjTime = activeBeatmap.Beatmap.HitObjects.Count > 0 ? activeBeatmap.Beatmap.HitObjects[0].StartTime : 0;
        double startTime = Math.Max(0, firstObjTime - 2000);
        masterClock.Seek(startTime);
        masterClock.Start();
    }

    public void Seek(double ms)
    {
        if (masterClock == null) return;
        double clamped = Math.Clamp(ms, 0, DurationMs);
        if (clamped < matchEndTimeMs - 500 && resultShownForCurrentMatch)
        {
            resultShownForCurrentMatch = false;
            HideResultScreen();
        }
        bool wasRunning = masterClock.IsRunning;
        masterClock.Seek(clamped);
        if (wasRunning)
            masterClock.Start();
    }

    public bool IsResultScreenVisible => resultOverlayHost != null && resultOverlayHost.Alpha > 0.05f;

    public void ToggleResultScreen()
    {
        if (!HasMatch) return;
        if (IsResultScreenVisible)
            HideResultScreen();
        else
            ShowResultScreen();
    }

    public void HideResultScreen()
    {
        if (resultOverlayHost == null) return;
        resultOverlayHost.FadeOut(200, Easing.OutQuint);
        resultOverlayHost.Clear();
    }

    public void ShowResultScreen()
    {
        if (!HasMatch || activeBeatmap == null || resultOverlayHost == null)
            return;

        var mode = library.Config.ScoringMode;
        var redResults = redTiles.Select(t => t.CaptureResult(mode)).Where(r => r != null).Cast<PlayerResultSnapshot>().ToList();
        var blueResults = blueTiles.Select(t => t.CaptureResult(mode)).Where(r => r != null).Cast<PlayerResultSnapshot>().ToList();

        long redTotal = redResults.Sum(r => r.Score);
        long blueTotal = blueResults.Sum(r => r.Score);
        long diff = Math.Abs(redTotal - blueTotal);

        string redSideName = ResolveSideHeaderName(true);
        string blueSideName = ResolveSideHeaderName(false);

        bool redWins = redTotal > blueTotal;
        bool blueWins = blueTotal > redTotal;
        string winnerHeadline = redWins
            ? $"{redSideName.ToUpperInvariant()} WINS"
            : blueWins
                ? $"{blueSideName.ToUpperInvariant()} WINS"
                : "DRAW";
        Color4 winnerColour = redWins
            ? Color4Extensions.FromHex("#FF5E7E")
            : blueWins
                ? Color4Extensions.FromHex("#4FC3FF")
                : Color4Extensions.FromHex("#FFE8AD");

        var bm = activeBeatmap;
        var meta = bm.BeatmapInfo.Metadata;
        var bgTex = bm.GetBackground();
        string scoreModeStr = mode == ScoringMode.Standardised ? "ScoreV2" : "ScoreV1";

        var bgLayers = new List<Drawable>
        {
            new Box { RelativeSizeAxes = Axes.Both, Colour = Color4Extensions.FromHex("#0F1014") },
        };
        if (bgTex != null)
        {
            bgLayers.Add(new Sprite
            {
                RelativeSizeAxes = Axes.Both,
                Size = Vector2.One,
                Texture = bgTex,
                FillMode = FillMode.Fill,
                FillAspectRatio = (float)bgTex.DisplayWidth / Math.Max(1, bgTex.DisplayHeight),
                Anchor = Anchor.Centre,
                Origin = Anchor.Centre,
                Alpha = 0.22f,
            });
        }
        bgLayers.Add(resultDimBox = new Box
        {
            RelativeSizeAxes = Axes.Both,
            Colour = Color4.Black,
            Alpha = (float)Math.Clamp(library.Config.BackgroundDimPercent / 100.0, 0.0, 1.0),
        });

        var redList = new FillFlowContainer
        {
            RelativeSizeAxes = Axes.X,
            AutoSizeAxes = Axes.Y,
            Direction = FillDirection.Vertical,
            Spacing = new Vector2(0, 8),
        };
        foreach (var r in redResults)
            redList.Add(BuildResultPlayerCard(r, currentIsMania));

        var blueList = new FillFlowContainer
        {
            RelativeSizeAxes = Axes.X,
            AutoSizeAxes = Axes.Y,
            Direction = FillDirection.Vertical,
            Spacing = new Vector2(0, 8),
        };
        foreach (var r in blueResults)
            blueList.Add(BuildResultPlayerCard(r, currentIsMania));

        var contentGrid = new GridContainer
        {
            RelativeSizeAxes = Axes.Both,
            Padding = new MarginPadding { Horizontal = 28, Vertical = 20 },
            RowDimensions = new[]
            {
                new Dimension(GridSizeMode.AutoSize),
                new Dimension(GridSizeMode.AutoSize),
                new Dimension(),
                new Dimension(GridSizeMode.Absolute, 52),
            },
            Content = new[]
            {
                // Row 0: Beatmap & Winner Header
                new Drawable[]
                {
                    new FillFlowContainer
                    {
                        RelativeSizeAxes = Axes.X,
                        AutoSizeAxes = Axes.Y,
                        Direction = FillDirection.Vertical,
                        Spacing = new Vector2(0, 4),
                        Margin = new MarginPadding { Bottom = 14 },
                        Children = new Drawable[]
                        {
                            new OsuSpriteText
                            {
                                Anchor = Anchor.TopCentre,
                                Origin = Anchor.TopCentre,
                                Text = "MATCH RESULTS",
                                Font = OsuFont.Torus.With(size: 13, weight: FontWeight.Bold),
                                Colour = Color4.White.Opacity(0.55f),
                            },
                            new OsuSpriteText
                            {
                                Anchor = Anchor.TopCentre,
                                Origin = Anchor.TopCentre,
                                Text = winnerHeadline,
                                Font = OsuFont.Torus.With(size: 34, weight: FontWeight.Bold),
                                Colour = winnerColour,
                            },
                            new TruncatingSpriteText
                            {
                                Anchor = Anchor.TopCentre,
                                Origin = Anchor.TopCentre,
                                MaxWidth = 900,
                                Text = $"{meta.Artist} - {meta.Title} [{bm.BeatmapInfo.DifficultyName}]  ·  mapped by {meta.Author.Username}",
                                Font = OsuFont.Torus.With(size: 14, weight: FontWeight.SemiBold),
                                Colour = Color4.White.Opacity(0.82f),
                            },
                        },
                    },
                },

                // Row 1: Total Team Scores Summary Bar
                new Drawable[]
                {
                    new Container
                    {
                        RelativeSizeAxes = Axes.X,
                        Height = 64,
                        Margin = new MarginPadding { Bottom = 16 },
                        Child = new GridContainer
                        {
                            RelativeSizeAxes = Axes.Both,
                            ColumnDimensions = new[]
                            {
                                new Dimension(),
                                new Dimension(GridSizeMode.Absolute, 140),
                                new Dimension(),
                            },
                            Content = new[]
                            {
                                new Drawable[]
                                {
                                    new Container
                                    {
                                        RelativeSizeAxes = Axes.Both,
                                        Children = new Drawable[]
                                        {
                                            new Box { RelativeSizeAxes = Axes.Both, Colour = Color4Extensions.FromHex("#24151B") },
                                            new Box { RelativeSizeAxes = Axes.Y, Width = 4, Colour = Color4Extensions.FromHex("#E03E52") },
                                            new FillFlowContainer
                                            {
                                                AutoSizeAxes = Axes.Both,
                                                Direction = FillDirection.Vertical,
                                                Anchor = Anchor.CentreLeft,
                                                Origin = Anchor.CentreLeft,
                                                X = 16,
                                                Children = new Drawable[]
                                                {
                                                    new OsuSpriteText
                                                    {
                                                        Text = redSideName,
                                                        Font = OsuFont.Torus.With(size: 13, weight: FontWeight.SemiBold),
                                                        Colour = Color4Extensions.FromHex("#FF8A9B"),
                                                    },
                                                    new OsuSpriteText
                                                    {
                                                        Text = $"{redTotal:N0}",
                                                        Font = OsuFont.Torus.With(size: 26, weight: FontWeight.Bold, fixedWidth: true),
                                                        Colour = Color4.White,
                                                    },
                                                },
                                            },
                                        },
                                    },
                                    new Container
                                    {
                                        RelativeSizeAxes = Axes.Both,
                                        Children = new Drawable[]
                                        {
                                            new Box { RelativeSizeAxes = Axes.Both, Colour = Color4Extensions.FromHex("#181A20") },
                                            new FillFlowContainer
                                            {
                                                AutoSizeAxes = Axes.Both,
                                                Direction = FillDirection.Vertical,
                                                Anchor = Anchor.Centre,
                                                Origin = Anchor.Centre,
                                                Children = new Drawable[]
                                                {
                                                    new OsuSpriteText
                                                    {
                                                        Anchor = Anchor.TopCentre,
                                                        Origin = Anchor.TopCentre,
                                                        Text = scoreModeStr.ToUpperInvariant(),
                                                        Font = OsuFont.Torus.With(size: 11, weight: FontWeight.Bold),
                                                        Colour = Color4.White.Opacity(0.55f),
                                                    },
                                                    new OsuSpriteText
                                                    {
                                                        Anchor = Anchor.TopCentre,
                                                        Origin = Anchor.TopCentre,
                                                        Text = diff == 0 ? "TIE" : $"+{diff:N0}",
                                                        Font = OsuFont.Torus.With(size: 16, weight: FontWeight.Bold, fixedWidth: true),
                                                        Colour = winnerColour,
                                                    },
                                                },
                                            },
                                        },
                                    },
                                    new Container
                                    {
                                        RelativeSizeAxes = Axes.Both,
                                        Children = new Drawable[]
                                        {
                                            new Box { RelativeSizeAxes = Axes.Both, Colour = Color4Extensions.FromHex("#141F2B") },
                                            new Box { RelativeSizeAxes = Axes.Y, Width = 4, Anchor = Anchor.TopRight, Origin = Anchor.TopRight, Colour = Color4Extensions.FromHex("#3FA9F5") },
                                            new FillFlowContainer
                                            {
                                                AutoSizeAxes = Axes.Both,
                                                Direction = FillDirection.Vertical,
                                                Anchor = Anchor.CentreRight,
                                                Origin = Anchor.CentreRight,
                                                X = -16,
                                                Children = new Drawable[]
                                                {
                                                    new OsuSpriteText
                                                    {
                                                        Anchor = Anchor.TopRight,
                                                        Origin = Anchor.TopRight,
                                                        Text = blueSideName,
                                                        Font = OsuFont.Torus.With(size: 13, weight: FontWeight.SemiBold),
                                                        Colour = Color4Extensions.FromHex("#7CD4FF"),
                                                    },
                                                    new OsuSpriteText
                                                    {
                                                        Anchor = Anchor.TopRight,
                                                        Origin = Anchor.TopRight,
                                                        Text = $"{blueTotal:N0}",
                                                        Font = OsuFont.Torus.With(size: 26, weight: FontWeight.Bold, fixedWidth: true),
                                                        Colour = Color4.White,
                                                    },
                                                },
                                            },
                                        },
                                    },
                                },
                            },
                        },
                    },
                },

                // Row 2: Player-by-Player Breakdown (Left Red | Right Blue)
                new Drawable[]
                {
                    new OsuScrollContainer
                    {
                        RelativeSizeAxes = Axes.Both,
                        Child = new GridContainer
                        {
                            RelativeSizeAxes = Axes.X,
                            AutoSizeAxes = Axes.Y,
                            ColumnDimensions = new[]
                            {
                                new Dimension(),
                                new Dimension(GridSizeMode.Absolute, 16),
                                new Dimension(),
                            },
                            RowDimensions = new[] { new Dimension(GridSizeMode.AutoSize) },
                            Content = new[]
                            {
                                new Drawable[] { redList, Empty(), blueList },
                            },
                        },
                    },
                },

                // Row 3: Action Buttons
                new Drawable[]
                {
                    new FillFlowContainer
                    {
                        AutoSizeAxes = Axes.Both,
                        Direction = FillDirection.Horizontal,
                        Spacing = new Vector2(12, 0),
                        Anchor = Anchor.Centre,
                        Origin = Anchor.Centre,
                        Children = new Drawable[]
                        {
                            new RoundedButton
                            {
                                Width = 170,
                                Height = 38,
                                Text = "Replay Match",
                                BackgroundColour = Color4Extensions.FromHex("#2E7D32"),
                                Action = Restart,
                            },
                            new RoundedButton
                            {
                                Width = 170,
                                Height = 38,
                                Text = "Back to Stage",
                                BackgroundColour = Color4Extensions.FromHex("#394246"),
                                Action = HideResultScreen,
                            },
                            new RoundedButton
                            {
                                Width = 190,
                                Height = 38,
                                Text = "Pick Another Map",
                                BackgroundColour = Color4Extensions.FromHex("#1462AA"),
                                Action = () =>
                                {
                                    HideResultScreen();
                                    OnPickAnotherMapRequested?.Invoke();
                                },
                            },
                        },
                    },
                },
            },
        };

        bgLayers.Add(contentGrid);
        resultOverlayHost.Children = bgLayers;
        resultOverlayHost.FadeIn(320, Easing.OutQuint);
    }

    private Drawable BuildResultPlayerCard(PlayerResultSnapshot r, bool isMania)
    {
        var avatar = new PlayerAvatarBadge(r.Username, r.IsRed, 48);
        if (renderer != null && !string.IsNullOrWhiteSpace(r.Username))
        {
            _ = Task.Run(async () =>
            {
                var tex = await PlayerAvatarCache.FetchAvatarTextureAsync(r.Username, renderer);
                if (tex != null)
                    Schedule(() => avatar.SetAvatarTexture(tex));
            });
        }

        string rankLabel = r.Rank switch
        {
            ScoreRank.XH or ScoreRank.X => "SS",
            ScoreRank.SH or ScoreRank.S => "S",
            ScoreRank.A => "A",
            ScoreRank.B => "B",
            ScoreRank.C => "C",
            _ => "D",
        };
        Color4 rankCol = r.Rank switch
        {
            ScoreRank.XH or ScoreRank.X => Color4Extensions.FromHex("#FFE8AD"),
            ScoreRank.SH or ScoreRank.S => Color4Extensions.FromHex("#FFD54F"),
            ScoreRank.A => Color4Extensions.FromHex("#66DD66"),
            ScoreRank.B => Color4Extensions.FromHex("#66CCFF"),
            ScoreRank.C => Color4Extensions.FromHex("#D077FF"),
            _ => Color4Extensions.FromHex("#FF5E7E"),
        };

        var hitsFlow = new FillFlowContainer
        {
            AutoSizeAxes = Axes.Both,
            Direction = FillDirection.Horizontal,
            Spacing = new Vector2(10, 0),
        };

        void AddHit(string lbl, int count, string hex)
        {
            hitsFlow.Add(new FillFlowContainer
            {
                AutoSizeAxes = Axes.Both,
                Direction = FillDirection.Horizontal,
                Spacing = new Vector2(3, 0),
                Children = new Drawable[]
                {
                    new OsuSpriteText
                    {
                        Text = lbl,
                        Font = OsuFont.Torus.With(size: 11, weight: FontWeight.Bold),
                        Colour = Color4Extensions.FromHex(hex),
                    },
                    new OsuSpriteText
                    {
                        Text = count.ToString(),
                        Font = OsuFont.Torus.With(size: 12, weight: FontWeight.Bold, fixedWidth: true),
                        Colour = Color4.White,
                    },
                },
            });
        }

        if (isMania)
        {
            AddHit("MAX", r.CountPerfect, "#E0E8FF");
            AddHit("300", r.CountGreat, "#FFD54F");
            AddHit("200", r.CountGood, "#66DD66");
            AddHit("100", r.CountOk, "#66CCFF");
            AddHit("50", r.CountMeh, "#D077FF");
            AddHit("MISS", r.CountMiss, "#FF4D4D");
        }
        else
        {
            AddHit("300", r.CountGreat, "#66CCFF");
            AddHit("100", r.CountOk, "#88D64C");
            AddHit("50", r.CountMeh, "#FFCC22");
            AddHit("MISS", r.CountMiss, "#FF4D4D");
        }

        return new Container
        {
            RelativeSizeAxes = Axes.X,
            Height = 76,
            Children = new Drawable[]
            {
                new Box { RelativeSizeAxes = Axes.Both, Colour = Color4Extensions.FromHex("#191B22").Opacity(0.95f) },
                new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Padding = new MarginPadding { Horizontal = 12, Vertical = 10 },
                    Children = new Drawable[]
                    {
                        new FillFlowContainer
                        {
                            AutoSizeAxes = Axes.Both,
                            Direction = FillDirection.Horizontal,
                            Spacing = new Vector2(12, 0),
                            Anchor = Anchor.CentreLeft,
                            Origin = Anchor.CentreLeft,
                            Children = new Drawable[]
                            {
                                avatar,
                                new FillFlowContainer
                                {
                                    AutoSizeAxes = Axes.Both,
                                    Direction = FillDirection.Vertical,
                                    Spacing = new Vector2(0, 4),
                                    Anchor = Anchor.CentreLeft,
                                    Origin = Anchor.CentreLeft,
                                    Children = new Drawable[]
                                    {
                                        new FillFlowContainer
                                        {
                                            AutoSizeAxes = Axes.Both,
                                            Direction = FillDirection.Horizontal,
                                            Spacing = new Vector2(8, 0),
                                            Children = new Drawable[]
                                            {
                                                new OsuSpriteText
                                                {
                                                    Text = r.Username,
                                                    Font = OsuFont.Torus.With(size: 18, weight: FontWeight.Bold),
                                                    Colour = r.IsRed ? Color4Extensions.FromHex("#FF8A9B") : Color4Extensions.FromHex("#7CD4FF"),
                                                },
                                                new OsuSpriteText
                                                {
                                                    Anchor = Anchor.CentreLeft,
                                                    Origin = Anchor.CentreLeft,
                                                    Text = r.ModsLabel == "NM" ? string.Empty : r.ModsLabel,
                                                    Font = OsuFont.Torus.With(size: 12, weight: FontWeight.Bold),
                                                    Colour = Color4Extensions.FromHex("#FFE8AD"),
                                                },
                                            },
                                        },
                                        hitsFlow,
                                    },
                                },
                            },
                        },
                        new FillFlowContainer
                        {
                            AutoSizeAxes = Axes.Both,
                            Direction = FillDirection.Horizontal,
                            Spacing = new Vector2(14, 0),
                            Anchor = Anchor.CentreRight,
                            Origin = Anchor.CentreRight,
                            Children = new Drawable[]
                            {
                                new FillFlowContainer
                                {
                                    AutoSizeAxes = Axes.Both,
                                    Direction = FillDirection.Vertical,
                                    Anchor = Anchor.CentreLeft,
                                    Origin = Anchor.CentreLeft,
                                    Children = new Drawable[]
                                    {
                                        new OsuSpriteText
                                        {
                                            Anchor = Anchor.TopRight,
                                            Origin = Anchor.TopRight,
                                            Text = $"{r.Score:N0}",
                                            Font = OsuFont.Torus.With(size: 20, weight: FontWeight.Bold, fixedWidth: true),
                                            Colour = Color4.White,
                                        },
                                        new OsuSpriteText
                                        {
                                            Anchor = Anchor.TopRight,
                                            Origin = Anchor.TopRight,
                                            Text = $"{r.Accuracy:0.00}%   ·   {r.MaxCombo}x",
                                            Font = OsuFont.Torus.With(size: 12, weight: FontWeight.SemiBold, fixedWidth: true),
                                            Colour = Color4.White.Opacity(0.75f),
                                        },
                                    },
                                },
                                new OsuSpriteText
                                {
                                    Anchor = Anchor.CentreLeft,
                                    Origin = Anchor.CentreLeft,
                                    Text = rankLabel,
                                    Font = OsuFont.Torus.With(size: 28, weight: FontWeight.Bold),
                                    Colour = rankCol,
                                },
                            },
                        },
                    },
                },
            },
        };
    }

    public void SetPlaybackRate(double rate)
    {
        userPlaybackRate = Math.Clamp(rate, 0.25, 2.0);
        if (masterClock != null)
            masterClock.UserPlaybackRate.Value = userPlaybackRate;
    }

    private void RebuildEmptyGrid(int teamSize, bool isMania)
    {
        if (redGridHost == null || blueGridHost == null) return;
        redTiles.Clear();
        blueTiles.Clear();

        redGridHost.Child = BuildTeamGrid(true, teamSize, isMania, redTiles);
        blueGridHost.Child = BuildTeamGrid(false, teamSize, isMania, blueTiles);
    }

    private Drawable BuildTeamGrid(bool isRed, int teamSize, bool isMania, List<ReplayPlayerSlot> outList)
    {
        int cols, rows;
        if (teamSize == 1) { cols = 1; rows = 1; }
        else if (isMania)
        {
            cols = teamSize <= 3 ? teamSize : (int)Math.Ceiling(teamSize / 2.0);
            rows = teamSize <= 3 ? 1 : 2;
        }
        else
        {
            if (teamSize == 2) { cols = 1; rows = 2; }
            else if (teamSize <= 4) { cols = 2; rows = 2; }
            else { cols = 3; rows = 2; }
        }

        var content = new Drawable[rows][];
        int idx = 0;
        for (int r = 0; r < rows; r++)
        {
            content[r] = new Drawable[cols];
            for (int c = 0; c < cols; c++)
            {
                if (idx < teamSize)
                {
                    var slot = new ReplayPlayerSlot(isRed, idx, currentSkin)
                    {
                        RequestAssign = (redFlag, slotIdx) => OnSlotAssignRequested?.Invoke(redFlag, slotIdx),
                    };
                    outList.Add(slot);
                    content[r][c] = new Container
                    {
                        RelativeSizeAxes = Axes.Both,
                        Padding = new MarginPadding
                        {
                            Top = r > 0 ? 1 : 0,
                            Bottom = r < rows - 1 ? 1 : 0,
                            Left = c > 0 ? 1 : 0,
                            Right = c < cols - 1 ? 1 : 0,
                        },
                        Child = slot,
                    };
                    idx++;
                }
                else
                {
                    content[r][c] = Empty();
                }
            }
        }

        return new GridContainer
        {
            RelativeSizeAxes = Axes.Both,
            Content = content,
        };
    }

    private void BuildSongBar(WorkingBeatmap bm)
    {
        if (songBarHost == null) return;
        var diff = bm.BeatmapInfo.Difficulty;
        var meta = bm.BeatmapInfo.Metadata;
        bool isMania = bm.BeatmapInfo.Ruleset.OnlineID == 3;
        double bpm = bm.Beatmap.ControlPointInfo.BPMMinimum > 0 ? Math.Round(bm.Beatmap.ControlPointInfo.BPMMaximum) : 120;
        var lenSpan = TimeSpan.FromMilliseconds(Math.Max(0, bm.BeatmapInfo.Length));
        string lenStr = $"{(int)lenSpan.TotalMinutes:00}:{lenSpan.Seconds:00}";

        // Top banner: full-bleed beatmap cover + dark gradient scrim + Artist/Title & Mapper/Difficulty
        var bgTex = bm.GetBackground();
        var coverChildren = new List<Drawable>
        {
            new Box { RelativeSizeAxes = Axes.Both, Colour = Color4Extensions.FromHex("#111215") },
        };
        if (bgTex != null)
        {
            float texAspect = (float)bgTex.DisplayWidth / Math.Max(1, bgTex.DisplayHeight);
            coverChildren.Add(new Sprite
            {
                RelativeSizeAxes = Axes.Both,
                Size = Vector2.One,
                Texture = bgTex,
                FillMode = FillMode.Fill,
                FillAspectRatio = texAspect,
                Anchor = Anchor.Centre,
                Origin = Anchor.Centre,
                Alpha = 0.48f,
            });
        }
        coverChildren.Add(new Box
        {
            RelativeSizeAxes = Axes.Both,
            Colour = Color4.Black.Opacity(0.62f),
        });
        coverChildren.Add(new Container
        {
            RelativeSizeAxes = Axes.Both,
            Padding = new MarginPadding { Horizontal = 14, Vertical = 4 },
            Child = new FillFlowContainer
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Direction = FillDirection.Vertical,
                Spacing = new Vector2(0, 1),
                Anchor = Anchor.CentreLeft,
                Origin = Anchor.CentreLeft,
                Children = new Drawable[]
                {
                    new TruncatingSpriteText
                    {
                        RelativeSizeAxes = Axes.X,
                        Text = $"{meta.Artist} - {meta.Title}",
                        Font = OsuFont.Torus.With(size: 15, weight: FontWeight.Bold),
                        Colour = Color4.White,
                    },
                    new FillFlowContainer
                    {
                        AutoSizeAxes = Axes.Both,
                        Direction = FillDirection.Horizontal,
                        Spacing = new Vector2(16, 0),
                        Children = new Drawable[]
                        {
                            MakeMetaPair("mapper", meta.Author.Username, Color4.White),
                            MakeMetaPair("difficulty", bm.BeatmapInfo.DifficultyName, Color4Extensions.FromHex("#FFE8AD")),
                        },
                    },
                },
            },
        });

        // Bottom strip: compact OWC-style stats (CS / AR / OD on left, Length / BPM on right)
        var leftStats = new FillFlowContainer
        {
            AutoSizeAxes = Axes.Both,
            Direction = FillDirection.Horizontal,
            Spacing = new Vector2(8, 0),
            Anchor = Anchor.CentreLeft,
            Origin = Anchor.CentreLeft,
        };

        void AddStat(FillFlowContainer target, string label, string val, bool addSlash = false)
        {
            if (addSlash)
            {
                target.Add(new OsuSpriteText
                {
                    Text = "/",
                    Font = OsuFont.Torus.With(size: 11, weight: FontWeight.SemiBold),
                    Colour = Color4.White.Opacity(0.30f),
                    Anchor = Anchor.CentreLeft,
                    Origin = Anchor.CentreLeft,
                });
            }
            target.Add(new FillFlowContainer
            {
                AutoSizeAxes = Axes.Both,
                Direction = FillDirection.Horizontal,
                Spacing = new Vector2(4, 0),
                Anchor = Anchor.CentreLeft,
                Origin = Anchor.CentreLeft,
                Children = new Drawable[]
                {
                    new OsuSpriteText
                    {
                        Text = label,
                        Font = OsuFont.Torus.With(size: 11, weight: FontWeight.SemiBold),
                        Colour = Color4.White.Opacity(0.58f),
                        Anchor = Anchor.CentreLeft,
                        Origin = Anchor.CentreLeft,
                    },
                    new OsuSpriteText
                    {
                        Text = val,
                        Font = OsuFont.Torus.With(size: 12, weight: FontWeight.Bold, fixedWidth: true),
                        Colour = Color4.White,
                        Anchor = Anchor.CentreLeft,
                        Origin = Anchor.CentreLeft,
                    },
                },
            });
        }

        if (isMania)
        {
            AddStat(leftStats, "KEYS", $"{(int)Math.Round(diff.CircleSize)}K");
            AddStat(leftStats, "OD", $"{diff.OverallDifficulty:0.#}", addSlash: true);
            AddStat(leftStats, "HP", $"{diff.DrainRate:0.#}", addSlash: true);
        }
        else
        {
            AddStat(leftStats, "CS", $"{diff.CircleSize:0.#}");
            AddStat(leftStats, "AR", $"{diff.ApproachRate:0.#}", addSlash: true);
            AddStat(leftStats, "OD", $"{diff.OverallDifficulty:0.#}", addSlash: true);
        }

        var rightStats = new FillFlowContainer
        {
            AutoSizeAxes = Axes.Both,
            Direction = FillDirection.Horizontal,
            Spacing = new Vector2(14, 0),
            Anchor = Anchor.CentreRight,
            Origin = Anchor.CentreRight,
        };
        AddStat(rightStats, "Length", lenStr);
        AddStat(rightStats, "BPM", $"{bpm:0}");

        // Square taskbar-style full-width beatmap info bar docked edge-to-edge at bottom
        songBarHost.Child = new Container
        {
            RelativeSizeAxes = Axes.Both,
            Masking = true,
            CornerRadius = 0,
            Child = new GridContainer
            {
                RelativeSizeAxes = Axes.Both,
                RowDimensions = new[]
                {
                    new Dimension(),
                    new Dimension(GridSizeMode.Absolute, 26),
                },
                Content = new[]
                {
                    new Drawable[]
                    {
                        new Container
                        {
                            RelativeSizeAxes = Axes.Both,
                            Masking = true,
                            Children = coverChildren,
                        },
                    },
                    new Drawable[]
                    {
                        new Container
                        {
                            RelativeSizeAxes = Axes.Both,
                            Children = new Drawable[]
                            {
                                songStatsBgBox = new Box { RelativeSizeAxes = Axes.Both, Colour = ThemePalette.StatsBar(library.Config.ThemeColorHex) },
                                new Container
                                {
                                    RelativeSizeAxes = Axes.Both,
                                    Padding = new MarginPadding { Horizontal = 14 },
                                    Children = new Drawable[] { leftStats, rightStats },
                                },
                            },
                        },
                    },
                },
            },
        };
    }

    private static Drawable MakeMetaPair(string label, string value, Color4 valueColour)
    {
        return new FillFlowContainer
        {
            AutoSizeAxes = Axes.Both,
            Direction = FillDirection.Horizontal,
            Spacing = new Vector2(4, 0),
            Children = new Drawable[]
            {
                new OsuSpriteText
                {
                    Text = label,
                    Font = OsuFont.Torus.With(size: 11),
                    Colour = Color4.White.Opacity(0.60f),
                    Anchor = Anchor.BottomLeft,
                    Origin = Anchor.BottomLeft,
                },
                new TruncatingSpriteText
                {
                    Text = value,
                    Font = OsuFont.Torus.With(size: 12, weight: FontWeight.Bold),
                    Colour = valueColour,
                    MaxWidth = 175,
                    Anchor = Anchor.BottomLeft,
                    Origin = Anchor.BottomLeft,
                },
            },
        };
    }

    /// <summary>
    /// Rounded player avatar frame in the MatchHeader with team-colored border and async osu! avatar fade-in.
    /// </summary>
    private partial class PlayerAvatarBadge : CompositeDrawable
    {
        private readonly Sprite avatarSprite;
        private readonly OsuSpriteText fallbackInitial;

        public PlayerAvatarBadge(string? username, bool isRed, float size)
        {
            Size = new Vector2(size);
            Masking = true;
            CornerRadius = 7;
            BorderThickness = 2.5f;
            BorderColour = isRed ? Color4Extensions.FromHex("#E03E52") : Color4Extensions.FromHex("#3FA9F5");

            string initial = !string.IsNullOrWhiteSpace(username) ? username.Trim()[0].ToString().ToUpperInvariant() : "?";

            InternalChildren = new Drawable[]
            {
                new Box
                {
                    RelativeSizeAxes = Axes.Both,
                    Colour = isRed ? Color4Extensions.FromHex("#2E151B") : Color4Extensions.FromHex("#152432"),
                },
                fallbackInitial = new OsuSpriteText
                {
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                    Text = initial,
                    Font = OsuFont.Torus.With(size: size * 0.45f, weight: FontWeight.Bold),
                    Colour = Color4.White.Opacity(0.75f),
                },
                avatarSprite = new Sprite
                {
                    RelativeSizeAxes = Axes.Both,
                    Size = Vector2.One,
                    FillMode = FillMode.Fill,
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                    Alpha = 0,
                },
            };
        }

        public void SetAvatarTexture(Texture texture)
        {
            avatarSprite.Texture = texture;
            avatarSprite.FillAspectRatio = (float)texture.DisplayWidth / Math.Max(1, texture.DisplayHeight);
            avatarSprite.FadeIn(220, Easing.OutQuint);
            fallbackInitial.FadeOut(150);
        }
    }

    protected override void Update()
    {
        base.Update();
        if (!HasMatch || scoreDisplay == null)
            return;

        var mode = library.Config.ScoringMode;
        long redSum = 0;
        long blueSum = 0;

        for (int i = 0; i < redTiles.Count; i++)
            redSum += redTiles[i].UpdateAndReadLiveScore(mode);

        for (int i = 0; i < blueTiles.Count; i++)
            blueSum += blueTiles[i].UpdateAndReadLiveScore(mode);

        scoreDisplay.Team1Score.Value = redSum;
        scoreDisplay.Team2Score.Value = blueSum;

        if (!resultShownForCurrentMatch && matchEndTimeMs > 0 && CurrentTimeMs >= matchEndTimeMs)
        {
            resultShownForCurrentMatch = true;
            masterClock?.Stop();
            ShowResultScreen();
        }
    }
}
