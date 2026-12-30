using osu.Framework.Allocation;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Input.Events;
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
/// Searchable native osu!(lazer) skin selector across built-in skins + all folders in osu!\Skins.
/// Clicking any skin hot-swaps every active playfield immediately!
/// </summary>
public partial class SkinsView : CompositeDrawable
{
    public event Action<SkinEntry>? OnSkinChosen;

    private readonly StableLibrary library;
    private OsuTextBox searchBox = null!;
    private FillFlowContainer listFlow = null!;
    private bool maniaOnly;
    private RoundedButton allBtn = null!;
    private RoundedButton maniaBtn = null!;
    private OverlayColourProvider colours = null!;

    public SkinsView(StableLibrary library)
    {
        this.library = library;
        RelativeSizeAxes = Axes.Both;
    }

    [BackgroundDependencyLoader]
    private void load(OverlayColourProvider colourProvider)
    {
        colours = colourProvider;

        InternalChildren = new Drawable[]
        {
            new Box { RelativeSizeAxes = Axes.Both, Colour = colours.Background5 },
            new GridContainer
            {
                RelativeSizeAxes = Axes.Both,
                RowDimensions = new[]
                {
                    new Dimension(GridSizeMode.Absolute, 62),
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
                                new GridContainer
                                {
                                    RelativeSizeAxes = Axes.Both,
                                    Padding = new MarginPadding { Horizontal = 16, Vertical = 11 },
                                    ColumnDimensions = new[]
                                    {
                                        new Dimension(GridSizeMode.Absolute, 180),
                                        new Dimension(),
                                        new Dimension(GridSizeMode.Absolute, 8),
                                        new Dimension(GridSizeMode.Absolute, 90),
                                        new Dimension(GridSizeMode.Absolute, 6),
                                        new Dimension(GridSizeMode.Absolute, 100),
                                    },
                                    Content = new[]
                                    {
                                        new Drawable[]
                                        {
                                            new OsuSpriteText
                                            {
                                                Anchor = Anchor.CentreLeft,
                                                Origin = Anchor.CentreLeft,
                                                Text = "Skin Selector",
                                                Font = OsuFont.Torus.With(size: 20, weight: FontWeight.Bold),
                                            },
                                            searchBox = new OsuTextBox
                                            {
                                                RelativeSizeAxes = Axes.X,
                                                Height = 40,
                                                PlaceholderText = "Search installed osu! skins...",
                                            },
                                            Empty(),
                                            allBtn = new RoundedButton
                                            {
                                                RelativeSizeAxes = Axes.X,
                                                Height = 40,
                                                Text = "All",
                                                Action = () => { maniaOnly = false; RebuildList(); },
                                            },
                                            Empty(),
                                            maniaBtn = new RoundedButton
                                            {
                                                RelativeSizeAxes = Axes.X,
                                                Height = 40,
                                                Text = "Mania",
                                                Action = () => { maniaOnly = true; RebuildList(); },
                                            },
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
                            Child = listFlow = new FillFlowContainer
                            {
                                RelativeSizeAxes = Axes.X,
                                AutoSizeAxes = Axes.Y,
                                Direction = FillDirection.Vertical,
                                Padding = new MarginPadding(16),
                                Spacing = new Vector2(0, 6),
                            },
                        },
                    },
                },
            },
        };

        searchBox.Current.BindValueChanged(_ => RebuildList());
        RebuildList();
    }

    public void RebuildList()
    {
        if (listFlow == null) return;
        allBtn.BackgroundColour = !maniaOnly ? colours.Colour3 : colours.Background2;
        maniaBtn.BackgroundColour = maniaOnly ? colours.Colour3 : colours.Background2;

        listFlow.Clear();
        string q = (searchBox.Text ?? string.Empty).Trim();

        var items = library.Skins.Where(s =>
        {
            if (maniaOnly && !s.HasMania) return false;
            if (string.IsNullOrEmpty(q)) return true;
            return s.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase)
                || s.Key.Contains(q, StringComparison.OrdinalIgnoreCase);
        });

        foreach (var skin in items)
        {
            bool active = skin.Key.Equals(library.Config.SkinName, StringComparison.OrdinalIgnoreCase);
            var captured = skin;
            listFlow.Add(new SkinRowButton(captured, active, () =>
            {
                OnSkinChosen?.Invoke(captured);
                RebuildList();
            }));
        }
    }

    private partial class SkinRowButton : ClickableContainer
    {
        private readonly Box bg;
        private readonly Color4 baseColor;

        public SkinRowButton(SkinEntry skin, bool active, Action onClick)
        {
            Action = onClick;
            RelativeSizeAxes = Axes.X;
            Height = 46;
            Masking = true;
            CornerRadius = 5;
            baseColor = active ? Color4Extensions.FromHex("#245975") : Color4Extensions.FromHex("#2E3538");

            Children = new Drawable[]
            {
                bg = new Box { RelativeSizeAxes = Axes.Both, Colour = baseColor },
                new FillFlowContainer
                {
                    AutoSizeAxes = Axes.Both,
                    Direction = FillDirection.Vertical,
                    Anchor = Anchor.CentreLeft,
                    Origin = Anchor.CentreLeft,
                    X = 14,
                    Children = new Drawable[]
                    {
                        new OsuSpriteText
                        {
                            Text = skin.DisplayName,
                            Font = OsuFont.Torus.With(size: 16, weight: FontWeight.Bold),
                            Colour = Color4.White,
                        },
                        new OsuSpriteText
                        {
                            Text = skin.IsBuiltIn ? "Built-in osu!(lazer) skin" : skin.Key,
                            Font = OsuFont.Torus.With(size: 11),
                            Colour = Color4.White.Opacity(0.55f),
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
                    X = -14,
                    Children = new Drawable[]
                    {
                        skin.HasMania
                            ? new Container
                            {
                                AutoSizeAxes = Axes.Both,
                                Masking = true,
                                CornerRadius = 4,
                                Children = new Drawable[]
                                {
                                    new Box { RelativeSizeAxes = Axes.Both, Colour = Color4Extensions.FromHex("#1462AA") },
                                    new OsuSpriteText
                                    {
                                        Text = "MANIA",
                                        Font = OsuFont.Torus.With(size: 11, weight: FontWeight.Bold),
                                        Margin = new MarginPadding { Horizontal = 6, Vertical = 3 },
                                    },
                                },
                            }
                            : Empty(),
                        active
                            ? new OsuSpriteText
                            {
                                Text = "ACTIVE",
                                Font = OsuFont.Torus.With(size: 12, weight: FontWeight.Bold),
                                Colour = Color4Extensions.FromHex("#FFE8AD"),
                                Anchor = Anchor.CentreLeft,
                                Origin = Anchor.CentreLeft,
                            }
                            : Empty(),
                    },
                },
            };
        }

        protected override bool OnHover(HoverEvent e)
        {
            bg.FadeColour(baseColor.Lighten(0.15f), 100);
            return base.OnHover(e);
        }

        protected override void OnHoverLost(HoverLostEvent e)
        {
            bg.FadeColour(baseColor, 100);
            base.OnHoverLost(e);
        }
    }
}
