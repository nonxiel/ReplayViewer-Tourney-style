using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Game.Graphics;
using osu.Game.Graphics.Containers;
using osu.Game.Graphics.Sprites;
using osu.Game.Graphics.UserInterface;
using osu.Game.Graphics.UserInterfaceV2;
using osu.Game.Overlays;
using osu.Game.Rulesets.Scoring;
using osuTK;
using osuTK.Graphics;

namespace OsuReplayTourney.Screens;

/// <summary>
/// Authentic osu!(lazer) SetupScreen built with real OverlayColourScheme.Blue, RoundedButton,
/// OsuTextBox, and OsuDirectorySelector. Opens automatically on first run asking for osu! path.
/// </summary>
public partial class SetupView : CompositeDrawable
{
    public event Action<string>? OnOsuPathSelected;
    public event Action? OnOpenSkinsRequested;
    public event Action? OnOpenReplaysRequested;
    public event Action<int>? OnTeamSizeChanged;
    public event Action<ScoringMode>? OnScoringModeChanged;
    public event Action? OnMetadataChanged;
    public event Action? OnReplaysChanged;
    public event Action? OnAppearanceChanged;

    private readonly StableLibrary library;
    private readonly List<StableInstallInfo> detectedInstalls;

    private OsuTextBox pathTextBox = null!;
    private OsuSpriteText statusText = null!;
    private OsuSpriteText currentSourceText = null!;
    private OsuSpriteText activeSkinText = null!;
    private OsuTextBox titleBox = null!;
    private OsuTextBox redNameBox = null!;
    private OsuTextBox blueNameBox = null!;
    private Container dirBrowserOverlay = null!;
    private OsuDirectorySelector? dirSelector;
    private FillFlowContainer teamSizeFlow = null!;
    private RoundedButton scoreV2Btn = null!;
    private RoundedButton scoreV1Btn = null!;
    private OsuTextBox oauthProxyBox = null!;
    private OsuSpriteText oauthStatusText = null!;
    private RoundedButton oauthLoginBtn = null!;
    private bool oauthBusy;
    private FillFlowContainer replayFoldersFlow = null!;
    private OsuSpriteText replayFoldersStatusText = null!;
    private RoundedButton refreshReplaysBtn = null!;
    private OsuTextBox themeHexBox = null!;
    private RoundedButton useMapBgToggleBtn = null!;
    private OsuSpriteText dimLabelText = null!;
    private BindableDouble dimBindable = null!;
    private OverlayColourProvider cachedColours = null!;

    public SetupView(StableLibrary library)
    {
        this.library = library;
        detectedInstalls = StableLibrary.DetectInstallations();
        RelativeSizeAxes = Axes.Both;
    }

    [BackgroundDependencyLoader]
    private void load(OverlayColourProvider colours)
    {
        cachedColours = colours;
        var scrollFlow = new FillFlowContainer
        {
            RelativeSizeAxes = Axes.X,
            AutoSizeAxes = Axes.Y,
            Direction = FillDirection.Vertical,
            Padding = new MarginPadding(20),
            Spacing = new Vector2(0, 14),
        };

        // First-run welcome callout when osu! path isn't saved yet
        if (!library.IsConfigured)
        {
            scrollFlow.Add(new Container
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Masking = true,
                CornerRadius = 6,
                Children = new Drawable[]
                {
                    new Box { RelativeSizeAxes = Axes.Both, Colour = colours.Background4 },
                    new Box { Width = 5, RelativeSizeAxes = Axes.Y, Colour = colours.Highlight1 },
                    new FillFlowContainer
                    {
                        RelativeSizeAxes = Axes.X,
                        AutoSizeAxes = Axes.Y,
                        Direction = FillDirection.Vertical,
                        Padding = new MarginPadding { Left = 18, Right = 16, Vertical = 14 },
                        Spacing = new Vector2(0, 4),
                        Children = new Drawable[]
                        {
                            new OsuSpriteText
                            {
                                Text = "First-Time Setup — Where is your osu! folder?",
                                Font = OsuFont.Torus.With(size: 22, weight: FontWeight.Bold),
                                Colour = Color4.White,
                            },
                            new OsuSpriteText
                            {
                                Text = "Pick one of the auto-detected osu! folders below, type the path, or click Browse Folder to load Songs, Skins, Replays, and osu!.db.",
                                Font = OsuFont.Torus.With(size: 14),
                                Colour = colours.Content2,
                            },
                        },
                    },
                },
            });
        }

        // Row 1: Current osu! Installation Source (ActionableInfo style)
        var detectedFlow = new FillFlowContainer
        {
            RelativeSizeAxes = Axes.X,
            AutoSizeAxes = Axes.Y,
            Direction = FillDirection.Vertical,
            Spacing = new Vector2(0, 6),
        };

        foreach (var inst in detectedInstalls)
        {
            var captured = inst;
            detectedFlow.Add(new DetectedInstallButton(captured, () =>
            {
                pathTextBox.Text = captured.Path;
                ApplyPath(captured.Path);
            }));
        }

        scrollFlow.Add(MakeSection(colours, "Current osu! Installation Folder", new Drawable[]
        {
            currentSourceText = new OsuSpriteText
            {
                Text = library.IsConfigured ? library.CurrentInstall!.Path : "Not configured yet",
                Font = OsuFont.Torus.With(size: 17, weight: FontWeight.SemiBold),
                Colour = library.IsConfigured ? Color4.White : Color4Extensions.FromHex("#FF6666"),
            },
            new GridContainer
            {
                RelativeSizeAxes = Axes.X,
                Height = 40,
                ColumnDimensions = new[]
                {
                    new Dimension(),
                    new Dimension(GridSizeMode.Absolute, 8),
                    new Dimension(GridSizeMode.Absolute, 130),
                    new Dimension(GridSizeMode.Absolute, 8),
                    new Dimension(GridSizeMode.Absolute, 150),
                },
                Content = new[]
                {
                    new Drawable[]
                    {
                        pathTextBox = new OsuTextBox
                        {
                            RelativeSizeAxes = Axes.X,
                            Height = 40,
                            PlaceholderText = @"e.g. F:\osu! or C:\Users\You\AppData\Local\osu!",
                            Text = library.IsConfigured
                                ? library.CurrentInstall!.Path
                                : (detectedInstalls.FirstOrDefault()?.Path ?? string.Empty),
                        },
                        Empty(),
                        new RoundedButton
                        {
                            RelativeSizeAxes = Axes.X,
                            Height = 40,
                            Text = "Browse Folder",
                            BackgroundColour = colours.Background2,
                            Action = OpenDirectoryBrowser,
                        },
                        Empty(),
                        new RoundedButton
                        {
                            RelativeSizeAxes = Axes.X,
                            Height = 40,
                            Text = "Use This Folder",
                            Action = () => ApplyPath(pathTextBox.Text),
                        },
                    },
                },
            },
            statusText = new OsuSpriteText
            {
                Font = OsuFont.Torus.With(size: 13),
                Colour = Color4Extensions.FromHex("#88E8A8"),
                Text = BuildInstallSummary(),
            },
            detectedInstalls.Count > 0
                ? new OsuSpriteText
                {
                    Text = "Auto-Detected on This PC (click to load instantly):",
                    Font = OsuFont.Torus.With(size: 13, weight: FontWeight.SemiBold),
                    Colour = colours.Light2,
                    Margin = new MarginPadding { Top = 4 },
                }
                : Empty(),
            detectedFlow,
        }));

        // Row 1.5: Multiple Replay Folders + Live Refresh
        replayFoldersFlow = new FillFlowContainer
        {
            RelativeSizeAxes = Axes.X,
            AutoSizeAxes = Axes.Y,
            Direction = FillDirection.Vertical,
            Spacing = new Vector2(0, 6),
        };
        scrollFlow.Add(MakeSection(colours, "Replay Folders", new Drawable[]
        {
            replayFoldersFlow,
            new FillFlowContainer
            {
                AutoSizeAxes = Axes.Both,
                Direction = FillDirection.Horizontal,
                Spacing = new Vector2(8, 0),
                Children = new Drawable[]
                {
                    new RoundedButton
                    {
                        Width = 190,
                        Height = 36,
                        Text = "+ Add Replay Folder",
                        Action = OpenAddReplayFolderBrowser,
                    },
                    refreshReplaysBtn = new RoundedButton
                    {
                        Width = 160,
                        Height = 36,
                        Text = "Refresh Replays",
                        BackgroundColour = colours.Background2,
                        Action = TriggerAsyncReplayRefresh,
                    },
                },
            },
            replayFoldersStatusText = new OsuSpriteText
            {
                Font = OsuFont.Torus.With(size: 13),
                Colour = colours.Light4,
                Text = BuildReplayCountText(),
            },
        }));
        RebuildReplayFoldersList();

        // Row 2: Active Playfield Skin
        scrollFlow.Add(MakeSection(colours, "Active Playfield Skin", new Drawable[]
        {
            new GridContainer
            {
                RelativeSizeAxes = Axes.X,
                Height = 40,
                ColumnDimensions = new[]
                {
                    new Dimension(),
                    new Dimension(GridSizeMode.Absolute, 160),
                },
                Content = new[]
                {
                    new Drawable[]
                    {
                        activeSkinText = new OsuSpriteText
                        {
                            Anchor = Anchor.CentreLeft,
                            Origin = Anchor.CentreLeft,
                            Text = GetActiveSkinDisplay(),
                            Font = OsuFont.Torus.With(size: 17, weight: FontWeight.SemiBold),
                            Colour = Color4.White,
                        },
                        new RoundedButton
                        {
                            RelativeSizeAxes = Axes.X,
                            Height = 40,
                            Text = "Change Skin",
                            Action = () => OnOpenSkinsRequested?.Invoke(),
                        },
                    },
                },
            },
            new OsuSpriteText
            {
                Text = "All skins inside your osu!\\Skins folder are auto-detected and loaded natively via osu!(lazer)'s LegacySkin engine.",
                Font = OsuFont.Torus.With(size: 13),
                Colour = colours.Light4,
            },
        }));

        // Row 2.5: Appearance — Theme Color, Use Map BG, BG Dim %
        var themeSwatchFlow = new FillFlowContainer
        {
            RelativeSizeAxes = Axes.X,
            AutoSizeAxes = Axes.Y,
            Direction = FillDirection.Horizontal,
            Spacing = new Vector2(8, 8),
        };
        foreach (var preset in ThemePalette.Presets)
        {
            var captured = preset;
            themeSwatchFlow.Add(new RoundedButton
            {
                Width = 92,
                Height = 34,
                Text = captured.Name,
                BackgroundColour = ThemePalette.ParseHex(captured.Hex, Color4.Gray),
                Action = () =>
                {
                    library.Config.ThemeColorHex = captured.Hex;
                    if (themeHexBox != null) themeHexBox.Text = captured.Hex;
                    library.SaveConfig();
                    OnAppearanceChanged?.Invoke();
                },
            });
        }

        dimBindable = new BindableDouble(library.Config.BackgroundDimPercent) { MinValue = 0, MaxValue = 100 };
        dimBindable.BindValueChanged(e =>
        {
            double rounded = Math.Round(e.NewValue);
            library.Config.BackgroundDimPercent = rounded;
            if (dimLabelText != null) dimLabelText.Text = $"Background Dim: {rounded:0}%";
            library.SaveConfig();
            OnAppearanceChanged?.Invoke();
        });

        scrollFlow.Add(MakeSection(colours, "Theme & Background", new Drawable[]
        {
            new OsuSpriteText
            {
                Text = "Client theme color (click a preset or enter any custom #RRGGBB hex):",
                Font = OsuFont.Torus.With(size: 13),
                Colour = colours.Light3,
            },
            themeSwatchFlow,
            new GridContainer
            {
                RelativeSizeAxes = Axes.X,
                Height = 38,
                ColumnDimensions = new[]
                {
                    new Dimension(GridSizeMode.Absolute, 160),
                    new Dimension(GridSizeMode.Absolute, 10),
                    new Dimension(GridSizeMode.Absolute, 210),
                },
                Content = new[]
                {
                    new Drawable[]
                    {
                        themeHexBox = new OsuTextBox
                        {
                            RelativeSizeAxes = Axes.X,
                            Height = 38,
                            PlaceholderText = "#D4A017",
                            Text = library.Config.ThemeColorHex,
                        },
                        Empty(),
                        useMapBgToggleBtn = new RoundedButton
                        {
                            RelativeSizeAxes = Axes.X,
                            Height = 38,
                            Text = library.Config.UseMapBackground ? "Use Map BG: ON" : "Use Map BG: OFF",
                            BackgroundColour = library.Config.UseMapBackground ? colours.Colour3 : colours.Background2,
                            Action = () =>
                            {
                                library.Config.UseMapBackground = !library.Config.UseMapBackground;
                                library.SaveConfig();
                                RefreshAppearanceControls();
                                OnAppearanceChanged?.Invoke();
                            },
                        },
                    },
                },
            },
            dimLabelText = new OsuSpriteText
            {
                Text = $"Background Dim: {library.Config.BackgroundDimPercent:0}%",
                Font = OsuFont.Torus.With(size: 13, weight: FontWeight.SemiBold),
                Colour = Color4.White,
                Margin = new MarginPadding { Top = 4 },
            },
            new RoundedSliderBar<double>
            {
                RelativeSizeAxes = Axes.X,
                Height = 22,
                Current = dimBindable,
            },
        }));

        themeHexBox.Current.BindValueChanged(e =>
        {
            string val = (e.NewValue ?? string.Empty).Trim();
            if ((val.StartsWith('#') && val.Length == 7) || (!val.StartsWith('#') && val.Length == 6))
            {
                library.Config.ThemeColorHex = val.StartsWith('#') ? val : "#" + val;
                library.SaveConfig();
                OnAppearanceChanged?.Invoke();
            }
        });

        // Row 3: Team Format (1v1 - 6v6) & Live Score VS Formula
        teamSizeFlow = new FillFlowContainer
        {
            RelativeSizeAxes = Axes.X,
            AutoSizeAxes = Axes.Y,
            Direction = FillDirection.Horizontal,
            Spacing = new Vector2(8, 8),
        };
        RebuildTeamSizeButtons(colours);

        scrollFlow.Add(MakeSection(colours, "Team Size & Score VS Mode", new Drawable[]
        {
            new OsuSpriteText
            {
                Text = "Players per side (1 = 1v1, 2 = 2v2, 3 = 3v3, 4 = 4v4, up to 6v6):",
                Font = OsuFont.Torus.With(size: 13),
                Colour = colours.Light3,
            },
            teamSizeFlow,
            new FillFlowContainer
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Direction = FillDirection.Horizontal,
                Spacing = new Vector2(8, 0),
                Margin = new MarginPadding { Top = 6 },
                Children = new Drawable[]
                {
                    scoreV2Btn = new RoundedButton
                    {
                        Width = 220,
                        Height = 36,
                        Text = "ScoreV2 / Standardised",
                        Action = () =>
                        {
                            library.Config.ScoringMode = ScoringMode.Standardised;
                            library.SaveConfig();
                            RefreshScoreButtons(colours);
                            OnScoringModeChanged?.Invoke(ScoringMode.Standardised);
                        },
                    },
                    scoreV1Btn = new RoundedButton
                    {
                        Width = 220,
                        Height = 36,
                        Text = "ScoreV1 / Classic",
                        Action = () =>
                        {
                            library.Config.ScoringMode = ScoringMode.Classic;
                            library.SaveConfig();
                            RefreshScoreButtons(colours);
                            OnScoringModeChanged?.Invoke(ScoringMode.Classic);
                        },
                    },
                },
            },
        }));
        RefreshScoreButtons(colours);

        // Row 4: Match Header Labels
        scrollFlow.Add(MakeSection(colours, "Match Header & Teams", new Drawable[]
        {
            new GridContainer
            {
                RelativeSizeAxes = Axes.X,
                Height = 40,
                ColumnDimensions = new[]
                {
                    new Dimension(),
                    new Dimension(GridSizeMode.Absolute, 10),
                    new Dimension(),
                    new Dimension(GridSizeMode.Absolute, 10),
                    new Dimension(),
                },
                Content = new[]
                {
                    new Drawable[]
                    {
                        titleBox = new OsuTextBox
                        {
                            RelativeSizeAxes = Axes.X,
                            Height = 40,
                            PlaceholderText = "Tournament Title",
                            Text = library.Config.TournamentTitle,
                        },
                        Empty(),
                        redNameBox = new OsuTextBox
                        {
                            RelativeSizeAxes = Axes.X,
                            Height = 40,
                            PlaceholderText = "Team Red Name",
                            Text = library.Config.RedTeamName,
                        },
                        Empty(),
                        blueNameBox = new OsuTextBox
                        {
                            RelativeSizeAxes = Axes.X,
                            Height = 40,
                            PlaceholderText = "Team Blue Name",
                            Text = library.Config.BlueTeamName,
                        },
                    },
                },
            },
            new FillFlowContainer
            {
                AutoSizeAxes = Axes.Both,
                Direction = FillDirection.Horizontal,
                Spacing = new Vector2(10, 0),
                Margin = new MarginPadding { Top = 4 },
                Children = new Drawable[]
                {
                    new RoundedButton
                    {
                        Width = 180,
                        Height = 38,
                        Text = "Open Replays & Roster",
                        Action = () => OnOpenReplaysRequested?.Invoke(),
                    },
                },
            },
        }));

        // Row 5: osu! API v2 OAuth Login (via Cloudflare Worker Proxy — no client_secret in .exe!)
        scrollFlow.Add(MakeSection(colours, "osu! Account (API v2)", new Drawable[]
        {
            new OsuSpriteText
            {
                Text = "Click Login with osu! to authorize in your browser and fetch avatars via official osu! API v2.",
                Font = OsuFont.Torus.With(size: 13),
                Colour = colours.Light3,
            },
            new GridContainer
            {
                RelativeSizeAxes = Axes.X,
                Height = 40,
                ColumnDimensions = new[]
                {
                    new Dimension(),
                    new Dimension(GridSizeMode.Absolute, 8),
                    new Dimension(GridSizeMode.Absolute, 180),
                },
                Content = new[]
                {
                    new Drawable[]
                    {
                        oauthProxyBox = new OsuTextBox
                        {
                            RelativeSizeAxes = Axes.X,
                            Height = 40,
                            PlaceholderText = TourneyClientConfig.DefaultOAuthProxyUrl,
                            Text = library.Config.OAuthProxyUrl,
                        },
                        Empty(),
                        oauthLoginBtn = new RoundedButton
                        {
                            RelativeSizeAxes = Axes.X,
                            Height = 40,
                            Text = OsuOAuthClient.IsLoggedIn ? "Log Out" : "Login with osu!",
                            Action = () => HandleOAuthButtonClick(colours),
                        },
                    },
                },
            },
            oauthStatusText = new OsuSpriteText
            {
                Font = OsuFont.Torus.With(size: 13),
                Colour = OsuOAuthClient.IsLoggedIn ? Color4Extensions.FromHex("#88E8A8") : colours.Light4,
                Text = BuildOAuthStatusText(),
            },
        }));

        // Unofficial community disclaimer (trademark hygiene)
        scrollFlow.Add(new OsuSpriteText
        {
            Text = "ReplayViewer (tourney style) is an unofficial community tool. Not affiliated with, endorsed by, or sponsored by ppy Pty Ltd.",
            Font = OsuFont.Torus.With(size: 12),
            Colour = Color4.White.Opacity(0.45f),
            Margin = new MarginPadding { Horizontal = 4, Top = 4, Bottom = 8 },
        });

        oauthProxyBox.Current.BindValueChanged(e =>
        {
            string norm = OsuOAuthClient.NormalizeProxyUrl(e.NewValue);
            library.Config.OAuthProxyUrl = string.IsNullOrWhiteSpace(norm) ? TourneyClientConfig.DefaultOAuthProxyUrl : norm;
            library.SaveConfig();
        });

        titleBox.Current.BindValueChanged(e =>
        {
            library.Config.TournamentTitle = string.IsNullOrWhiteSpace(e.NewValue) ? "REPLAY VIEWER" : e.NewValue;
            library.SaveConfig();
            OnMetadataChanged?.Invoke();
        });
        redNameBox.Current.BindValueChanged(e =>
        {
            library.Config.RedTeamName = string.IsNullOrWhiteSpace(e.NewValue) ? "Team Red" : e.NewValue;
            library.SaveConfig();
            OnMetadataChanged?.Invoke();
        });
        blueNameBox.Current.BindValueChanged(e =>
        {
            library.Config.BlueTeamName = string.IsNullOrWhiteSpace(e.NewValue) ? "Team Blue" : e.NewValue;
            library.SaveConfig();
            OnMetadataChanged?.Invoke();
        });

        InternalChildren = new Drawable[]
        {
            new Box
            {
                RelativeSizeAxes = Axes.Both,
                Colour = colours.Background5,
            },
            new OsuScrollContainer
            {
                RelativeSizeAxes = Axes.Both,
                Child = scrollFlow,
            },
            dirBrowserOverlay = new Container
            {
                RelativeSizeAxes = Axes.Both,
                Alpha = 0,
            },
        };
    }

    private void OpenDirectoryBrowser()
    {
        dirBrowserOverlay.Clear();
        string initDir = Directory.Exists(pathTextBox.Text) ? pathTextBox.Text : @"C:\";
        dirSelector = new OsuDirectorySelector(initDir)
        {
            RelativeSizeAxes = Axes.Both,
        };

        dirBrowserOverlay.AddRange(new Drawable[]
        {
            new Box { RelativeSizeAxes = Axes.Both, Colour = Color4.Black.Opacity(0.75f) },
            new Container
            {
                RelativeSizeAxes = Axes.Both,
                Size = new Vector2(0.86f, 0.86f),
                Anchor = Anchor.Centre,
                Origin = Anchor.Centre,
                Masking = true,
                CornerRadius = 8,
                Children = new Drawable[]
                {
                    new GridContainer
                    {
                        RelativeSizeAxes = Axes.Both,
                        RowDimensions = new[]
                        {
                            new Dimension(GridSizeMode.Absolute, 48),
                            new Dimension(),
                            new Dimension(GridSizeMode.Absolute, 52),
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
                                        new Box { RelativeSizeAxes = Axes.Both, Colour = Color4Extensions.FromHex("#22272A") },
                                        new OsuSpriteText
                                        {
                                            Anchor = Anchor.CentreLeft,
                                            Origin = Anchor.CentreLeft,
                                            X = 18,
                                            Text = "Select Your osu! Installation Directory",
                                            Font = OsuFont.Torus.With(size: 18, weight: FontWeight.Bold),
                                        },
                                    },
                                },
                            },
                            new Drawable[] { dirSelector },
                            new Drawable[]
                            {
                                new Container
                                {
                                    RelativeSizeAxes = Axes.Both,
                                    Children = new Drawable[]
                                    {
                                        new Box { RelativeSizeAxes = Axes.Both, Colour = Color4Extensions.FromHex("#171A1C") },
                                        new FillFlowContainer
                                        {
                                            AutoSizeAxes = Axes.Both,
                                            Direction = FillDirection.Horizontal,
                                            Spacing = new Vector2(10, 0),
                                            Anchor = Anchor.CentreRight,
                                            Origin = Anchor.CentreRight,
                                            X = -16,
                                            Children = new Drawable[]
                                            {
                                                new RoundedButton
                                                {
                                                    Width = 110,
                                                    Height = 36,
                                                    Text = "Cancel",
                                                    BackgroundColour = Color4Extensions.FromHex("#394246"),
                                                    Action = () => dirBrowserOverlay.FadeOut(150),
                                                },
                                                new RoundedButton
                                                {
                                                    Width = 180,
                                                    Height = 36,
                                                    Text = "Select Current Folder",
                                                    Action = () =>
                                                    {
                                                        string? chosen = dirSelector?.CurrentPath.Value?.FullName;
                                                        dirBrowserOverlay.FadeOut(150);
                                                        if (!string.IsNullOrEmpty(chosen))
                                                        {
                                                            pathTextBox.Text = chosen;
                                                            ApplyPath(chosen);
                                                        }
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
            },
        });
        dirBrowserOverlay.FadeIn(150);
    }

    private void ApplyPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            statusText.Colour = Color4Extensions.FromHex("#FF6666");
            statusText.Text = "Please enter or browse to a valid osu! directory.";
            return;
        }

        try
        {
            statusText.Colour = Color4Extensions.FromHex("#FFE8AD");
            statusText.Text = "Indexing osu!.db, Skins, and Replays...";
            OnOsuPathSelected?.Invoke(path.Trim());
            RefreshDisplays();
        }
        catch (Exception ex)
        {
            statusText.Colour = Color4Extensions.FromHex("#FF6666");
            statusText.Text = ex.Message;
        }
    }

    public void RefreshDisplays()
    {
        if (currentSourceText == null) return;
        currentSourceText.Text = library.IsConfigured ? library.CurrentInstall!.Path : "Not configured yet";
        currentSourceText.Colour = library.IsConfigured ? Color4.White : Color4Extensions.FromHex("#FF6666");
        statusText.Colour = Color4Extensions.FromHex("#88E8A8");
        statusText.Text = BuildInstallSummary();
        activeSkinText.Text = GetActiveSkinDisplay();
        RebuildReplayFoldersList();
        RefreshAppearanceControls();
    }

    public void RefreshAppearanceControls()
    {
        if (useMapBgToggleBtn != null)
        {
            useMapBgToggleBtn.Text = library.Config.UseMapBackground ? "Use Map BG: ON" : "Use Map BG: OFF";
            useMapBgToggleBtn.BackgroundColour = library.Config.UseMapBackground ? cachedColours.Colour3 : cachedColours.Background2;
        }
        if (themeHexBox != null && !string.Equals(themeHexBox.Text, library.Config.ThemeColorHex, StringComparison.OrdinalIgnoreCase))
            themeHexBox.Text = library.Config.ThemeColorHex;
        if (dimBindable != null && Math.Abs(dimBindable.Value - library.Config.BackgroundDimPercent) > 0.5)
            dimBindable.Value = library.Config.BackgroundDimPercent;
        if (dimLabelText != null)
            dimLabelText.Text = $"Background Dim: {library.Config.BackgroundDimPercent:0}%";
        if (replayFoldersStatusText != null)
            replayFoldersStatusText.Text = BuildReplayCountText();
    }

    private string BuildReplayCountText()
        => $"Indexed {library.Replays.Count:N0} std/mania replays from {library.GetAllReplayDirectories().Count} folder(s).";

    private void RebuildReplayFoldersList()
    {
        if (replayFoldersFlow == null) return;
        replayFoldersFlow.Clear();

        if (library.CurrentInstall != null && Directory.Exists(library.CurrentInstall.ReplaysDir))
        {
            replayFoldersFlow.Add(new Container
            {
                RelativeSizeAxes = Axes.X,
                Height = 36,
                Masking = true,
                CornerRadius = 4,
                Children = new Drawable[]
                {
                    new Box { RelativeSizeAxes = Axes.Both, Colour = Color4Extensions.FromHex("#22272A") },
                    new OsuSpriteText
                    {
                        Anchor = Anchor.CentreLeft,
                        Origin = Anchor.CentreLeft,
                        X = 12,
                        Text = library.CurrentInstall.ReplaysDir,
                        Font = OsuFont.Torus.With(size: 13, weight: FontWeight.SemiBold),
                        Colour = Color4.White,
                    },
                    new OsuSpriteText
                    {
                        Anchor = Anchor.CentreRight,
                        Origin = Anchor.CentreRight,
                        X = -12,
                        Text = "DEFAULT",
                        Font = OsuFont.Torus.With(size: 11, weight: FontWeight.Bold),
                        Colour = Color4Extensions.FromHex("#88E8A8"),
                    },
                },
            });
        }

        if (library.Config.ExtraReplayPaths != null)
        {
            foreach (string extra in library.Config.ExtraReplayPaths.ToList())
            {
                string captured = extra;
                replayFoldersFlow.Add(new Container
                {
                    RelativeSizeAxes = Axes.X,
                    Height = 36,
                    Masking = true,
                    CornerRadius = 4,
                    Children = new Drawable[]
                    {
                        new Box { RelativeSizeAxes = Axes.Both, Colour = Color4Extensions.FromHex("#22272A") },
                        new TruncatingSpriteText
                        {
                            Anchor = Anchor.CentreLeft,
                            Origin = Anchor.CentreLeft,
                            X = 12,
                            MaxWidth = 580,
                            Text = captured,
                            Font = OsuFont.Torus.With(size: 13, weight: FontWeight.SemiBold),
                            Colour = Color4.White,
                        },
                        new RoundedButton
                        {
                            Width = 82,
                            Height = 26,
                            Anchor = Anchor.CentreRight,
                            Origin = Anchor.CentreRight,
                            X = -6,
                            Text = "Remove",
                            BackgroundColour = Color4Extensions.FromHex("#7A2835"),
                            Action = () =>
                            {
                                library.RemoveExtraReplayPath(captured);
                                RebuildReplayFoldersList();
                                TriggerAsyncReplayRefresh();
                            },
                        },
                    },
                });
            }
        }
    }

    private void OpenAddReplayFolderBrowser()
    {
        dirBrowserOverlay.Clear();
        string initDir = library.CurrentInstall?.ReplaysDir ?? library.CurrentInstall?.Path ?? @"C:\";
        var picker = new OsuDirectorySelector(Directory.Exists(initDir) ? initDir : @"C:\")
        {
            RelativeSizeAxes = Axes.Both,
        };

        dirBrowserOverlay.AddRange(new Drawable[]
        {
            new Box { RelativeSizeAxes = Axes.Both, Colour = Color4.Black.Opacity(0.75f) },
            new Container
            {
                RelativeSizeAxes = Axes.Both,
                Size = new Vector2(0.86f, 0.86f),
                Anchor = Anchor.Centre,
                Origin = Anchor.Centre,
                Masking = true,
                CornerRadius = 8,
                Child = new GridContainer
                {
                    RelativeSizeAxes = Axes.Both,
                    RowDimensions = new[]
                    {
                        new Dimension(GridSizeMode.Absolute, 48),
                        new Dimension(),
                        new Dimension(GridSizeMode.Absolute, 52),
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
                                    new Box { RelativeSizeAxes = Axes.Both, Colour = Color4Extensions.FromHex("#22272A") },
                                    new OsuSpriteText
                                    {
                                        Anchor = Anchor.CentreLeft,
                                        Origin = Anchor.CentreLeft,
                                        X = 18,
                                        Text = "Select an Extra Replay Folder (.osr)",
                                        Font = OsuFont.Torus.With(size: 18, weight: FontWeight.Bold),
                                    },
                                },
                            },
                        },
                        new Drawable[] { picker },
                        new Drawable[]
                        {
                            new Container
                            {
                                RelativeSizeAxes = Axes.Both,
                                Children = new Drawable[]
                                {
                                    new Box { RelativeSizeAxes = Axes.Both, Colour = Color4Extensions.FromHex("#171A1C") },
                                    new FillFlowContainer
                                    {
                                        AutoSizeAxes = Axes.Both,
                                        Direction = FillDirection.Horizontal,
                                        Spacing = new Vector2(10, 0),
                                        Anchor = Anchor.CentreRight,
                                        Origin = Anchor.CentreRight,
                                        X = -16,
                                        Children = new Drawable[]
                                        {
                                            new RoundedButton
                                            {
                                                Width = 110,
                                                Height = 36,
                                                Text = "Cancel",
                                                BackgroundColour = Color4Extensions.FromHex("#394246"),
                                                Action = () => dirBrowserOverlay.FadeOut(150),
                                            },
                                            new RoundedButton
                                            {
                                                Width = 180,
                                                Height = 36,
                                                Text = "+ Add This Folder",
                                                Action = () =>
                                                {
                                                    string? chosen = picker.CurrentPath.Value?.FullName;
                                                    dirBrowserOverlay.FadeOut(150);
                                                    if (!string.IsNullOrEmpty(chosen))
                                                    {
                                                        library.AddExtraReplayPath(chosen);
                                                        RebuildReplayFoldersList();
                                                        TriggerAsyncReplayRefresh();
                                                    }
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
        });
        dirBrowserOverlay.FadeIn(150);
    }

    private void TriggerAsyncReplayRefresh()
    {
        if (refreshReplaysBtn != null)
        {
            refreshReplaysBtn.Enabled.Value = false;
            refreshReplaysBtn.Text = "Refreshing...";
        }
        if (replayFoldersStatusText != null)
        {
            replayFoldersStatusText.Colour = Color4Extensions.FromHex("#FFE8AD");
            replayFoldersStatusText.Text = "Scanning replay folders...";
        }

        _ = Task.Run(async () =>
        {
            try
            {
                int count = await library.RefreshReplaysAsync();
                Schedule(() =>
                {
                    if (refreshReplaysBtn != null)
                    {
                        refreshReplaysBtn.Enabled.Value = true;
                        refreshReplaysBtn.Text = "Refresh Replays";
                    }
                    if (replayFoldersStatusText != null)
                    {
                        replayFoldersStatusText.Colour = Color4Extensions.FromHex("#88E8A8");
                        replayFoldersStatusText.Text = $"Indexed {count:N0} std/mania replays from {library.GetAllReplayDirectories().Count} folder(s).";
                    }
                    OnReplaysChanged?.Invoke();
                });
            }
            catch (Exception ex)
            {
                Schedule(() =>
                {
                    if (refreshReplaysBtn != null)
                    {
                        refreshReplaysBtn.Enabled.Value = true;
                        refreshReplaysBtn.Text = "Refresh Replays";
                    }
                    if (replayFoldersStatusText != null)
                    {
                        replayFoldersStatusText.Colour = Color4Extensions.FromHex("#FF6666");
                        replayFoldersStatusText.Text = ex.Message;
                    }
                });
            }
        });
    }

    private string BuildInstallSummary()
    {
        if (!library.IsConfigured || library.CurrentInstall == null)
            return "Not connected yet — select your osu! folder above.";
        var i = library.CurrentInstall;
        return $"Loaded {library.BeatmapsByMd5.Count:N0} beatmaps from osu!.db  ·  {i.SongFolderCount:N0} song folders  ·  {i.SkinCount} skins  ·  {library.Replays.Count} std/mania replays";
    }

    private string GetActiveSkinDisplay()
        => library.Skins.FirstOrDefault(s => s.Key == library.Config.SkinName)?.DisplayName ?? "osu!(lazer) Argon (Built-in)";

    private void RebuildTeamSizeButtons(OverlayColourProvider colours)
    {
        teamSizeFlow.Clear();
        for (int n = 1; n <= 6; n++)
        {
            int captured = n;
            bool active = library.Config.TeamSize == captured;
            teamSizeFlow.Add(new RoundedButton
            {
                Width = 82,
                Height = 36,
                Text = $"{captured}v{captured}",
                BackgroundColour = active ? colours.Colour3 : colours.Background2,
                Action = () =>
                {
                    library.Config.TeamSize = captured;
                    library.SaveConfig();
                    RebuildTeamSizeButtons(colours);
                    OnTeamSizeChanged?.Invoke(captured);
                },
            });
        }
    }

    private void RefreshScoreButtons(OverlayColourProvider colours)
    {
        scoreV2Btn.BackgroundColour = library.Config.ScoringMode == ScoringMode.Standardised ? colours.Colour3 : colours.Background2;
        scoreV1Btn.BackgroundColour = library.Config.ScoringMode == ScoringMode.Classic ? colours.Colour3 : colours.Background2;
    }

    private string BuildOAuthStatusText()
    {
        var s = OsuOAuthClient.CurrentSession;
        if (s != null && !string.IsNullOrEmpty(s.Username))
            return $"Connected as {s.Username} (#{s.UserId}) — using osu! API v2.";
        return "Not signed in — click Login with osu! to connect.";
    }

    private void HandleOAuthButtonClick(OverlayColourProvider colours)
    {
        if (oauthBusy) return;

        if (OsuOAuthClient.IsLoggedIn)
        {
            OsuOAuthClient.Logout();
            oauthLoginBtn.Text = "Login with osu!";
            oauthStatusText.Colour = colours.Light4;
            oauthStatusText.Text = BuildOAuthStatusText();
            return;
        }

        string proxyUrl = OsuOAuthClient.NormalizeProxyUrl(oauthProxyBox.Text);
        if (string.IsNullOrWhiteSpace(proxyUrl))
            proxyUrl = TourneyClientConfig.DefaultOAuthProxyUrl;
        library.Config.OAuthProxyUrl = proxyUrl;
        library.SaveConfig();

        oauthBusy = true;
        oauthLoginBtn.Enabled.Value = false;
        oauthLoginBtn.Text = "Waiting...";
        oauthStatusText.Colour = Color4Extensions.FromHex("#FFE8AD");
        oauthStatusText.Text = "Starting OAuth flow...";

        _ = Task.Run(async () =>
        {
            try
            {
                var session = await OsuOAuthClient.LoginAsync(proxyUrl, msg =>
                {
                    Schedule(() => oauthStatusText.Text = msg);
                });
                Schedule(() =>
                {
                    oauthBusy = false;
                    oauthLoginBtn.Enabled.Value = true;
                    oauthLoginBtn.Text = "Log Out";
                    oauthStatusText.Colour = Color4Extensions.FromHex("#88E8A8");
                    oauthStatusText.Text = $"Connected as {session.Username} (#{session.UserId}) — using osu! API v2.";
                });
            }
            catch (Exception ex)
            {
                Schedule(() =>
                {
                    oauthBusy = false;
                    oauthLoginBtn.Enabled.Value = true;
                    oauthLoginBtn.Text = "Login with osu!";
                    oauthStatusText.Colour = Color4Extensions.FromHex("#FF6666");
                    oauthStatusText.Text = ex.Message;
                });
            }
        });
    }

    private static Container MakeSection(OverlayColourProvider colours, string title, Drawable[] children)
    {
        var flow = new FillFlowContainer
        {
            RelativeSizeAxes = Axes.X,
            AutoSizeAxes = Axes.Y,
            Direction = FillDirection.Vertical,
            Padding = new MarginPadding(16),
            Spacing = new Vector2(0, 10),
        };
        flow.Add(new OsuSpriteText
        {
            Text = title.ToUpperInvariant(),
            Font = OsuFont.Torus.With(size: 12, weight: FontWeight.Bold),
            Colour = colours.Highlight1,
        });
        flow.AddRange(children);

        return new Container
        {
            RelativeSizeAxes = Axes.X,
            AutoSizeAxes = Axes.Y,
            Masking = true,
            CornerRadius = 6,
            Children = new Drawable[]
            {
                new Box { RelativeSizeAxes = Axes.Both, Colour = colours.Background4 },
                flow,
            },
        };
    }

    private partial class DetectedInstallButton : ClickableContainer
    {
        private readonly Box bg;

        public DetectedInstallButton(StableInstallInfo info, Action onClick)
        {
            Action = onClick;
            RelativeSizeAxes = Axes.X;
            Height = 50;
            Masking = true;
            CornerRadius = 5;

            Children = new Drawable[]
            {
                bg = new Box { RelativeSizeAxes = Axes.Both, Colour = Color4Extensions.FromHex("#22272A") },
                new FillFlowContainer
                {
                    RelativeSizeAxes = Axes.X,
                    AutoSizeAxes = Axes.Y,
                    Direction = FillDirection.Vertical,
                    Anchor = Anchor.CentreLeft,
                    Origin = Anchor.CentreLeft,
                    Padding = new MarginPadding { Horizontal = 14 },
                    Children = new Drawable[]
                    {
                        new OsuSpriteText
                        {
                            Text = info.Path,
                            Font = OsuFont.Torus.With(size: 15, weight: FontWeight.Bold),
                            Colour = Color4.White,
                        },
                        new OsuSpriteText
                        {
                            Text = $"{info.SongFolderCount:N0} songs  ·  {info.SkinCount} skins  ·  {info.ReplayCount} replays" +
                                   (!string.IsNullOrEmpty(info.ActiveSkinFromCfg) ? $"  ·  Active skin: {info.ActiveSkinFromCfg}" : ""),
                            Font = OsuFont.Torus.With(size: 12),
                            Colour = Color4Extensions.FromHex("#B4C4CE"),
                        },
                    },
                },
            };
        }

        protected override bool OnHover(osu.Framework.Input.Events.HoverEvent e)
        {
            bg.FadeColour(Color4Extensions.FromHex("#2E4452"), 120);
            return base.OnHover(e);
        }

        protected override void OnHoverLost(osu.Framework.Input.Events.HoverLostEvent e)
        {
            bg.FadeColour(Color4Extensions.FromHex("#22272A"), 120);
            base.OnHoverLost(e);
        }
    }
}
