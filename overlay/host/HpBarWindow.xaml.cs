using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;

namespace NornOverlayHost;

public partial class HpBarWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_LAYERED = 0x00080000;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;

    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOACTIVATE = 0x0010;

    private static readonly List<LiveEnemy> PreviewEnemies = new()
    {
        new LiveEnemy
        {
            Uid = 9901,
            Ptr = 1,
            Name = "Corrosive Hannibal",
            Size = "Large",
            Hp = 17920,
            MaxHp = 28000,
            HpPct = 64.0,
            Alive = true,
            LowHp = false,
            Enraged = true,
            Bonds = new List<LiveBond>
            {
                new() { Idx = 0, Label = "Head", Hp = 0, MaxHp = 3200, Pct = 0, Broken = true },
                new() { Idx = 1, Label = "Scale", Hp = 1368, MaxHp = 3600, Pct = 38, Broken = false },
                new() { Idx = 2, Label = "Gauntlet", Hp = 2800, MaxHp = 2800, Pct = 100, Broken = false },
            },
            Statuses = new List<LiveStatus>
            {
                new() { Id = "hold", Label = "HOLD", Sec = 5.2, Pct = 74 },
            },
        },
        new LiveEnemy
        {
            Uid = 9902,
            Ptr = 2,
            Name = "Aether",
            Size = "Large",
            Hp = 5280,
            MaxHp = 24000,
            HpPct = 22.0,
            Alive = true,
            LowHp = true,
            Enraged = false,
            Bonds = new List<LiveBond>
            {
                new() { Idx = 0, Label = "Head", Hp = 1620, MaxHp = 2700, Pct = 60, Broken = false },
                new() { Idx = 1, Label = "Wing", Hp = 0, MaxHp = 2400, Pct = 0, Broken = true },
            },
            Statuses = new List<LiveStatus>
            {
                new() { Id = "venom", Label = "VENOM", Sec = 16.4, Pct = 66 },
            },
        },
    };

    private readonly TelemetryClient _client;
    private IntPtr _hwnd = IntPtr.Zero;
    private bool _moveMode;
    private bool _wantsVisible;
    private bool _parentHidden;
    private double _anchorCenterX;
    private double _anchorTop;
    private bool _hasAnchor;
    private TelemetryState? _latestState;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(
        IntPtr hWnd,
        IntPtr hWndInsertAfter,
        int x,
        int y,
        int cx,
        int cy,
        uint uFlags);

    public HpBarWindow(TelemetryClient client)
    {
        InitializeComponent();
        _client = client;
        Opacity = 0.0;
    }

    private async void HpBarWindow_Loaded(object sender, RoutedEventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        ApplyWindowInteractivity(interactive: false);
        await ApplyInitialPositionAsync();

        _client.StateUpdated += OnStateUpdated;
        if (_client.Latest != null)
        {
            OnStateUpdated(_client.Latest);
        }
    }

    private async Task ApplyInitialPositionAsync()
    {
        double? savedCenterX = null;
        double? savedY = null;
        int[]? gameRect = null;

        using (var doc = await _client.GetWindowGeometryAsync())
        {
            if (doc != null)
            {
                if (doc.RootElement.TryGetProperty("saved", out var saved))
                {
                    if (saved.TryGetProperty("hpBarX", out var sx) && sx.ValueKind == JsonValueKind.Number)
                        savedCenterX = sx.GetDouble();
                    if (saved.TryGetProperty("hpBarY", out var sy) && sy.ValueKind == JsonValueKind.Number)
                        savedY = sy.GetDouble();
                }
                if (doc.RootElement.TryGetProperty("game", out var game) &&
                    game.TryGetProperty("rect", out var gr) &&
                    gr.ValueKind == JsonValueKind.Array &&
                    gr.GetArrayLength() == 4)
                {
                    gameRect = new[] { gr[0].GetInt32(), gr[1].GetInt32(), gr[2].GetInt32(), gr[3].GetInt32() };
                }
            }
        }

        var dpiScale = GetDpiScale();
        double workL = SystemParameters.VirtualScreenLeft;
        double workT = SystemParameters.VirtualScreenTop;
        double workW = SystemParameters.VirtualScreenWidth;
        double workH = SystemParameters.VirtualScreenHeight;

        if (savedCenterX.HasValue && savedY.HasValue &&
            savedCenterX.Value >= workL && savedCenterX.Value <= workL + workW &&
            savedY.Value >= workT - 10 && savedY.Value <= workT + workH - 40)
        {
            _anchorCenterX = savedCenterX.Value;
            _anchorTop = savedY.Value;
        }
        else
        {
            ApplySafeDockCoords(gameRect, dpiScale);
        }

        _hasAnchor = true;
        ApplyCenteredBounds(Width, Height);
    }

    private void ApplySafeDockCoords(int[]? gameRect, (double x, double y) dpiScale)
    {
        // Zero-collision GE2RB safe dock: Bottom-Center (completely clear of top-left Player HP/OP/ST bars)
        if (gameRect != null)
        {
            double gl = gameRect[0] / dpiScale.x;
            double gt = gameRect[1] / dpiScale.y;
            double gr = gameRect[2] / dpiScale.x;
            double gb = gameRect[3] / dpiScale.y;
            _anchorCenterX = (gl + gr) / 2.0;
            _anchorTop = Math.Max(gt + 120.0, gb - 124.0);
        }
        else
        {
            _anchorCenterX = SystemParameters.WorkArea.Left + SystemParameters.WorkArea.Width / 2.0;
            _anchorTop = Math.Max(SystemParameters.WorkArea.Top + 120.0, SystemParameters.WorkArea.Bottom - 124.0);
        }
    }

    public async Task ResetToSafeDockAsync()
    {
        int[]? gameRect = null;
        using (var doc = await _client.GetWindowGeometryAsync())
        {
            if (doc != null &&
                doc.RootElement.TryGetProperty("game", out var game) &&
                game.TryGetProperty("rect", out var gr) &&
                gr.ValueKind == JsonValueKind.Array &&
                gr.GetArrayLength() == 4)
            {
                gameRect = new[] { gr[0].GetInt32(), gr[1].GetInt32(), gr[2].GetInt32(), gr[3].GetInt32() };
            }
        }

        ApplySafeDockCoords(gameRect, GetDpiScale());
        _hasAnchor = true;
        ApplyCenteredBounds(Width, Height);
        await SavePositionAsync();
    }

    private (double x, double y) GetDpiScale()
    {
        var src = PresentationSource.FromVisual(this);
        if (src?.CompositionTarget != null)
        {
            return (src.CompositionTarget.TransformToDevice.M11, src.CompositionTarget.TransformToDevice.M22);
        }
        return (1.0, 1.0);
    }

    private void ApplyCenteredBounds(double width, double height)
    {
        Width = Math.Clamp(width, 320, 960);
        Height = Math.Clamp(height, 88, 320);

        if (!_hasAnchor) return;

        double minL = SystemParameters.VirtualScreenLeft + 8;
        double maxL = SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - Width - 8;
        double minT = SystemParameters.VirtualScreenTop + 4;
        double maxT = SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - Height - 8;

        Left = Math.Clamp(_anchorCenterX - Width / 2.0, minL, Math.Max(minL, maxL));
        Top = Math.Clamp(_anchorTop, minT, Math.Max(minT, maxT));
    }

    private void OnStateUpdated(TelemetryState st)
    {
        _latestState = st;
        RenderHpStrip(st);
    }

    private void RenderHpStrip(TelemetryState st)
    {
        bool inField = st.Field?.InField == true;
        bool moveMode = st.HpBarMoveMode;
        var liveEnemies = st.Field?.Enemies ?? new List<LiveEnemy>();

        List<LiveEnemy> displayed;
        bool isPreview = false;
        var instanceTags = new Dictionary<string, string>();

        if (inField && liveEnemies.Count > 0)
        {
            var alive = liveEnemies.Where(e => e.Alive).ToList();
            bool hasMajor = alive.Any(e => !string.Equals(e.Size, "Small", StringComparison.OrdinalIgnoreCase));
            displayed = (st.ShowSmallEnemies || !hasMajor)
                ? alive
                : alive.Where(e => !string.Equals(e.Size, "Small", StringComparison.OrdinalIgnoreCase)).ToList();

            var totals = new Dictionary<string, int>();
            foreach (var e in displayed)
                totals[e.Name] = totals.GetValueOrDefault(e.Name) + 1;
            var seen = new Dictionary<string, int>();
            foreach (var e in displayed)
            {
                seen[e.Name] = seen.GetValueOrDefault(e.Name) + 1;
                if (totals[e.Name] > 1)
                    instanceTags[$"{e.Uid}-{e.Ptr}"] = $"#{seen[e.Name]}";
            }
        }
        else if (moveMode)
        {
            displayed = PreviewEnemies;
            isPreview = true;
        }
        else
        {
            displayed = new List<LiveEnemy>();
        }

        _moveMode = moveMode;
        _wantsVisible = moveMode || displayed.Count > 0;

        if (!_wantsVisible)
        {
            ContentStack.Children.Clear();
            RefreshVisibilityAndInteractivity();
            return;
        }

        int count = displayed.Count;
        int rows = count <= 3 ? 1 : (int)Math.Ceiling(count / 3.0);
        bool hasFooter = displayed.Any(e => (e.Bonds?.Count ?? 0) > 0 || (e.Statuses?.Count ?? 0) > 0);
        int survPhase = st.Briefing?.Mission?.SurvivalPhase ?? 0;
        int survTotal = st.Briefing?.Mission?.SurvivalTotal ?? 0;

        double desiredW = count <= 1 ? 436 : (count == 2 ? 684 : 884);
        double baseRowH = hasFooter ? 86 : 62;
        double headerH = moveMode ? 40 : (survPhase > 0 ? 26 : 8);
        double desiredH = Math.Min(280, headerH + rows * baseRowH + 18);
        ApplyCenteredBounds(desiredW, desiredH);

        double alpha = Math.Clamp(st.Opacity, 0.0, 0.95);
        bool isGhostGlass = alpha < 0.16;
        bool isGhostText = alpha < 0.30;
        byte glassA = (byte)Math.Round(alpha * 255);
        var glassBrush = NornPalette.Freeze(Color.FromArgb(glassA, 8, 11, 16));

        // Move frame decoration
        if (moveMode)
        {
            MoveFrame.Background = NornPalette.Freeze(Color.FromArgb(148, 8, 11, 16));
            MoveFrame.BorderBrush = NornPalette.Freeze(Color.FromArgb(195, 251, 191, 36));
            MoveFrame.BorderThickness = new Thickness(1.5);
            MoveFrame.Padding = new Thickness(8);
            RootGrid.Cursor = Cursors.SizeAll;
        }
        else
        {
            MoveFrame.Background = Brushes.Transparent;
            MoveFrame.BorderBrush = Brushes.Transparent;
            MoveFrame.BorderThickness = new Thickness(0);
            MoveFrame.Padding = new Thickness(0);
            RootGrid.Cursor = Cursors.Arrow;
        }

        ContentStack.Children.Clear();

        // 1. Reposition Handle Bar (Move Mode only)
        if (moveMode)
        {
            var bar = new DockPanel
            {
                LastChildFill = true,
                Margin = new Thickness(0, 0, 0, 6),
            };
            var barBorder = new Border
            {
                Background = NornPalette.Freeze(Color.FromArgb(235, 12, 17, 25)),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(8, 4, 8, 4),
                Child = bar,
            };

            var doneBtn = NornPalette.MakeClickablePill(
                "Done",
                NornPalette.Emerald200,
                NornPalette.Freeze(Color.FromArgb(70, 16, 185, 129)),
                ghostText: false,
                onClick: () => _ = _client.PostConfigAsync(new { hpBarMoveMode = false }),
                tooltip: "Lock Boss HP Strip position",
                fontSize: 10);
            DockPanel.SetDock(doneBtn, Dock.Right);
            bar.Children.Add(doneBtn);

            bar.Children.Add(new NornText
            {
                Text = $"::: DRAG BOSS HP STRIP · {(isPreview ? "PREVIEW" : "LIVE")}",
                FontFamily = NornPalette.FontMono,
                FontSize = 10,
                FontWeight = FontWeights.Bold,
                Foreground = NornPalette.Amber200,
                VerticalAlignment = VerticalAlignment.Center,
            });
            ContentStack.Children.Add(barBorder);
        }
        else if (survPhase > 0)
        {
            var pillStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            pillStack.Children.Add(new Ellipse
            {
                Width = 6,
                Height = 6,
                Fill = NornPalette.Amber400,
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center,
            });
            string missionName = st.Briefing?.Mission?.Name ?? "";
            string label = string.IsNullOrEmpty(missionName)
                ? $"PHASE {survPhase} / {survTotal}"
                : $"PHASE {survPhase} / {survTotal} · {missionName}";
            pillStack.Children.Add(new NornText
            {
                Text = label,
                FontFamily = NornPalette.FontMono,
                FontSize = 10,
                FontWeight = FontWeights.Bold,
                Foreground = NornPalette.Amber300,
                GhostOutline = isGhostText,
            });
            ContentStack.Children.Add(new Border
            {
                Background = NornPalette.Freeze(Color.FromArgb((byte)Math.Round(Math.Min(0.85, alpha) * 255), 8, 11, 16)),
                CornerRadius = new CornerRadius(99),
                Padding = new Thickness(10, 2, 10, 2),
                Margin = new Thickness(0, 0, 0, 5),
                HorizontalAlignment = HorizontalAlignment.Center,
                Child = pillStack,
            });
        }

        // 2. Boss Cards WrapPanel
        bool isSolo = count == 1;
        double cardW = isSolo ? 404 : (count == 2 ? 316 : 274);
        var wrap = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            MaxWidth = desiredW - 12,
        };

        foreach (var enemy in displayed)
        {
            string key = $"{enemy.Uid}-{enemy.Ptr}";
            instanceTags.TryGetValue(key, out string? tag);
            wrap.Children.Add(BuildBossCard(enemy, tag, isSolo, cardW, glassBrush, isGhostGlass, isGhostText));
        }

        ContentStack.Children.Add(wrap);
        RefreshVisibilityAndInteractivity();
    }

    private static Border BuildBossCard(
        LiveEnemy enemy,
        string? tag,
        bool isSolo,
        double cardW,
        SolidColorBrush glassBrush,
        bool isGhostGlass,
        bool isGhostText)
    {
        var (barGrad, pctBrush, railColor) = NornPalette.HpPalette(enemy.HpPct, enemy.LowHp);
        bool isEnraged = enemy.Enraged;
        Color leftRail = isEnraged ? Color.FromRgb(230, 57, 70) : railColor;

        var outer = new Border
        {
            Width = cardW,
            Margin = new Thickness(4, 0, 4, 6),
            CornerRadius = new CornerRadius(6),
            Background = glassBrush,
            BorderBrush = isEnraged
                ? NornPalette.BorderEnraged
                : (isGhostGlass ? NornPalette.BorderGhost : NornPalette.BorderGlass),
            BorderThickness = new Thickness(isEnraged || !isGhostGlass ? 1 : 0),
            ClipToBounds = true,
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var rail = new Border { Background = NornPalette.Freeze(leftRail) };
        Grid.SetColumn(rail, 0);
        grid.Children.Add(rail);

        var body = new StackPanel { Margin = new Thickness(10, 6, 10, 6) };
        Grid.SetColumn(body, 1);
        grid.Children.Add(body);

        // Row 1: Enemy Name + Tag + ENRGD + HP Readout
        var row1 = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 5) };

        string curStr = isSolo ? enemy.Hp.ToString("N0", CultureInfo.InvariantCulture) : NornPalette.FormatCompactHp(enemy.Hp);
        string maxStr = isSolo ? enemy.MaxHp.ToString("N0", CultureInfo.InvariantCulture) : NornPalette.FormatCompactHp(enemy.MaxHp);

        var hpRight = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom };
        hpRight.Children.Add(new NornText
        {
            Text = curStr,
            FontFamily = NornPalette.FontMono,
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Foreground = NornPalette.Slate200,
            GhostOutline = isGhostText,
        });
        hpRight.Children.Add(new NornText
        {
            Text = $"/{maxStr}",
            FontFamily = NornPalette.FontMono,
            FontSize = 10,
            Foreground = NornPalette.Faint(isGhostText),
            GhostOutline = isGhostText,
            Margin = new Thickness(0, 0, 5, 0),
        });
        hpRight.Children.Add(new NornText
        {
            Text = $"{Math.Round(enemy.HpPct)}%",
            FontFamily = NornPalette.FontMono,
            FontSize = 11,
            FontWeight = FontWeights.Bold,
            Foreground = pctBrush,
            GhostOutline = isGhostText,
        });
        DockPanel.SetDock(hpRight, Dock.Right);
        row1.Children.Add(hpRight);

        var leftInfo = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        leftInfo.Children.Add(new NornText
        {
            Text = enemy.Name,
            FontFamily = NornPalette.FontDisplay,
            FontSize = 14,
            FontWeight = FontWeights.Bold,
            Foreground = NornPalette.White,
            GhostOutline = isGhostText,
            MaxWidth = cardW - 145,
        });
        if (!string.IsNullOrEmpty(tag))
        {
            var tagPill = NornPalette.MakePill(
                tag,
                NornPalette.Slate200,
                NornPalette.Freeze(Color.FromArgb(40, 255, 255, 255)),
                isGhostText,
                fontSize: 8.5,
                padding: new Thickness(4, 0.5, 4, 0.5));
            tagPill.Margin = new Thickness(5, 0, 0, 0);
            leftInfo.Children.Add(tagPill);
        }
        if (isEnraged)
        {
            var enrPill = NornPalette.MakePill(
                "ENRGD",
                NornPalette.Rose200,
                NornPalette.Freeze(Color.FromArgb(75, 244, 63, 94)),
                isGhostText,
                fontSize: 8.5,
                padding: new Thickness(5, 0.5, 5, 0.5));
            enrPill.Margin = new Thickness(5, 0, 0, 0);
            leftInfo.Children.Add(enrPill);
        }
        row1.Children.Add(leftInfo);
        body.Children.Add(row1);

        // Row 2: Segmented HP Bar with 25% / 50% / 75% Ticks
        double barInnerW = cardW - 24;
        double fillPct = Math.Clamp(enemy.HpPct, 0, 100) / 100.0;
        var barTrack = new Border
        {
            Height = 8,
            CornerRadius = new CornerRadius(4),
            Background = NornPalette.Freeze(Color.FromArgb((byte)(isGhostText ? 215 : 180), 0, 0, 0)),
            BorderBrush = isGhostText ? NornPalette.Freeze(Color.FromArgb(190, 0, 0, 0)) : null,
            BorderThickness = isGhostText ? new Thickness(1) : new Thickness(0),
            ClipToBounds = true,
        };
        var barGrid = new Grid();
        var fillBorder = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            Width = Math.Max(0, barInnerW * fillPct),
            CornerRadius = new CornerRadius(4),
            Background = barGrad,
        };
        fillBorder.Child = new Border
        {
            Height = 2,
            VerticalAlignment = VerticalAlignment.Top,
            Background = NornPalette.Freeze(Color.FromArgb(65, 255, 255, 255)),
            CornerRadius = new CornerRadius(2),
        };
        barGrid.Children.Add(fillBorder);

        // 25% / 50% / 75% tick marks
        var tickGrid = new Grid();
        for (int i = 0; i < 4; i++)
            tickGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int i = 1; i <= 3; i++)
        {
            var tick = new Rectangle
            {
                Width = 1,
                HorizontalAlignment = HorizontalAlignment.Left,
                Fill = NornPalette.Freeze(Color.FromArgb((byte)(i == 2 ? 170 : 140), 0, 0, 0)),
            };
            Grid.SetColumn(tick, i);
            tickGrid.Children.Add(tick);
        }
        barGrid.Children.Add(tickGrid);
        barTrack.Child = barGrid;
        body.Children.Add(barTrack);

        // Row 3: Status Timers + Bond Durability
        if ((enemy.Statuses?.Count ?? 0) > 0 || (enemy.Bonds?.Count ?? 0) > 0)
        {
            var footer = new WrapPanel { Margin = new Thickness(0, 5, 0, 0) };

            if (enemy.Statuses != null)
            {
                foreach (var st in enemy.Statuses)
                {
                    var (sFg, sBg, sBar) = NornPalette.StatusStyle(st.Id);
                    string secLbl = st.Sec >= 10
                        ? $"{Math.Round(st.Sec)}s"
                        : $"{st.Sec.ToString("0.0", CultureInfo.InvariantCulture)}s";
                    var chipGrid = new Grid();
                    var chipText = new NornText
                    {
                        Text = $"{st.Label} {secLbl}",
                        FontFamily = NornPalette.FontMono,
                        FontSize = 9,
                        FontWeight = FontWeights.Bold,
                        Foreground = sFg,
                        GhostOutline = isGhostText,
                        Margin = new Thickness(5, 1, 5, 3),
                    };
                    chipGrid.Children.Add(chipText);
                    var prog = new Border
                    {
                        Height = 2,
                        VerticalAlignment = VerticalAlignment.Bottom,
                        HorizontalAlignment = HorizontalAlignment.Left,
                        Width = Math.Max(4, 52 * Math.Clamp(st.Pct, 4, 100) / 100.0),
                        Background = NornPalette.Freeze(sBar),
                    };
                    chipGrid.Children.Add(prog);
                    footer.Children.Add(new Border
                    {
                        Background = sBg,
                        CornerRadius = new CornerRadius(3),
                        ClipToBounds = true,
                        Margin = new Thickness(0, 0, 6, 2),
                        Child = chipGrid,
                    });
                }
            }

            if (enemy.Bonds != null)
            {
                foreach (var b in enemy.Bonds)
                {
                    bool nearBreak = !b.Broken && b.Pct <= 45;
                    var sp = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Margin = new Thickness(0, 0, 8, 2),
                        VerticalAlignment = VerticalAlignment.Center,
                    };
                    if (b.Broken)
                    {
                        sp.Children.Add(new NornText
                        {
                            Text = "✓ ",
                            FontFamily = NornPalette.FontMono,
                            FontSize = 9.5,
                            FontWeight = FontWeights.Bold,
                            Foreground = NornPalette.Emerald400,
                            GhostOutline = isGhostText,
                        });
                        sp.Children.Add(new NornText
                        {
                            Text = b.Label,
                            FontFamily = NornPalette.FontMono,
                            FontSize = 9.5,
                            Foreground = NornPalette.Freeze(Color.FromArgb(200, 52, 211, 153)),
                            StrikeThrough = true,
                            GhostOutline = isGhostText,
                        });
                    }
                    else
                    {
                        sp.Children.Add(new NornText
                        {
                            Text = $"{b.Label} ",
                            FontFamily = NornPalette.FontMono,
                            FontSize = 9.5,
                            FontWeight = nearBreak ? FontWeights.Bold : FontWeights.Normal,
                            Foreground = nearBreak ? NornPalette.Amber300 : NornPalette.Muted(isGhostText),
                            GhostOutline = isGhostText,
                        });
                        sp.Children.Add(new NornText
                        {
                            Text = $"{Math.Round(b.Pct)}%",
                            FontFamily = NornPalette.FontMono,
                            FontSize = 9.5,
                            FontWeight = nearBreak ? FontWeights.Bold : FontWeights.SemiBold,
                            Foreground = nearBreak ? NornPalette.Amber200 : NornPalette.Slate200,
                            GhostOutline = isGhostText,
                        });
                    }
                    footer.Children.Add(sp);
                }
            }

            body.Children.Add(footer);
        }

        outer.Child = grid;
        return outer;
    }

    private void RootGrid_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!_moveMode) return;
        try
        {
            DragMove();
            _anchorCenterX = Left + Width / 2.0;
            _anchorTop = Top;
            _hasAnchor = true;
            _ = SavePositionAsync();
        }
        catch
        {
            // Ignore if mouse already released
        }
    }

    public void SetParentHidden(bool hidden)
    {
        _parentHidden = hidden;
        RefreshVisibilityAndInteractivity();
    }

    public void EnsureTopmost()
    {
        if (_hwnd != IntPtr.Zero && !_parentHidden && (_wantsVisible || _moveMode))
        {
            SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }
    }

    private void RefreshVisibilityAndInteractivity()
    {
        bool showNow = !_parentHidden && (_wantsVisible || _moveMode);
        Opacity = showNow ? 1.0 : 0.0;
        ApplyWindowInteractivity(interactive: showNow && _moveMode);
        if (showNow)
        {
            EnsureTopmost();
        }
    }

    private void ApplyWindowInteractivity(bool interactive)
    {
        if (_hwnd == IntPtr.Zero) return;
        int style = GetWindowLong(_hwnd, GWL_EXSTYLE);
        if (interactive)
        {
            int next = (style | WS_EX_LAYERED | WS_EX_TOOLWINDOW) & ~(WS_EX_TRANSPARENT | WS_EX_NOACTIVATE);
            SetWindowLong(_hwnd, GWL_EXSTYLE, next);
        }
        else
        {
            int next = style | WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
            SetWindowLong(_hwnd, GWL_EXSTYLE, next);
        }
    }

    private Task SavePositionAsync()
    {
        return _client.PostConfigAsync(new
        {
            hpBarX = Math.Round(_anchorCenterX),
            hpBarY = Math.Round(_anchorTop),
        });
    }

    private void HpBarWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _client.StateUpdated -= OnStateUpdated;
    }
}
