using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Bindables;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Input.Events;
using osu.Framework.Platform;
using osu.Game;
using osu.Game.Beatmaps;
using osu.Game.Configuration;
using osu.Game.Database;
using osu.Game.Graphics;
using osu.Game.Graphics.Containers;
using osu.Game.Graphics.Sprites;
using osu.Game.Graphics.UserInterface;
using osu.Game.Graphics.UserInterfaceV2;
using osu.Game.Overlays;
using osu.Game.Rulesets.Scoring;
using osu.Game.Scoring;
using osu.Game.Skinning;
using OsuReplayTourney.Screens;
using osuTK;
using osuTK.Graphics;
using osuTK.Input;

namespace OsuReplayTourney;

/// <summary>
/// Native osu!(lazer) Replay Tournament Client (OsuGameBase subclass).
/// Uses real osu!(lazer) GPU rendering, real Torus font, real TournamentSceneManager 3-column layout,
/// real ReplayPlayer + OsuRuleset/ManiaRuleset gameplay, real LegacySkin loading, and real MatchScoreDisplay!
/// </summary>
public partial class ReplayTourneyGame : OsuGameBase
{
    private const float SIDEBAR_WIDTH = 200f;

    [Cached]
    private readonly OverlayColourProvider colourProvider = new(OverlayColourScheme.Blue);

    [Cached(typeof(IDialogOverlay))]
    private readonly DialogOverlay dialogOverlay = new();

    [Cached]
    private readonly MusicController musicController = new();

    private StableLibrary library = null!;
    private ISkin? currentSkin;

    private Container leftSidebar = null!;
    private Box leftSidebarBg = null!;
    private Container rightControlPanel = null!;
    private Box rightControlPanelBg = null!;
    private Container screenHost = null!;
    private GridContainer mainGrid = null!;

    private SetupView setupView = null!;
    private ReplaysView replaysView = null!;
    private SkinsView skinsView = null!;
    private GameplayView gameplayView = null!;

    private readonly Dictionary<string, RoundedButton> navButtons = new();
    private string activeScreenKey = "setup";
    private bool obsCleanMode;
    private string? loadedSkinKey;

    // Right ControlPanel dynamic controls
    private OsuSpriteText timeReadout = null!;
    private RoundedSliderBar<double> timelineSlider = null!;
    private bool updatingSliderFromClock;
    private CompactLazerButton playPauseBtn = null!;
    private TruncatingSpriteText cpSkinLabel = null!;
    private CompactLazerButton cpScoreV2Btn = null!;
    private CompactLazerButton cpScoreV1Btn = null!;
    private CompactLazerButton cpMapBgBtn = null!;
    private OsuSpriteText cpDimLabel = null!;
    private BindableDouble cpDimBindable = null!;
    private int lastTimeSec = -1;
    private int lastDurSec = -1;
    private bool? lastPlayingState;
    private readonly List<CompactLazerButton> cpTeamBtns = new();
    private readonly BindableDouble masterVolBindable = new(0.5) { MinValue = 0, MaxValue = 1 };

    private readonly bool selfTestMode;
    private readonly bool captureReadmeMode;

    public ReplayTourneyGame(bool selfTestMode = false, bool captureReadmeMode = false)
    {
        this.selfTestMode = selfTestMode;
        this.captureReadmeMode = captureReadmeMode;
    }

    public override void SetHost(GameHost host)
    {
        base.SetHost(host);
        if (host.Window != null)
        {
            host.Window.Title = "ReplayViewer (tourney style)";
            host.Window.CursorState = CursorState.Default;
            host.Window.DragDrop += path => HandleDroppedFiles(path);
        }
    }

    [BackgroundDependencyLoader]
    private void load()
    {
        library = new StableLibrary();
        masterVolBindable.Value = Math.Clamp(library.Config.MasterVolume, 0, 1);

        Add(musicController);
        Add(dialogOverlay);

        currentSkin = BuildSkinForKey(library.Config.SkinName);

        setupView = new SetupView(library);
        replaysView = new ReplaysView(library);
        skinsView = new SkinsView(library);
        gameplayView = new GameplayView(library);
        gameplayView.SetSkin(currentSkin);

        WireEvents();

        Add(mainGrid = new GridContainer
        {
            RelativeSizeAxes = Axes.Both,
            ColumnDimensions = new[]
            {
                new Dimension(GridSizeMode.Absolute, SIDEBAR_WIDTH),
                new Dimension(),
                new Dimension(GridSizeMode.Absolute, SIDEBAR_WIDTH),
            },
            Content = new[]
            {
                new Drawable[]
                {
                    leftSidebar = BuildLeftSidebar(),
                    screenHost = new Container
                    {
                        RelativeSizeAxes = Axes.Both,
                        Masking = true,
                        Children = new Drawable[]
                        {
                            setupView,
                            replaysView,
                            skinsView,
                            gameplayView,
                        },
                    },
                    rightControlPanel = BuildRightControlPanel(),
                },
            },
        });

        masterVolBindable.BindValueChanged(v =>
        {
            Audio.Volume.Value = v.NewValue;
            library.Config.MasterVolume = v.NewValue;
        }, true);

        ApplyAppearance();

        // Always start on Setup screen (especially first open when osu! path isn't configured yet!)
        SwitchScreen("setup");
    }

    protected override void LoadComplete()
    {
        base.LoadComplete();
        // Keep normal OS cursor visible like osu.Game.Tournament!
        GlobalCursorDisplay.MenuCursor.Alpha = 0;

        if (selfTestMode)
            Scheduler.AddDelayed(RunAutomatedSelfTest, 800);
        else if (captureReadmeMode)
            Scheduler.AddDelayed(RunReadmeCapture, 800);
    }

    private void RunReadmeCapture()
    {
        string logFile = Path.Combine(AppContext.BaseDirectory, "selftest.log");
        var lines = new List<string>();
        void Log(string m) { lines.Add($"[{DateTime.Now:HH:mm:ss.fff}] {m}"); File.WriteAllLines(logFile, lines); }

        try
        {
            library.Config.ThemeColorHex = "#1C1D22";
            library.Config.UseMapBackground = false;
            library.Config.BackgroundDimPercent = 80;
            library.Config.SkinName = TourneyClientConfig.DefaultBundledSkinKey;
            ApplyAppearance();

            var detected = StableLibrary.DetectInstallations();
            if (detected.Count == 0) { Log("FAIL: no install"); Host.Exit(); return; }
            library.LoadInstall(detected[0].Path, save: false);
            library.Config.SkinName = TourneyClientConfig.DefaultBundledSkinKey;

            currentSkin = BuildSkinForKey(TourneyClientConfig.DefaultBundledSkinKey);
            gameplayView.SetSkin(currentSkin);
            skinsView.RebuildList();
            replaysView.RebuildGroups();
            UpdateControlPanelLabels();
            UpdateNavButtons();

            // Strictly ONLY xiel35, worst hr player, mcy4 on Jea - snows ~Soshite Kiseki~ [Last Regrets]
            var grp = library.ReplayGroups.FirstOrDefault(g => g.Mode == 0 && g.HasBeatmapFile && g.BeatmapMd5.Equals("29fda25b007ad58c290b16c4db42ee1d", StringComparison.OrdinalIgnoreCase));
            if (grp == null) { Log("FAIL: snows map group not found"); Host.Exit(); return; }

            var whp = grp.Replays.First(r => r.PlayerName.Equals("worst hr player", StringComparison.OrdinalIgnoreCase));
            var mcy = grp.Replays.First(r => r.PlayerName.Equals("mcy4", StringComparison.OrdinalIgnoreCase));
            var xiels = grp.Replays.Where(r => r.PlayerName.Equals("Xiel35", StringComparison.OrdinalIgnoreCase)).ToList();

            var plans = new (string name, ReplayEntry?[] red, ReplayEntry?[] blue, bool captureResults)[]
            {
                ("1v1", new ReplayEntry?[] { whp }, new ReplayEntry?[] { mcy }, true),
                ("2v2", new ReplayEntry?[] { whp, xiels[0] }, new ReplayEntry?[] { mcy, xiels[1] }, false),
                ("3v3", new ReplayEntry?[] { whp, xiels[0], xiels[2] }, new ReplayEntry?[] { mcy, xiels[1], xiels[3 % xiels.Count] }, false),
                ("4v4", new ReplayEntry?[] { whp, xiels[0], xiels[2], mcy }, new ReplayEntry?[] { mcy, xiels[1], xiels[3 % xiels.Count], whp }, false),
            };

            void RunStep(int idx)
            {
                if (idx >= plans.Length)
                {
                    Log("CAPTURE_DONE");
                    Schedule(() => Host.Exit());
                    return;
                }

                var (name, red, blue, doResults) = plans[idx];
                library.Config.TeamSize = red.Length;
                library.Config.ScoringMode = ScoringMode.Standardised;
                replaysView.SetTeamSize(red.Length);
                UpdateControlPanelLabels();
                HandleLaunchMatch(red, blue);
                Log($"Launched {name} (snows)");

                Scheduler.AddDelayed(() =>
                {
                    gameplayView.Seek(40000);
                    if (!gameplayView.IsPlaying) gameplayView.TogglePlay();
                }, 1400);

                Scheduler.AddDelayed(() =>
                {
                    Host.TakeScreenshotAsync().ContinueWith(t =>
                    {
                        if (t.IsCompletedSuccessfully && t.Result != null)
                        {
                            using var img = t.Result;
                            string outP = Path.Combine(AppContext.BaseDirectory, $"selftest_std_{name}.png");
                            using var fs = File.Create(outP);
                            SixLabors.ImageSharp.ImageExtensions.SaveAsPng(img, fs);
                            Log($"Saved {outP}");
                        }

                        if (doResults)
                        {
                            Schedule(() =>
                            {
                                gameplayView.ShowResultScreen();
                                Scheduler.AddDelayed(() =>
                                {
                                    Host.TakeScreenshotAsync().ContinueWith(rt =>
                                    {
                                        if (rt.IsCompletedSuccessfully && rt.Result != null)
                                        {
                                            using var rimg = rt.Result;
                                            string rout = Path.Combine(AppContext.BaseDirectory, "selftest_results.png");
                                            using var rfs = File.Create(rout);
                                            SixLabors.ImageSharp.ImageExtensions.SaveAsPng(rimg, rfs);
                                            Log($"Saved {rout}");
                                        }
                                        Schedule(() => RunStep(idx + 1));
                                    });
                                }, 600);
                            });
                        }
                        else
                        {
                            Schedule(() => RunStep(idx + 1));
                        }
                    });
                }, 4600);
            }

            RunStep(0);
        }
        catch (Exception ex)
        {
            Log($"CAPTURE_EXCEPTION: {ex}");
            Host.Exit();
        }
    }

    private void RunAutomatedSelfTest()
    {
        string logFile = Path.Combine(AppContext.BaseDirectory, "selftest.log");
        var lines = new List<string>();
        void Log(string m)
        {
            lines.Add($"[{DateTime.Now:HH:mm:ss.fff}] {m}");
            File.WriteAllLines(logFile, lines);
        }

        try
        {
            // Capture First-Run Setup screen using default Gray theme
            library.Config.ThemeColorHex = "#1C1D22";
            library.Config.UseMapBackground = false;
            library.Config.BackgroundDimPercent = 80;
            ApplyAppearance();

            Scheduler.AddDelayed(() =>
            {
                Host.TakeScreenshotAsync().ContinueWith(t =>
                {
                    if (t.IsCompletedSuccessfully && t.Result != null)
                    {
                        using var img = t.Result;
                        string outP = Path.Combine(AppContext.BaseDirectory, "selftest_setup.png");
                        using var fs = File.Create(outP);
                        SixLabors.ImageSharp.ImageExtensions.SaveAsPng(img, fs);
                        Log($"Saved SETUP screenshot: {outP}");
                    }
                });
            }, 150);

            var detected = StableLibrary.DetectInstallations();
            Log($"Detected installs: {detected.Count} (first={detected.FirstOrDefault()?.Path})");
            if (detected.Count == 0) { Log("FAIL: no osu! install detected"); Host.Exit(); return; }

            var inst = library.LoadInstall(detected[0].Path, save: false);
            Log($"Loaded {inst.Path}: beatmaps={library.BeatmapsByMd5.Count}, skins={library.Skins.Count}, replays={library.Replays.Count}, autoSkin={library.Config.SkinName}");

            currentSkin = BuildSkinForKey(library.Config.SkinName);
            gameplayView.SetSkin(currentSkin);
            skinsView.RebuildList();
            replaysView.RebuildGroups();
            UpdateControlPanelLabels();
            UpdateNavButtons();
            Log($"Loaded initial skin: {library.Config.SkinName} -> {currentSkin?.GetType().Name}");

            // Find multi-replay std group with distinct players (>= 4 replays)
            var stdGrp = library.ReplayGroups
                .Where(g => g.Mode == 0 && g.HasBeatmapFile && g.Replays.Count >= 4)
                .OrderByDescending(g => g.Replays.Select(r => r.PlayerName).Distinct(StringComparer.OrdinalIgnoreCase).Count())
                .ThenByDescending(g => g.Replays.Count)
                .FirstOrDefault();
            if (stdGrp == null) { Log("FAIL: no std multi-replay group"); Host.Exit(); return; }

            var redStd = new ReplayEntry?[] { stdGrp.Replays[0], stdGrp.Replays[2] };
            var blueStd = new ReplayEntry?[] { stdGrp.Replays[1], stdGrp.Replays[3] };
            // Start in ScoreV1 / Classic before loading to explicitly test the Classic-during-async-load path!
            library.Config.ScoringMode = ScoringMode.Classic;
            HandleLaunchMatch(redStd, blueStd);
            Log($"Launched STD 2v2 (ScoreV1): {stdGrp.Beatmap?.Title} [{stdGrp.Beatmap?.Difficulty}]");

            // Seek to 25s (well inside gameplay) and let real ReplayPlayers run
            Scheduler.AddDelayed(() =>
            {
                gameplayView.Seek(25000);
                if (!gameplayView.IsPlaying) gameplayView.TogglePlay();
                Log("Seeked STD 2v2 to 25000ms");
            }, 1500);

            Scheduler.AddDelayed(() =>
            {
                Log($"STD 2v2 live ScoreV1: Red={gameplayView.RedTotalScore:N0} Blue={gameplayView.BlueTotalScore:N0} time={gameplayView.CurrentTimeMs:0}ms playing={gameplayView.IsPlaying}");
                library.Config.ScoringMode = ScoringMode.Standardised;
                gameplayView.RefreshHeaderMetadata();
                UpdateControlPanelLabels();
            }, 3500);

            Scheduler.AddDelayed(() =>
            {
                Log($"STD 2v2 live ScoreV2: Red={gameplayView.RedTotalScore:N0} Blue={gameplayView.BlueTotalScore:N0} time={gameplayView.CurrentTimeMs:0}ms playing={gameplayView.IsPlaying}");
                Host.TakeScreenshotAsync().ContinueWith(t =>
                {
                    if (t.IsCompletedSuccessfully && t.Result != null)
                    {
                        using var img = t.Result;
                        string outP = Path.Combine(AppContext.BaseDirectory, "selftest_std_2v2.png");
                        using var fs = File.Create(outP);
                        SixLabors.ImageSharp.ImageExtensions.SaveAsPng(img, fs);
                        Log($"Saved STD 2v2 screenshot: {outP}");
                    }

                    // Verify STD Match Result Screen!
                    Schedule(() =>
                    {
                        gameplayView.ShowResultScreen();
                        Scheduler.AddDelayed(() =>
                        {
                            Host.TakeScreenshotAsync().ContinueWith(rt =>
                            {
                                if (rt.IsCompletedSuccessfully && rt.Result != null)
                                {
                                    using var rimg = rt.Result;
                                    string rout = Path.Combine(AppContext.BaseDirectory, "selftest_results.png");
                                    using var rfs = File.Create(rout);
                                    SixLabors.ImageSharp.ImageExtensions.SaveAsPng(rimg, rfs);
                                    Log($"Saved STD RESULTS screenshot: {rout}");
                                }
                                Log("SELF_TEST_PASSED");
                                Schedule(() => Host.Exit());
                            });
                        }, 600);
                    });
                });

                // Verify async replay refresh works off UI thread
                _ = library.RefreshReplaysAsync().ContinueWith(rt =>
                {
                    Log($"Async RefreshReplaysAsync completed: {rt.Result} replays");
                });
            }, 4700);
        }
        catch (Exception ex)
        {
            Log($"SELF_TEST_EXCEPTION: {ex}");
            Host.Exit();
        }
    }

    private void WireEvents()
    {
        setupView.OnOsuPathSelected += osuPath =>
        {
            library.LoadInstall(osuPath, save: true);
            currentSkin = BuildSkinForKey(library.Config.SkinName);
            gameplayView.SetSkin(currentSkin);
            skinsView.RebuildList();
            replaysView.RebuildGroups();
            setupView.RefreshDisplays();
            UpdateControlPanelLabels();
            UpdateNavButtons();
        };

        setupView.OnOpenSkinsRequested += () => SwitchScreen("skins");
        setupView.OnOpenReplaysRequested += () => SwitchScreen("replays");
        setupView.OnTeamSizeChanged += n =>
        {
            replaysView.SetTeamSize(n);
            gameplayView.SetTeamSize(n);
            UpdateControlPanelLabels();
        };
        setupView.OnScoringModeChanged += _ =>
        {
            gameplayView.RefreshHeaderMetadata();
            UpdateControlPanelLabels();
        };
        setupView.OnMetadataChanged += () => gameplayView.RefreshHeaderMetadata();
        setupView.OnReplaysChanged += () => replaysView.RebuildGroups();
        setupView.OnAppearanceChanged += ApplyAppearance;

        skinsView.OnSkinChosen += skinEntry =>
        {
            library.Config.SkinName = skinEntry.Key;
            library.SaveConfig();
            currentSkin = BuildSkinForKey(skinEntry.Key);
            gameplayView.SetSkin(currentSkin);
            setupView.RefreshDisplays();
            UpdateControlPanelLabels();
        };

        replaysView.OnTeamSizeChanged += n =>
        {
            gameplayView.SetTeamSize(n);
            UpdateControlPanelLabels();
        };

        replaysView.OnLaunchMatch += HandleLaunchMatch;

        gameplayView.OnSlotAssignRequested += (isRed, idx) =>
        {
            replaysView.SetFocusSlot(isRed, idx);
            SwitchScreen("replays");
        };
        gameplayView.OnPickAnotherMapRequested += () => SwitchScreen("replays");
    }

    private void HandleLaunchMatch(ReplayEntry?[] redSlots, ReplayEntry?[] blueSlots)
    {
        try
        {
            var decoder = new StableLegacyScoreDecoder(library, Audio, SkinManager, RulesetStore);
            WorkingBeatmap? primaryBeatmap = null;

            var redDecoded = new (Score? score, string modsLabel)[redSlots.Length];
            var blueDecoded = new (Score? score, string modsLabel)[blueSlots.Length];

            for (int i = 0; i < redSlots.Length; i++)
            {
                var r = redSlots[i];
                if (r == null) continue;
                var sc = decoder.ParseFile(r.FilePath, out var wb);
                primaryBeatmap ??= wb;
                redDecoded[i] = (sc, r.ModsShort);
            }

            for (int i = 0; i < blueSlots.Length; i++)
            {
                var r = blueSlots[i];
                if (r == null) continue;
                var sc = decoder.ParseFile(r.FilePath, out var wb);
                primaryBeatmap ??= wb;
                blueDecoded[i] = (sc, r.ModsShort);
            }

            if (primaryBeatmap == null)
            {
                replaysView.SetError("No valid replay could be decoded.");
                return;
            }

            gameplayView.LoadMatch(primaryBeatmap, redDecoded, blueDecoded);
            SwitchScreen("gameplay");
        }
        catch (Exception ex)
        {
            replaysView.SetError(ex.Message);
        }
    }

    private ISkin? BuildSkinForKey(string key)
    {
        if (currentSkin != null && string.Equals(loadedSkinKey, key, StringComparison.OrdinalIgnoreCase))
            return currentSkin;

        ISkin? skin = null;
        try
        {
            if (key == TourneyClientConfig.DefaultBundledSkinKey)
            {
                var bundled = library.Skins.FirstOrDefault(s => s.Key == TourneyClientConfig.DefaultBundledSkinKey);
                if (bundled != null && Directory.Exists(bundled.FolderPath))
                    skin = new FolderLegacySkin(bundled.FolderPath, bundled.DisplayName, SkinManager);
            }
            else if (key == "__lazer_default__") skin = new ArgonSkin(SkinManager);
            else if (key == "__lazer_triangles__") skin = new TrianglesSkin(SkinManager);
            else if (key == "__lazer_classic__") skin = new DefaultLegacySkin(SkinManager);
            else
            {
                var entry = library.Skins.FirstOrDefault(s => !s.IsBuiltIn && s.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
                if (entry != null && Directory.Exists(entry.FolderPath))
                    skin = new FolderLegacySkin(entry.FolderPath, entry.DisplayName, SkinManager);
            }
        }
        catch { }

        skin ??= new ArgonSkin(SkinManager);
        loadedSkinKey = key;
        return skin;
    }

    private void ApplyAppearance()
    {
        double dimFrac = Math.Clamp(library.Config.BackgroundDimPercent / 100.0, 0.0, 1.0);
        try
        {
            LocalConfig.SetValue(OsuSetting.DimLevel, dimFrac);
            LocalConfig.SetValue(OsuSetting.AutoCursorSize, false);
        }
        catch { }

        if (rightControlPanelBg != null)
            rightControlPanelBg.Colour = ThemePalette.IsDarkDefault(library.Config.ThemeColorHex)
                ? Color4Extensions.FromHex("#363636")
                : ThemePalette.ChromePanel(library.Config.ThemeColorHex);

        if (leftSidebarBg != null)
            leftSidebarBg.Colour = ThemePalette.IsDarkDefault(library.Config.ThemeColorHex)
                ? Color4.Black
                : ThemePalette.Scale(ThemePalette.StageBackdrop(library.Config.ThemeColorHex), 0.72f);

        gameplayView?.ApplyAppearance();
        setupView?.RefreshAppearanceControls();
        UpdateControlPanelLabels();
    }

    private Container BuildLeftSidebar()
    {
        var flow = new FillFlowContainer
        {
            RelativeSizeAxes = Axes.Both,
            Direction = FillDirection.Vertical,
            Padding = new MarginPadding(6),
            Spacing = new Vector2(0, 6),
        };

        flow.Add(new Container
        {
            RelativeSizeAxes = Axes.X,
            Height = 46,
            Child = new FillFlowContainer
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
                        Text = "ReplayViewer",
                        Font = OsuFont.Torus.With(size: 18, weight: FontWeight.Bold),
                        Colour = Color4.White,
                    },
                    new OsuSpriteText
                    {
                        Anchor = Anchor.TopCentre,
                        Origin = Anchor.TopCentre,
                        Text = "TOURNEY STYLE",
                        Font = OsuFont.Torus.With(size: 10, weight: FontWeight.SemiBold),
                        Colour = colourProvider.Highlight1,
                    },
                },
            },
        });

        void AddScreenBtn(string key, string label, bool sepAfter = false)
        {
            var btn = new RoundedButton
            {
                RelativeSizeAxes = Axes.X,
                Height = 38,
                Text = label,
                Action = () => SwitchScreen(key),
            };
            navButtons[key] = btn;
            flow.Add(btn);
            if (sepAfter)
            {
                flow.Add(new Box
                {
                    RelativeSizeAxes = Axes.X,
                    Height = 1,
                    Colour = Color4.White.Opacity(0.18f),
                    Margin = new MarginPadding { Vertical = 3 },
                });
            }
        }

        AddScreenBtn("setup", "Setup", sepAfter: true);
        AddScreenBtn("replays", "Replays & Roster (R)");
        AddScreenBtn("skins", "Skin Selector (S)", sepAfter: true);
        AddScreenBtn("gameplay", "Gameplay (G)");

        return new Container
        {
            RelativeSizeAxes = Axes.Both,
            Children = new Drawable[]
            {
                leftSidebarBg = new Box { RelativeSizeAxes = Axes.Both, Colour = Color4.Black },
                flow,
            },
        };
    }

    private Container BuildRightControlPanel()
    {
        var flow = new FillFlowContainer
        {
            RelativeSizeAxes = Axes.X,
            AutoSizeAxes = Axes.Y,
            Direction = FillDirection.Vertical,
            Padding = new MarginPadding(8),
            Spacing = new Vector2(0, 8),
        };

        flow.Add(new OsuSpriteText
        {
            Anchor = Anchor.TopCentre,
            Origin = Anchor.TopCentre,
            Text = "Control Panel",
            Font = OsuFont.Torus.With(size: 20, weight: FontWeight.Bold),
            Colour = Color4.White,
            Margin = new MarginPadding { Bottom = 2 },
        });

        // Playback Section
        var timelineBindable = new BindableDouble(0) { MinValue = 0, MaxValue = 1 };
        timelineSlider = new RoundedSliderBar<double>
        {
            RelativeSizeAxes = Axes.X,
            Height = 20,
            Current = timelineBindable,
        };
        timelineBindable.BindValueChanged(e =>
        {
            if (updatingSliderFromClock || !gameplayView.HasMatch) return;
            gameplayView.Seek(e.NewValue * gameplayView.DurationMs);
        });

        flow.Add(MakeCpCard("Playback", new Drawable[]
        {
            timeReadout = new OsuSpriteText
            {
                Text = "0:00 / 0:00",
                Font = OsuFont.Torus.With(size: 13, weight: FontWeight.SemiBold, fixedWidth: true),
                Colour = Color4.White,
            },
            timelineSlider,
            new GridContainer
            {
                RelativeSizeAxes = Axes.X,
                Height = 30,
                ColumnDimensions = new[] { new Dimension(), new Dimension(GridSizeMode.Absolute, 4), new Dimension(GridSizeMode.Absolute, 58) },
                Content = new[]
                {
                    new Drawable[]
                    {
                        playPauseBtn = new CompactLazerButton("Play / Pause", colourProvider.Colour3, () => gameplayView.TogglePlay()),
                        Empty(),
                        new CompactLazerButton("Reset", Color4Extensions.FromHex("#455055"), () => gameplayView.Restart()),
                    },
                },
            },
            new GridContainer
            {
                RelativeSizeAxes = Axes.X,
                Height = 26,
                ColumnDimensions = new[] { new Dimension(), new Dimension(GridSizeMode.Absolute, 4), new Dimension() },
                Content = new[]
                {
                    new Drawable[]
                    {
                        new CompactLazerButton("-5s", Color4Extensions.FromHex("#394246"), () => gameplayView.Seek(gameplayView.CurrentTimeMs - 5000)),
                        Empty(),
                        new CompactLazerButton("+5s", Color4Extensions.FromHex("#394246"), () => gameplayView.Seek(gameplayView.CurrentTimeMs + 5000)),
                    },
                },
            },
            new OsuSpriteText
            {
                Text = "Volume",
                Font = OsuFont.Torus.With(size: 11),
                Colour = Color4.White.Opacity(0.7f),
                Margin = new MarginPadding { Top = 2 },
            },
            new RoundedSliderBar<double>
            {
                RelativeSizeAxes = Axes.X,
                Height = 18,
                Current = masterVolBindable,
            },
        }));

        // Speed quick buttons
        flow.Add(MakeCpCard("Speed", new Drawable[]
        {
            new GridContainer
            {
                RelativeSizeAxes = Axes.X,
                Height = 26,
                ColumnDimensions = new[] { new Dimension(), new Dimension(GridSizeMode.Absolute, 3), new Dimension(), new Dimension(GridSizeMode.Absolute, 3), new Dimension() },
                Content = new[]
                {
                    new Drawable[]
                    {
                        new CompactLazerButton("0.75x", Color4Extensions.FromHex("#394246"), () => gameplayView.SetPlaybackRate(0.75)),
                        Empty(),
                        new CompactLazerButton("1.0x", Color4Extensions.FromHex("#394246"), () => gameplayView.SetPlaybackRate(1.0)),
                        Empty(),
                        new CompactLazerButton("1.5x", Color4Extensions.FromHex("#394246"), () => gameplayView.SetPlaybackRate(1.5)),
                    },
                },
            },
        }));

        // Team Size 1v1 - 4v4
        cpTeamBtns.Clear();
        var sizeGridCols = new Drawable[7];
        for (int i = 0; i < 4; i++)
        {
            int n = i + 1;
            var b = new CompactLazerButton($"{n}v{n}", Color4Extensions.FromHex("#394246"), () =>
            {
                library.Config.TeamSize = n;
                library.SaveConfig();
                replaysView.SetTeamSize(n);
                gameplayView.SetTeamSize(n);
                UpdateControlPanelLabels();
            });
            cpTeamBtns.Add(b);
            sizeGridCols[i * 2] = b;
            if (i < 3) sizeGridCols[i * 2 + 1] = Empty();
        }

        flow.Add(MakeCpCard("Team Size", new Drawable[]
        {
            new GridContainer
            {
                RelativeSizeAxes = Axes.X,
                Height = 26,
                ColumnDimensions = new[]
                {
                    new Dimension(), new Dimension(GridSizeMode.Absolute, 3),
                    new Dimension(), new Dimension(GridSizeMode.Absolute, 3),
                    new Dimension(), new Dimension(GridSizeMode.Absolute, 3),
                    new Dimension(),
                },
                Content = new[] { sizeGridCols },
            },
        }));

        // Score VS Formula
        flow.Add(MakeCpCard("Score Mode", new Drawable[]
        {
            new GridContainer
            {
                RelativeSizeAxes = Axes.X,
                Height = 26,
                ColumnDimensions = new[] { new Dimension(), new Dimension(GridSizeMode.Absolute, 4), new Dimension() },
                Content = new[]
                {
                    new Drawable[]
                    {
                        cpScoreV2Btn = new CompactLazerButton("ScoreV2", colourProvider.Colour3, () =>
                        {
                            library.Config.ScoringMode = ScoringMode.Standardised;
                            library.SaveConfig();
                            gameplayView.RefreshHeaderMetadata();
                            UpdateControlPanelLabels();
                        }),
                        Empty(),
                        cpScoreV1Btn = new CompactLazerButton("ScoreV1", Color4Extensions.FromHex("#394246"), () =>
                        {
                            library.Config.ScoringMode = ScoringMode.Classic;
                            library.SaveConfig();
                            gameplayView.RefreshHeaderMetadata();
                            UpdateControlPanelLabels();
                        }),
                    },
                },
            },
        }));

        // Active Skin Shortcut
        flow.Add(MakeCpCard("Active Skin", new Drawable[]
        {
            cpSkinLabel = new TruncatingSpriteText
            {
                Font = OsuFont.Torus.With(size: 12, weight: FontWeight.SemiBold),
                Colour = Color4Extensions.FromHex("#FFE8AD"),
                MaxWidth = 166,
            },
            new CompactLazerButton("Change Skin", Color4Extensions.FromHex("#394246"), () => SwitchScreen("skins"))
            {
                RelativeSizeAxes = Axes.X,
                Height = 28,
            },
        }));

        // Theme & Background quick controls
        var swatchRow1 = new Drawable[7];
        var swatchRow2 = new Drawable[7];
        for (int i = 0; i < 4; i++)
        {
            var p1 = ThemePalette.Presets[i];
            swatchRow1[i * 2] = new CompactLazerButton(string.Empty, ThemePalette.ParseHex(p1.Hex, Color4.Gray), () =>
            {
                library.Config.ThemeColorHex = p1.Hex;
                library.SaveConfig();
                ApplyAppearance();
            });
            if (i < 3) swatchRow1[i * 2 + 1] = Empty();

            var p2 = ThemePalette.Presets[i + 4];
            swatchRow2[i * 2] = new CompactLazerButton(string.Empty, ThemePalette.ParseHex(p2.Hex, Color4.Gray), () =>
            {
                library.Config.ThemeColorHex = p2.Hex;
                library.SaveConfig();
                ApplyAppearance();
            });
            if (i < 3) swatchRow2[i * 2 + 1] = Empty();
        }

        cpDimBindable = new BindableDouble(library.Config.BackgroundDimPercent) { MinValue = 0, MaxValue = 100 };
        cpDimBindable.BindValueChanged(e =>
        {
            double rounded = Math.Round(e.NewValue);
            if (Math.Abs(rounded - library.Config.BackgroundDimPercent) < 0.5) return;
            library.Config.BackgroundDimPercent = rounded;
            library.SaveConfig();
            ApplyAppearance();
        });

        flow.Add(MakeCpCard("Theme & BG", new Drawable[]
        {
            new GridContainer
            {
                RelativeSizeAxes = Axes.X,
                Height = 18,
                ColumnDimensions = new[]
                {
                    new Dimension(), new Dimension(GridSizeMode.Absolute, 3),
                    new Dimension(), new Dimension(GridSizeMode.Absolute, 3),
                    new Dimension(), new Dimension(GridSizeMode.Absolute, 3),
                    new Dimension(),
                },
                Content = new[] { swatchRow1 },
            },
            new GridContainer
            {
                RelativeSizeAxes = Axes.X,
                Height = 18,
                ColumnDimensions = new[]
                {
                    new Dimension(), new Dimension(GridSizeMode.Absolute, 3),
                    new Dimension(), new Dimension(GridSizeMode.Absolute, 3),
                    new Dimension(), new Dimension(GridSizeMode.Absolute, 3),
                    new Dimension(),
                },
                Content = new[] { swatchRow2 },
            },
            cpMapBgBtn = new CompactLazerButton("Map BG: OFF", Color4Extensions.FromHex("#394246"), () =>
            {
                library.Config.UseMapBackground = !library.Config.UseMapBackground;
                library.SaveConfig();
                ApplyAppearance();
            })
            {
                RelativeSizeAxes = Axes.X,
                Height = 26,
            },
            cpDimLabel = new OsuSpriteText
            {
                Text = $"BG Dim: {library.Config.BackgroundDimPercent:0}%",
                Font = OsuFont.Torus.With(size: 11),
                Colour = Color4.White.Opacity(0.8f),
            },
            new RoundedSliderBar<double>
            {
                RelativeSizeAxes = Axes.X,
                Height = 18,
                Current = cpDimBindable,
            },
        }));

        // Match Results Screen toggle
        flow.Add(new RoundedButton
        {
            RelativeSizeAxes = Axes.X,
            Height = 34,
            Text = "Match Results",
            BackgroundColour = Color4Extensions.FromHex("#394246"),
            Action = () => gameplayView.ToggleResultScreen(),
        });

        // OBS Clean Mode toggle
        flow.Add(new RoundedButton
        {
            RelativeSizeAxes = Axes.X,
            Height = 34,
            Text = "OBS Stream Only (F)",
            Action = ToggleObsCleanMode,
        });

        UpdateControlPanelLabels();

        return new Container
        {
            RelativeSizeAxes = Axes.Both,
            Children = new Drawable[]
            {
                rightControlPanelBg = new Box { RelativeSizeAxes = Axes.Both, Colour = Color4Extensions.FromHex("#363636") },
                new OsuScrollContainer
                {
                    RelativeSizeAxes = Axes.Both,
                    Child = flow,
                },
            },
        };
    }

    private static Container MakeCpCard(string title, Drawable[] children)
    {
        var inner = new FillFlowContainer
        {
            RelativeSizeAxes = Axes.X,
            AutoSizeAxes = Axes.Y,
            Direction = FillDirection.Vertical,
            Padding = new MarginPadding(8),
            Spacing = new Vector2(0, 5),
        };
        inner.Add(new OsuSpriteText
        {
            Text = title,
            Font = OsuFont.Torus.With(size: 12, weight: FontWeight.Bold),
            Colour = Color4.White.Opacity(0.75f),
        });
        inner.AddRange(children);

        return new Container
        {
            RelativeSizeAxes = Axes.X,
            AutoSizeAxes = Axes.Y,
            Masking = true,
            CornerRadius = 5,
            Children = new Drawable[]
            {
                new Box { RelativeSizeAxes = Axes.Both, Colour = Color4Extensions.FromHex("#282828") },
                inner,
            },
        };
    }

    private void SwitchScreen(string key)
    {
        if (key != "setup" && !library.IsConfigured)
            return;

        activeScreenKey = key;
        setupView.FadeTo(key == "setup" ? 1 : 0, 150);
        replaysView.FadeTo(key == "replays" ? 1 : 0, 150);
        skinsView.FadeTo(key == "skins" ? 1 : 0, 150);
        gameplayView.FadeTo(key == "gameplay" ? 1 : 0, 150);

        setupView.BypassAutoSizeAxes = Axes.None;
        UpdateNavButtons();
    }

    private void UpdateNavButtons()
    {
        foreach (var (k, btn) in navButtons)
        {
            bool enabled = k == "setup" || library.IsConfigured;
            btn.Enabled.Value = enabled;
            btn.BackgroundColour = k == activeScreenKey
                ? colourProvider.Colour3
                : Color4Extensions.FromHex("#262626");
        }
    }

    private void UpdateControlPanelLabels()
    {
        if (cpSkinLabel == null) return;
        string skinName = library.Skins.FirstOrDefault(s => s.Key == library.Config.SkinName)?.DisplayName ?? "Argon";
        cpSkinLabel.Text = skinName;

        for (int i = 0; i < cpTeamBtns.Count; i++)
            cpTeamBtns[i].BackgroundColour = (i + 1) == library.Config.TeamSize ? colourProvider.Colour3 : Color4Extensions.FromHex("#394246");

        cpScoreV2Btn.BackgroundColour = library.Config.ScoringMode == ScoringMode.Standardised ? colourProvider.Colour3 : Color4Extensions.FromHex("#394246");
        cpScoreV1Btn.BackgroundColour = library.Config.ScoringMode == ScoringMode.Classic ? colourProvider.Colour3 : Color4Extensions.FromHex("#394246");

        if (cpMapBgBtn != null)
        {
            cpMapBgBtn.Text = library.Config.UseMapBackground ? "Map BG: ON" : "Map BG: OFF";
            cpMapBgBtn.BackgroundColour = library.Config.UseMapBackground ? colourProvider.Colour3 : Color4Extensions.FromHex("#394246");
        }
        if (cpDimLabel != null)
            cpDimLabel.Text = $"BG Dim: {library.Config.BackgroundDimPercent:0}%";
        if (cpDimBindable != null && Math.Abs(cpDimBindable.Value - library.Config.BackgroundDimPercent) > 0.5)
            cpDimBindable.Value = library.Config.BackgroundDimPercent;
    }

    private void ToggleObsCleanMode()
    {
        obsCleanMode = !obsCleanMode;
        mainGrid.ColumnDimensions = obsCleanMode
            ? new[] { new Dimension(GridSizeMode.Absolute, 0), new Dimension(), new Dimension(GridSizeMode.Absolute, 0) }
            : new[] { new Dimension(GridSizeMode.Absolute, SIDEBAR_WIDTH), new Dimension(), new Dimension(GridSizeMode.Absolute, SIDEBAR_WIDTH) };
        leftSidebar.Alpha = obsCleanMode ? 0 : 1;
        rightControlPanel.Alpha = obsCleanMode ? 0 : 1;
    }

    protected override void Update()
    {
        base.Update();
        if (gameplayView == null || timeReadout == null) return;

        if (gameplayView.HasMatch)
        {
            double cur = Math.Max(0, gameplayView.CurrentTimeMs);
            double dur = Math.Max(1, gameplayView.DurationMs);
            int curSec = (int)(cur / 1000.0);
            int durSec = (int)(dur / 1000.0);

            if (curSec != lastTimeSec || durSec != lastDurSec)
            {
                lastTimeSec = curSec;
                lastDurSec = durSec;
                timeReadout.Text = $"{curSec / 60}:{curSec % 60:00} / {durSec / 60}:{durSec % 60:00}";
            }

            bool playing = gameplayView.IsPlaying;
            if (lastPlayingState != playing)
            {
                lastPlayingState = playing;
                playPauseBtn.Text = playing ? "Pause" : "Play";
            }

            updatingSliderFromClock = true;
            timelineSlider.Current.Value = Math.Clamp(cur / dur, 0, 1);
            updatingSliderFromClock = false;
        }
        else if (lastTimeSec != -2)
        {
            lastTimeSec = -2;
            lastDurSec = -2;
            lastPlayingState = false;
            timeReadout.Text = "No match loaded";
            playPauseBtn.Text = "Play";
        }
    }

    protected override bool OnKeyDown(KeyDownEvent e)
    {
        if (e.Repeat) return false;
        switch (e.Key)
        {
            case Key.F:
                ToggleObsCleanMode();
                return true;
            case Key.Space when activeScreenKey == "gameplay":
                gameplayView.TogglePlay();
                return true;
            case Key.Left when activeScreenKey == "gameplay":
                gameplayView.Seek(gameplayView.CurrentTimeMs - 5000);
                return true;
            case Key.Right when activeScreenKey == "gameplay":
                gameplayView.Seek(gameplayView.CurrentTimeMs + 5000);
                return true;
            case Key.G when library.IsConfigured:
                SwitchScreen("gameplay");
                return true;
            case Key.R when library.IsConfigured:
                SwitchScreen("replays");
                return true;
            case Key.S when library.IsConfigured:
                SwitchScreen("skins");
                return true;
        }
        return base.OnKeyDown(e);
    }

    /// <summary>
    /// Handles drag-and-drop of .osr / .osu files directly onto the native osu!(lazer) desktop window!
    /// </summary>
    private void HandleDroppedFiles(params string[] paths)
    {
        Schedule(() =>
        {
            var addedReplays = new List<ReplayEntry>();
            foreach (string p in paths)
            {
                if (p.EndsWith(".osr", StringComparison.OrdinalIgnoreCase))
                {
                    var entry = library.AddExternalReplay(p);
                    if (entry != null) addedReplays.Add(entry);
                }
                else if (p.EndsWith(".osu", StringComparison.OrdinalIgnoreCase))
                {
                    library.AddCustomBeatmap(p);
                }
            }

            if (addedReplays.Count > 0 && library.IsConfigured)
            {
                replaysView.AssignDroppedReplays(addedReplays);
                SwitchScreen("replays");
            }
        });
    }

    /// <summary>
    /// Crisp compact osu!(lazer) button for narrow ControlPanel grid cells (no height overflow or clipped text).
    /// </summary>
    private partial class CompactLazerButton : ClickableContainer
    {
        private readonly Box bg;
        private readonly OsuSpriteText label;
        private Color4 baseColor;

        public string Text
        {
            get => label.Text.ToString();
            set => label.Text = value;
        }

        public Color4 BackgroundColour
        {
            get => baseColor;
            set
            {
                baseColor = value;
                bg.Colour = value;
            }
        }

        public CompactLazerButton(string text, Color4 color, Action onClick)
        {
            RelativeSizeAxes = Axes.Both;
            Masking = true;
            CornerRadius = 4;
            baseColor = color;
            Action = onClick;

            Children = new Drawable[]
            {
                bg = new Box { RelativeSizeAxes = Axes.Both, Colour = color },
                label = new OsuSpriteText
                {
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                    Text = text,
                    Font = OsuFont.Torus.With(size: 12, weight: FontWeight.Bold),
                    Colour = Color4.White,
                },
            };
        }

        protected override bool OnHover(HoverEvent e)
        {
            bg.FadeColour(baseColor.Lighten(0.18f), 100);
            return base.OnHover(e);
        }

        protected override void OnHoverLost(HoverLostEvent e)
        {
            bg.FadeColour(baseColor, 100);
        }
    }
}
