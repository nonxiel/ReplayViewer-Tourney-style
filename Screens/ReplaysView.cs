using osu.Framework.Allocation;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Threading;
using osu.Game.Graphics;
using osu.Game.Graphics.Containers;
using osu.Game.Graphics.Sprites;
using osu.Game.Graphics.UserInterface;
using osu.Game.Graphics.UserInterfaceV2;
using osu.Game.Overlays;
using osuTK;
using osuTK.Graphics;

namespace OsuReplayTourney.Screens;

/// <summary>
/// Native osu!(lazer) Replays & Roster builder:
/// - Choose 1v1, 2v2, 3v3, 4v4, 5v5, 6v6
/// - Assign Team Red vs Team Blue replay slots
/// - Auto-Fill any multi-replay beatmap from osu!\Replays in 1 click
/// - Browse any .osr file from disk via osu!(lazer)'s OsuFileSelector (or drag-and-drop onto window!)
/// </summary>
public partial class ReplaysView : CompositeDrawable
{
    public event Action<int>? OnTeamSizeChanged;
    public event Action<ReplayEntry?[], ReplayEntry?[]>? OnLaunchMatch;

    private readonly StableLibrary library;
    private OverlayColourProvider colours = null!;

    private int teamSize;
    private ReplayEntry?[] redSlots = Array.Empty<ReplayEntry?>();
    private ReplayEntry?[] blueSlots = Array.Empty<ReplayEntry?>();
    private (bool isRed, int index)? focusedSlot;

    private FillFlowContainer teamSizeRow = null!;
    private FillFlowContainer redSlotsFlow = null!;
    private FillFlowContainer blueSlotsFlow = null!;
    private FillFlowContainer groupsFlow = null!;
    private OsuTextBox searchBox = null!;
    private OsuSpriteText errorBanner = null!;
    private Container filePickerOverlay = null!;
    private int modeFilter = -1; // -1 all, 0 std, 3 mania
    private RoundedButton allModeBtn = null!;
    private RoundedButton stdModeBtn = null!;
    private RoundedButton maniaModeBtn = null!;
    private RoundedButton refreshBtn = null!;
    private ScheduledDelegate? searchDebounce;
    private bool refreshBusy;

    public ReplaysView(StableLibrary library)
    {
        this.library = library;
        teamSize = Math.Clamp(library.Config.TeamSize, 1, 6);
        redSlots = new ReplayEntry?[teamSize];
        blueSlots = new ReplayEntry?[teamSize];
        RelativeSizeAxes = Axes.Both;
    }

    [BackgroundDependencyLoader]
    private void load(OverlayColourProvider colourProvider)
    {
        colours = colourProvider;

        var contentFlow = new FillFlowContainer
        {
            RelativeSizeAxes = Axes.X,
            AutoSizeAxes = Axes.Y,
            Direction = FillDirection.Vertical,
            Padding = new MarginPadding(16),
            Spacing = new Vector2(0, 12),
        };

        // Active Roster Grid (Team Red left | Team Blue right)
        contentFlow.Add(new GridContainer
        {
            RelativeSizeAxes = Axes.X,
            AutoSizeAxes = Axes.Y,
            ColumnDimensions = new[]
            {
                new Dimension(),
                new Dimension(GridSizeMode.Absolute, 12),
                new Dimension(),
            },
            RowDimensions = new[] { new Dimension(GridSizeMode.AutoSize) },
            Content = new[]
            {
                new Drawable[]
                {
                    BuildTeamRosterPanel(true, out redSlotsFlow),
                    Empty(),
                    BuildTeamRosterPanel(false, out blueSlotsFlow),
                },
            },
        });

        contentFlow.Add(errorBanner = new OsuSpriteText
        {
            Font = OsuFont.Torus.With(size: 14, weight: FontWeight.SemiBold),
            Colour = Color4Extensions.FromHex("#FF7A7A"),
            Text = string.Empty,
        });

        // Search & Filter Bar
        contentFlow.Add(new GridContainer
        {
            RelativeSizeAxes = Axes.X,
            Height = 38,
            ColumnDimensions = new[]
            {
                new Dimension(),
                new Dimension(GridSizeMode.Absolute, 8),
                new Dimension(GridSizeMode.Absolute, 65),
                new Dimension(GridSizeMode.Absolute, 6),
                new Dimension(GridSizeMode.Absolute, 65),
                new Dimension(GridSizeMode.Absolute, 6),
                new Dimension(GridSizeMode.Absolute, 75),
                new Dimension(GridSizeMode.Absolute, 8),
                new Dimension(GridSizeMode.Absolute, 102),
                new Dimension(GridSizeMode.Absolute, 6),
                new Dimension(GridSizeMode.Absolute, 96),
            },
            Content = new[]
            {
                new Drawable[]
                {
                    searchBox = new OsuTextBox
                    {
                        RelativeSizeAxes = Axes.X,
                        Height = 38,
                        PlaceholderText = "Search beatmap title, artist, or player...",
                    },
                    Empty(),
                    allModeBtn = new RoundedButton { RelativeSizeAxes = Axes.X, Height = 38, Text = "ALL", Action = () => { modeFilter = -1; RebuildGroups(); } },
                    Empty(),
                    stdModeBtn = new RoundedButton { RelativeSizeAxes = Axes.X, Height = 38, Text = "STD", Action = () => { modeFilter = 0; RebuildGroups(); } },
                    Empty(),
                    maniaModeBtn = new RoundedButton { RelativeSizeAxes = Axes.X, Height = 38, Text = "MANIA", Action = () => { modeFilter = 3; RebuildGroups(); } },
                    Empty(),
                    refreshBtn = new RoundedButton
                    {
                        RelativeSizeAxes = Axes.X,
                        Height = 38,
                        Text = "Refresh",
                        BackgroundColour = colours.Background2,
                        Action = TriggerRefreshReplaysAsync,
                    },
                    Empty(),
                    new RoundedButton
                    {
                        RelativeSizeAxes = Axes.X,
                        Height = 38,
                        Text = "+ Folder",
                        BackgroundColour = colours.Background2,
                        Action = OpenExtraReplayFolderPicker,
                    },
                },
            },
        });

        contentFlow.Add(groupsFlow = new FillFlowContainer
        {
            RelativeSizeAxes = Axes.X,
            AutoSizeAxes = Axes.Y,
            Direction = FillDirection.Vertical,
            Spacing = new Vector2(0, 10),
        });

        InternalChildren = new Drawable[]
        {
            new Box { RelativeSizeAxes = Axes.Both, Colour = colours.Background5 },
            new GridContainer
            {
                RelativeSizeAxes = Axes.Both,
                RowDimensions = new[]
                {
                    new Dimension(GridSizeMode.Absolute, 58),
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
                                new Box { RelativeSizeAxes = Axes.Both, Colour = colours.Background4 },
                                new FillFlowContainer
                                {
                                    AutoSizeAxes = Axes.Both,
                                    Direction = FillDirection.Horizontal,
                                    Spacing = new Vector2(6, 0),
                                    Anchor = Anchor.CentreLeft,
                                    Origin = Anchor.CentreLeft,
                                    X = 16,
                                    Children = new Drawable[]
                                    {
                                        new OsuSpriteText
                                        {
                                            Text = "Format:",
                                            Font = OsuFont.Torus.With(size: 14, weight: FontWeight.Bold),
                                            Colour = colours.Highlight1,
                                            Anchor = Anchor.CentreLeft,
                                            Origin = Anchor.CentreLeft,
                                            Margin = new MarginPadding { Right = 4 },
                                        },
                                        teamSizeRow = new FillFlowContainer
                                        {
                                            AutoSizeAxes = Axes.Both,
                                            Direction = FillDirection.Horizontal,
                                            Spacing = new Vector2(5, 0),
                                            Anchor = Anchor.CentreLeft,
                                            Origin = Anchor.CentreLeft,
                                        },
                                    },
                                },
                                new FillFlowContainer
                                {
                                    AutoSizeAxes = Axes.Both,
                                    Direction = FillDirection.Horizontal,
                                    Spacing = new Vector2(8, 0),
                                    Anchor = Anchor.CentreRight,
                                    Origin = Anchor.CentreRight,
                                    X = -16,
                                    Children = new Drawable[]
                                    {
                                        new RoundedButton
                                        {
                                            Width = 115,
                                            Height = 36,
                                            Text = "Browse .osr",
                                            BackgroundColour = colours.Background2,
                                            Action = OpenReplayFilePicker,
                                        },
                                        new RoundedButton
                                        {
                                            Width = 80,
                                            Height = 36,
                                            Text = "Clear",
                                            BackgroundColour = Color4Extensions.FromHex("#8A2444"),
                                            Action = ClearSlots,
                                        },
                                        new RoundedButton
                                        {
                                            Width = 148,
                                            Height = 36,
                                            Text = "Load Gameplay",
                                            Action = TriggerLaunch,
                                        },
                                    },
                                },
                            },
                        },
                    },
                    new Drawable[]
                    {
                        new OsuScrollContainer
                        {
                            RelativeSizeAxes = Axes.Both,
                            Child = contentFlow,
                        },
                    },
                },
            },
            filePickerOverlay = new Container
            {
                RelativeSizeAxes = Axes.Both,
                Alpha = 0,
            },
        };

        searchBox.Current.BindValueChanged(_ =>
        {
            searchDebounce?.Cancel();
            searchDebounce = Scheduler.AddDelayed(RebuildGroups, 160);
        });
        RebuildTeamSizeRow();
        RebuildSlotsUI();
        RebuildGroups();
    }

    public void TriggerRefreshReplaysAsync()
    {
        if (refreshBusy) return;
        refreshBusy = true;
        if (refreshBtn != null)
        {
            refreshBtn.Enabled.Value = false;
            refreshBtn.Text = "...";
        }
        errorBanner.Text = string.Empty;

        _ = Task.Run(async () =>
        {
            try
            {
                int count = await library.RefreshReplaysAsync();
                Schedule(() =>
                {
                    refreshBusy = false;
                    if (refreshBtn != null)
                    {
                        refreshBtn.Enabled.Value = true;
                        refreshBtn.Text = "Refresh";
                    }
                    // Keep existing roster slots intact if their files still exist
                    for (int i = 0; i < redSlots.Length; i++)
                    {
                        if (redSlots[i] != null && !File.Exists(redSlots[i]!.FilePath))
                            redSlots[i] = null;
                    }
                    for (int i = 0; i < blueSlots.Length; i++)
                    {
                        if (blueSlots[i] != null && !File.Exists(blueSlots[i]!.FilePath))
                            blueSlots[i] = null;
                    }
                    RebuildSlotsUI();
                    RebuildGroups();
                    errorBanner.Colour = Color4Extensions.FromHex("#88E8A8");
                    errorBanner.Text = $"Refreshed — {count:N0} replays found across {library.GetAllReplayDirectories().Count} folder(s).";
                });
            }
            catch (Exception ex)
            {
                Schedule(() =>
                {
                    refreshBusy = false;
                    if (refreshBtn != null)
                    {
                        refreshBtn.Enabled.Value = true;
                        refreshBtn.Text = "Refresh";
                    }
                    errorBanner.Colour = Color4Extensions.FromHex("#FF7A7A");
                    errorBanner.Text = ex.Message;
                });
            }
        });
    }

    private void OpenExtraReplayFolderPicker()
    {
        filePickerOverlay.Clear();
        string init = library.CurrentInstall?.ReplaysDir ?? library.CurrentInstall?.Path ?? @"C:\";
        var dirSelector = new OsuDirectorySelector(Directory.Exists(init) ? init : @"C:\")
        {
            RelativeSizeAxes = Axes.Both,
        };

        filePickerOverlay.AddRange(new Drawable[]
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
                        new Dimension(GridSizeMode.Absolute, 46),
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
                                        X = 16,
                                        Text = "Add Another Replay Folder",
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
                                                Width = 100,
                                                Height = 36,
                                                Text = "Cancel",
                                                BackgroundColour = Color4Extensions.FromHex("#394246"),
                                                Action = () => filePickerOverlay.FadeOut(150),
                                            },
                                            new RoundedButton
                                            {
                                                Width = 160,
                                                Height = 36,
                                                Text = "+ Add This Folder",
                                                Action = () =>
                                                {
                                                    string? chosen = dirSelector.CurrentPath.Value?.FullName;
                                                    filePickerOverlay.FadeOut(150);
                                                    if (!string.IsNullOrEmpty(chosen))
                                                    {
                                                        library.AddExtraReplayPath(chosen);
                                                        TriggerRefreshReplaysAsync();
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
        filePickerOverlay.FadeIn(150);
    }

    public void SetTeamSize(int n)
    {
        n = Math.Clamp(n, 1, 6);
        teamSize = n;
        var nr = new ReplayEntry?[n];
        var nb = new ReplayEntry?[n];
        Array.Copy(redSlots, nr, Math.Min(redSlots.Length, n));
        Array.Copy(blueSlots, nb, Math.Min(blueSlots.Length, n));
        redSlots = nr;
        blueSlots = nb;
        if (teamSizeRow != null)
        {
            RebuildTeamSizeRow();
            RebuildSlotsUI();
        }
    }

    public void SetFocusSlot(bool isRed, int index)
    {
        focusedSlot = (isRed, index);
        RebuildSlotsUI();
    }

    public void SetError(string msg)
    {
        if (errorBanner != null) errorBanner.Text = msg;
    }

    public void AssignDroppedReplays(IEnumerable<ReplayEntry> entries)
    {
        var list = entries.ToList();
        if (list.Count == 0) return;

        if (list.Count > teamSize * 2)
        {
            int needed = Math.Clamp((int)Math.Ceiling(list.Count / 2.0), 1, 6);
            SetTeamSize(needed);
            OnTeamSizeChanged?.Invoke(needed);
        }

        foreach (var rep in list)
            AssignNextFree(rep);

        RebuildSlotsUI();
        RebuildGroups();
    }

    private void AssignNextFree(ReplayEntry rep, bool? preferredRed = null)
    {
        if (focusedSlot.HasValue && (!preferredRed.HasValue || preferredRed.Value == focusedSlot.Value.isRed))
        {
            var (isRed, idx) = focusedSlot.Value;
            var arr = isRed ? redSlots : blueSlots;
            if (idx >= 0 && idx < arr.Length)
                arr[idx] = rep;

            // Auto-advance focus slot
            int nextIdx = Array.FindIndex(arr, idx + 1, x => x == null);
            if (nextIdx >= 0) focusedSlot = (isRed, nextIdx);
            else
            {
                var other = isRed ? blueSlots : redSlots;
                int oe = Array.FindIndex(other, x => x == null);
                focusedSlot = oe >= 0 ? (!isRed, oe) : null;
            }
            RebuildSlotsUI();
            return;
        }

        bool useRed = preferredRed ?? (redSlots.Count(x => x != null) <= blueSlots.Count(x => x != null));
        var target = useRed ? redSlots : blueSlots;
        int empty = Array.FindIndex(target, x => x == null);
        target[empty >= 0 ? empty : target.Length - 1] = rep;
        RebuildSlotsUI();
    }

    private void ClearSlots()
    {
        redSlots = new ReplayEntry?[teamSize];
        blueSlots = new ReplayEntry?[teamSize];
        focusedSlot = null;
        errorBanner.Text = string.Empty;
        RebuildSlotsUI();
    }

    private void TriggerLaunch()
    {
        errorBanner.Text = string.Empty;
        if (!redSlots.Any(x => x != null) && !blueSlots.Any(x => x != null))
        {
            errorBanner.Text = "Assign at least one .osr replay (or click Auto-Fill on any beatmap below).";
            return;
        }
        OnLaunchMatch?.Invoke(redSlots.ToArray(), blueSlots.ToArray());
    }

    private Container BuildTeamRosterPanel(bool isRed, out FillFlowContainer slotsFlow)
    {
        slotsFlow = new FillFlowContainer
        {
            RelativeSizeAxes = Axes.X,
            AutoSizeAxes = Axes.Y,
            Direction = FillDirection.Vertical,
            Padding = new MarginPadding(8),
            Spacing = new Vector2(0, 6),
        };

        return new Container
        {
            RelativeSizeAxes = Axes.X,
            AutoSizeAxes = Axes.Y,
            Masking = true,
            CornerRadius = 5,
            Children = new Drawable[]
            {
                new Box { RelativeSizeAxes = Axes.Both, Colour = colours.Background4 },
                new FillFlowContainer
                {
                    RelativeSizeAxes = Axes.X,
                    AutoSizeAxes = Axes.Y,
                    Direction = FillDirection.Vertical,
                    Children = new Drawable[]
                    {
                        new Container
                        {
                            RelativeSizeAxes = Axes.X,
                            Height = 28,
                            Children = new Drawable[]
                            {
                                new Box
                                {
                                    RelativeSizeAxes = Axes.Both,
                                    Colour = isRed ? Color4Extensions.FromHex("#AA1414") : Color4Extensions.FromHex("#1462AA"),
                                },
                                new OsuSpriteText
                                {
                                    Anchor = Anchor.CentreLeft,
                                    Origin = Anchor.CentreLeft,
                                    X = 10,
                                    Text = isRed ? library.Config.RedTeamName.ToUpperInvariant() : library.Config.BlueTeamName.ToUpperInvariant(),
                                    Font = OsuFont.Torus.With(size: 13, weight: FontWeight.Bold),
                                },
                            },
                        },
                        slotsFlow,
                    },
                },
            },
        };
    }

    private void RebuildTeamSizeRow()
    {
        if (teamSizeRow == null) return;
        teamSizeRow.Clear();
        for (int n = 1; n <= 6; n++)
        {
            int captured = n;
            teamSizeRow.Add(new RoundedButton
            {
                Width = 52,
                Height = 32,
                Text = $"{captured}v{captured}",
                BackgroundColour = teamSize == captured ? colours.Colour3 : colours.Background2,
                Action = () =>
                {
                    SetTeamSize(captured);
                    library.Config.TeamSize = captured;
                    library.SaveConfig();
                    OnTeamSizeChanged?.Invoke(captured);
                },
            });
        }
    }

    private void RebuildSlotsUI()
    {
        if (redSlotsFlow == null || blueSlotsFlow == null) return;
        FillTeam(true, redSlots, redSlotsFlow);
        FillTeam(false, blueSlots, blueSlotsFlow);
    }

    private void FillTeam(bool isRed, ReplayEntry?[] arr, FillFlowContainer flow)
    {
        flow.Clear();
        for (int i = 0; i < arr.Length; i++)
        {
            int idx = i;
            var rep = arr[i];
            bool focused = focusedSlot.HasValue && focusedSlot.Value.isRed == isRed && focusedSlot.Value.index == idx;

            var row = new Container
            {
                RelativeSizeAxes = Axes.X,
                Height = 40,
                Masking = true,
                CornerRadius = 4,
                BorderThickness = focused ? 2 : 0,
                BorderColour = colours.Highlight1,
                Children = new Drawable[]
                {
                    new Box { RelativeSizeAxes = Axes.Both, Colour = focused ? Color4Extensions.FromHex("#223B4B") : colours.Background6 },
                    new ClickableContainer
                    {
                        RelativeSizeAxes = Axes.Both,
                        Action = () => { focusedSlot = (isRed, idx); RebuildSlotsUI(); },
                        Child = new FillFlowContainer
                        {
                            AutoSizeAxes = Axes.Both,
                            Direction = FillDirection.Vertical,
                            Anchor = Anchor.CentreLeft,
                            Origin = Anchor.CentreLeft,
                            X = 10,
                            Children = rep != null
                                ? new Drawable[]
                                {
                                    new OsuSpriteText
                                    {
                                        Text = $"#{idx + 1}  {rep.PlayerName}  [{rep.ModsShort}]  ({rep.ModeName})",
                                        Font = OsuFont.Torus.With(size: 14, weight: FontWeight.Bold),
                                        Colour = Color4.White,
                                    },
                                    new OsuSpriteText
                                    {
                                        Text = rep.Beatmap != null ? $"{rep.Beatmap.Title} [{rep.Beatmap.Difficulty}]" : rep.FileName,
                                        Font = OsuFont.Torus.With(size: 11),
                                        Colour = colours.Light4,
                                    },
                                }
                                : new Drawable[]
                                {
                                    new OsuSpriteText
                                    {
                                        Text = focused ? $"#{idx + 1}  Select replay below or drop .osr..." : $"#{idx + 1}  Empty slot (click to target)",
                                        Font = OsuFont.Torus.With(size: 13),
                                        Colour = colours.Light4,
                                    },
                                },
                        },
                    },
                    rep != null
                        ? new RoundedButton
                        {
                            Width = 28,
                            Height = 26,
                            Anchor = Anchor.CentreRight,
                            Origin = Anchor.CentreRight,
                            X = -6,
                            Text = "X",
                            BackgroundColour = colours.Background3,
                            Action = () => { arr[idx] = null; RebuildSlotsUI(); },
                        }
                        : Empty(),
                },
            };

            flow.Add(row);
        }
    }

    public void RebuildGroups()
    {
        if (groupsFlow == null) return;
        allModeBtn.BackgroundColour = modeFilter == -1 ? colours.Colour3 : colours.Background2;
        stdModeBtn.BackgroundColour = modeFilter == 0 ? colours.Colour3 : colours.Background2;
        maniaModeBtn.BackgroundColour = modeFilter == 3 ? colours.Colour3 : colours.Background2;

        groupsFlow.Clear();
        string q = (searchBox.Text ?? string.Empty).Trim();

        var filtered = library.ReplayGroups.Where(g =>
        {
            if (modeFilter >= 0 && g.Mode != modeFilter) return false;
            if (string.IsNullOrEmpty(q)) return true;
            if (g.Beatmap != null &&
                (g.Beatmap.Title.Contains(q, StringComparison.OrdinalIgnoreCase)
                 || g.Beatmap.Artist.Contains(q, StringComparison.OrdinalIgnoreCase)
                 || g.Beatmap.Difficulty.Contains(q, StringComparison.OrdinalIgnoreCase)))
                return true;
            return g.Replays.Any(r => r.PlayerName.Contains(q, StringComparison.OrdinalIgnoreCase) || r.FileName.Contains(q, StringComparison.OrdinalIgnoreCase));
        }).Take(45);

        foreach (var grp in filtered)
        {
            var capturedGrp = grp;
            int autoN = Math.Clamp(grp.Replays.Count / 2, 1, 4);

            var repFlow = new FillFlowContainer
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Direction = FillDirection.Vertical,
                Padding = new MarginPadding(6),
                Spacing = new Vector2(0, 4),
            };

            foreach (var rep in grp.Replays.Take(12))
            {
                var capturedRep = rep;
                repFlow.Add(new Container
                {
                    RelativeSizeAxes = Axes.X,
                    Height = 34,
                    Children = new Drawable[]
                    {
                        new Box { RelativeSizeAxes = Axes.Both, Colour = colours.Background5 },
                        new OsuSpriteText
                        {
                            Anchor = Anchor.CentreLeft,
                            Origin = Anchor.CentreLeft,
                            X = 10,
                            Text = $"{rep.PlayerName}   [{rep.ModsShort}]   {rep.Score:N0}   {rep.Accuracy:0.00}%   {rep.MaxCombo}x",
                            Font = OsuFont.Torus.With(size: 13, weight: FontWeight.SemiBold, fixedWidth: false),
                            Colour = Color4.White,
                        },
                        new FillFlowContainer
                        {
                            AutoSizeAxes = Axes.Both,
                            Direction = FillDirection.Horizontal,
                            Spacing = new Vector2(6, 0),
                            Anchor = Anchor.CentreRight,
                            Origin = Anchor.CentreRight,
                            X = -8,
                            Children = new Drawable[]
                            {
                                new RoundedButton
                                {
                                    Width = 64,
                                    Height = 26,
                                    Text = "+ Red",
                                    BackgroundColour = Color4Extensions.FromHex("#AA1414"),
                                    Action = () => AssignNextFree(capturedRep, true),
                                },
                                new RoundedButton
                                {
                                    Width = 64,
                                    Height = 26,
                                    Text = "+ Blue",
                                    BackgroundColour = Color4Extensions.FromHex("#1462AA"),
                                    Action = () => AssignNextFree(capturedRep, false),
                                },
                            },
                        },
                    },
                });
            }

            string mapTitle = grp.Beatmap != null
                ? $"[{grp.ModeName}{(grp.Mode == 3 ? $" {(int)Math.Round(grp.Beatmap.CS)}K" : "")}]  {grp.Beatmap.Artist} - {grp.Beatmap.Title} [{grp.Beatmap.Difficulty}]"
                : $"[{grp.ModeName}]  Unknown Beatmap ({grp.BeatmapMd5[..Math.Min(10, grp.BeatmapMd5.Length)]})";

            groupsFlow.Add(new Container
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Masking = true,
                CornerRadius = 5,
                Children = new Drawable[]
                {
                    new Box { RelativeSizeAxes = Axes.Both, Colour = colours.Background4 },
                    new FillFlowContainer
                    {
                        RelativeSizeAxes = Axes.X,
                        AutoSizeAxes = Axes.Y,
                        Direction = FillDirection.Vertical,
                        Children = new Drawable[]
                        {
                            new Container
                            {
                                RelativeSizeAxes = Axes.X,
                                Height = 36,
                                Children = new Drawable[]
                                {
                                    new Box { RelativeSizeAxes = Axes.Both, Colour = colours.Background3 },
                                    new OsuSpriteText
                                    {
                                        Anchor = Anchor.CentreLeft,
                                        Origin = Anchor.CentreLeft,
                                        X = 12,
                                        Text = mapTitle,
                                        Font = OsuFont.Torus.With(size: 14, weight: FontWeight.Bold),
                                        Colour = grp.HasBeatmapFile ? Color4.White : Color4Extensions.FromHex("#FFCC66"),
                                    },
                                    grp.HasBeatmapFile
                                        ? new RoundedButton
                                        {
                                            Width = 126,
                                            Height = 28,
                                            Anchor = Anchor.CentreRight,
                                            Origin = Anchor.CentreRight,
                                            X = -8,
                                            Text = $"Auto-Fill {autoN}v{autoN}",
                                            Action = () => AutoFillGroup(capturedGrp),
                                        }
                                        : Empty(),
                                },
                            },
                            repFlow,
                        },
                    },
                },
            });
        }
    }

    private void AutoFillGroup(ReplayGroupEntry grp)
    {
        if (grp.Replays.Count == 0) return;
        int n = Math.Clamp(grp.Replays.Count / 2, 1, 4);
        SetTeamSize(n);
        library.Config.TeamSize = n;
        library.SaveConfig();
        OnTeamSizeChanged?.Invoke(n);

        for (int i = 0; i < n; i++)
        {
            redSlots[i] = grp.Replays[Math.Min(i * 2, grp.Replays.Count - 1)];
            blueSlots[i] = grp.Replays[Math.Min(i * 2 + 1, grp.Replays.Count - 1)];
        }
        errorBanner.Text = string.Empty;
        RebuildSlotsUI();
    }

    private void OpenReplayFilePicker()
    {
        filePickerOverlay.Clear();
        string init = library.CurrentInstall?.ReplaysDir ?? library.CurrentInstall?.Path ?? @"C:\";
        var picker = new OsuFileSelector(Directory.Exists(init) ? init : null, new[] { ".osr", ".osu" })
        {
            RelativeSizeAxes = Axes.Both,
        };

        picker.CurrentFile.BindValueChanged(e =>
        {
            var f = e.NewValue;
            if (f == null || !f.Exists) return;
            filePickerOverlay.FadeOut(150);
            if (f.Extension.Equals(".osr", StringComparison.OrdinalIgnoreCase))
            {
                var entry = library.AddExternalReplay(f.FullName);
                if (entry != null)
                {
                    AssignNextFree(entry);
                    RebuildGroups();
                }
            }
            else if (f.Extension.Equals(".osu", StringComparison.OrdinalIgnoreCase))
            {
                library.AddCustomBeatmap(f.FullName);
                RebuildGroups();
            }
        });

        filePickerOverlay.AddRange(new Drawable[]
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
                            new Dimension(GridSizeMode.Absolute, 46),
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
                                        new Box { RelativeSizeAxes = Axes.Both, Colour = Color4Extensions.FromHex("#22272A") },
                                        new OsuSpriteText
                                        {
                                            Anchor = Anchor.CentreLeft,
                                            Origin = Anchor.CentreLeft,
                                            X = 16,
                                            Text = "Pick an .osr Replay (or .osu Beatmap)",
                                            Font = OsuFont.Torus.With(size: 18, weight: FontWeight.Bold),
                                        },
                                        new RoundedButton
                                        {
                                            Width = 90,
                                            Height = 32,
                                            Anchor = Anchor.CentreRight,
                                            Origin = Anchor.CentreRight,
                                            X = -12,
                                            Text = "Close",
                                            BackgroundColour = Color4Extensions.FromHex("#394246"),
                                            Action = () => filePickerOverlay.FadeOut(150),
                                        },
                                    },
                                },
                            },
                            new Drawable[] { picker },
                        },
                    },
                },
            },
        });
        filePickerOverlay.FadeIn(150);
    }
}
