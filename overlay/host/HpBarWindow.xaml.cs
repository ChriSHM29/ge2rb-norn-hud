using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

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

    private static readonly Dictionary<string, (string hitLine, string[] weaknesses)> PreviewHitzones = new()
    {
        ["Corrosive Hannibal"] = ("⚔ Head 75% · Scale 65%  |  ◎ Head 80%", new[] { "Freeze", "Divine" }),
        ["Aether"] = ("⚔ Head 70% · Wing 60%  |  ◎ Wing 75%", new[] { "Blaze", "Spark" }),
    };

    private readonly TelemetryClient _client;
    private IntPtr _hwnd = IntPtr.Zero;
    private bool _moveMode;
    private bool _isMoving;
    private readonly EdgeSnap _snap = new();

    // Frame drawn around the strip in edit mode; anchors ignore it so the strip stays put on exit
    private const double EditPadding = 8;
    private bool _wantsVisible;
    private bool _parentHidden;
    private double _anchorCenterX;
    private double _anchorBottom;
    private double _anchorTop;
    private bool _anchorToBottom = true;
    private bool _hasAnchor;
    private double _cardBaseWidth = 404;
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

    public required Func<string, string> KeyFor { get; init; }

    public HpBarWindow(TelemetryClient client)
    {
        InitializeComponent();
        _client = client;
        Opacity = 0.0;
        SizeChanged += (_, _) => RepositionFromAnchor();
    }

    private async void HpBarWindow_Loaded(object sender, RoutedEventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        ApplyWindowInteractivity(interactive: false);
        HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);
        await ApplyInitialPositionAsync();

        _client.StateUpdated += OnStateUpdated;
        if (_client.Latest != null)
        {
            OnStateUpdated(_client.Latest);
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (!_snap.Handle(hwnd, msg, lParam, _latestState?.GameRect)) return IntPtr.Zero;
        handled = true;
        return new IntPtr(1);
    }

    private async Task ApplyInitialPositionAsync()
    {
        double? savedCenterX = null;
        double? savedY = null;
        double? savedBottom = null;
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
                    if (saved.TryGetProperty("hpBarBottom", out var sb) && sb.ValueKind == JsonValueKind.Number)
                        savedBottom = sb.GetDouble();
                    if (saved.TryGetProperty("hpBarWidth", out var sw) && sw.ValueKind == JsonValueKind.Number)
                        _cardBaseWidth = Math.Clamp(sw.GetDouble(), 290, 620);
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

        if (savedCenterX.HasValue && savedBottom.HasValue &&
            savedCenterX.Value >= workL && savedCenterX.Value <= workL + workW &&
            savedBottom.Value >= workT + 40 && savedBottom.Value <= workT + workH + 10)
        {
            _anchorCenterX = savedCenterX.Value;
            _anchorBottom = savedBottom.Value;
            _anchorToBottom = true;
        }
        else if (savedCenterX.HasValue && savedY.HasValue &&
            savedCenterX.Value >= workL && savedCenterX.Value <= workL + workW &&
            savedY.Value >= workT - 10 && savedY.Value <= workT + workH - 40)
        {
            _anchorCenterX = savedCenterX.Value;
            _anchorTop = savedY.Value;
            _anchorToBottom = false;
        }
        else
        {
            ApplySafeDockCoords(gameRect, dpiScale);
        }

        _hasAnchor = true;
        RepositionFromAnchor();
    }

    private void ApplySafeDockCoords(int[]? gameRect, (double x, double y) dpiScale)
    {
        // Zero-collision GE2RB safe dock: Bottom-Center (completely clear of top-left Player HP/OP/ST bars)
        _anchorToBottom = true;
        if (gameRect != null)
        {
            double gl = gameRect[0] / dpiScale.x;
            double gr = gameRect[2] / dpiScale.x;
            double gb = gameRect[3] / dpiScale.y;
            _anchorCenterX = (gl + gr) / 2.0;
            _anchorBottom = gb - 16.0;
            _anchorTop = Math.Max(120.0, _anchorBottom - Math.Max(110.0, ActualHeight));
        }
        else
        {
            _anchorCenterX = SystemParameters.WorkArea.Left + SystemParameters.WorkArea.Width / 2.0;
            _anchorBottom = SystemParameters.WorkArea.Bottom - 14.0;
            _anchorTop = Math.Max(120.0, _anchorBottom - Math.Max(110.0, ActualHeight));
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
        RepositionFromAnchor();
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

    private void RepositionFromAnchor()
    {
        if (!_hasAnchor || _isMoving) return;
        double pad = _moveMode ? EditPadding : 0;
        double h = ActualHeight > 10 ? ActualHeight : 112;
        double minL = SystemParameters.VirtualScreenLeft + 8;
        double maxL = SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - Width - 8;
        double minT = SystemParameters.VirtualScreenTop + 4;
        double maxT = SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - h - 8;

        Left = Math.Clamp(_anchorCenterX - Width / 2.0, minL, Math.Max(minL, maxL));
        double targetTop = _anchorToBottom ? (_anchorBottom + pad - h) : _anchorTop - pad;
        Top = Math.Clamp(targetTop, minT, Math.Max(minT, maxT));
    }

    private void OnStateUpdated(TelemetryState st)
    {
        _latestState = st;
        bool dragging = HpLeftThumb.IsDragging || HpRightThumb.IsDragging;
        if (!dragging && st.HpBarWidth >= 290 && st.HpBarWidth <= 620)
            _cardBaseWidth = st.HpBarWidth;
        RenderHpStrip(st);
    }

    // =========================================================================
    // COMBAT ALERTS (brief flash when a boss enrages or one of its ailments runs out)
    // =========================================================================
    private static readonly TimeSpan AlertLength = TimeSpan.FromSeconds(1.5);

    private sealed class EndedStatus
    {
        public required LiveStatus Status { get; init; }
        public required SolidColorBrush Flash { get; init; }
        public required DateTime Until { get; init; }
    }

    private sealed class BossAlerts
    {
        public bool Enraged;
        public Dictionary<string, LiveStatus> Statuses = new();
        public readonly SolidColorBrush RageFlash = new(Colors.Transparent);
        public readonly Dictionary<string, EndedStatus> Ended = new();
    }

    // Cards are rebuilt on every update, so the running animation lives in these brushes instead
    private readonly Dictionary<string, BossAlerts> _alerts = new();
    private DispatcherTimer? _alertCleanupTimer;

    private void TrackAlerts(List<LiveEnemy> live)
    {
        var now = DateTime.UtcNow;
        var present = live.Select(e => $"{e.Uid}-{e.Ptr}").ToHashSet();
        foreach (var gone in _alerts.Keys.Where(k => !present.Contains(k)).ToList()) _alerts.Remove(gone);

        foreach (var enemy in live)
        {
            string key = $"{enemy.Uid}-{enemy.Ptr}";
            var statuses = new Dictionary<string, LiveStatus>();
            foreach (var s in enemy.Statuses ?? new List<LiveStatus>()) statuses[s.Id] = s;

            // First sight only records the starting point: joining mid-fight is not news
            if (!_alerts.TryGetValue(key, out var a))
            {
                _alerts[key] = new BossAlerts { Enraged = enemy.Enraged, Statuses = statuses };
                continue;
            }

            if (enemy.Enraged && !a.Enraged) Flash(a.RageFlash, Color.FromRgb(230, 57, 70), 130);
            else if (!enemy.Enraged && a.Enraged) a.RageFlash.BeginAnimation(SolidColorBrush.ColorProperty, null);

            foreach (var (id, last) in a.Statuses)
            {
                if (statuses.ContainsKey(id)) continue;
                var flash = new SolidColorBrush(Colors.Transparent);
                Flash(flash, NornPalette.StatusStyle(id).bar, 215);
                a.Ended[id] = new EndedStatus { Status = last, Flash = flash, Until = now + AlertLength };
                ScheduleAlertCleanup();
            }
            foreach (var id in a.Ended.Where(e => e.Value.Until <= now || statuses.ContainsKey(e.Key)).Select(e => e.Key).ToList())
                a.Ended.Remove(id);

            a.Enraged = enemy.Enraged;
            a.Statuses = statuses;
        }
    }

    // Two soft pulses; a single fade when Windows animations are turned off
    private static void Flash(SolidColorBrush brush, Color color, byte peak)
    {
        Color At(int alpha) => Color.FromArgb((byte)alpha, color.R, color.G, color.B);
        var anim = new ColorAnimationUsingKeyFrames { Duration = AlertLength };
        void Key(double at, int alpha) => anim.KeyFrames.Add(new LinearColorKeyFrame(At(alpha), KeyTime.FromPercent(at)));
        if (SystemParameters.ClientAreaAnimation)
        {
            Key(0.0, 0);
            Key(0.12, peak);
            Key(0.42, peak / 5);
            Key(0.56, peak);
        }
        else
        {
            Key(0.0, peak);
            Key(0.6, peak);
        }
        Key(1.0, 0);
        brush.BeginAnimation(SolidColorBrush.ColorProperty, anim);
    }

    // No telemetry may arrive after an ailment ends, so remove its chip on our own clock
    private void ScheduleAlertCleanup()
    {
        if (_alertCleanupTimer == null)
        {
            _alertCleanupTimer = new DispatcherTimer();
            _alertCleanupTimer.Tick += (_, _) =>
            {
                _alertCleanupTimer.Stop();
                if (_latestState != null) RenderHpStrip(_latestState);
            };
        }
        _alertCleanupTimer.Stop();
        _alertCleanupTimer.Interval = AlertLength + TimeSpan.FromMilliseconds(50);
        _alertCleanupTimer.Start();
    }

    private void RenderHpStrip(TelemetryState st)
    {
        bool inField = st.Field?.InField == true;
        bool moveMode = st.HpBarMoveMode && st.ShowHpBar;
        var liveEnemies = st.Field?.Enemies ?? new List<LiveEnemy>();

        List<LiveEnemy> displayed;
        bool isPreview = false;
        var instanceTags = new Dictionary<string, string>();

        if (inField && st.ShowHpBar && liveEnemies.Count > 0)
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

        TrackAlerts(isPreview || !st.CombatAlerts ? new List<LiveEnemy>() : displayed);

        _moveMode = moveMode;
        _wantsVisible = moveMode || displayed.Count > 0;
        HpLeftThumb.Visibility = moveMode ? Visibility.Visible : Visibility.Collapsed;
        HpRightThumb.Visibility = moveMode ? Visibility.Visible : Visibility.Collapsed;

        if (!_wantsVisible)
        {
            ContentStack.Children.Clear();
            RefreshVisibilityAndInteractivity();
            return;
        }

        string style = (st.UiStyle ?? "ghost").ToLowerInvariant();
        bool isGhostStyle = style == "ghost";
        bool isPerimeterStyle = style == "perimeter";
        double scale = Math.Clamp(st.UiScale > 0 ? st.UiScale : 1.0, 0.80, 1.30);
        HpScaleTransform.ScaleX = scale;
        HpScaleTransform.ScaleY = scale;

        int count = displayed.Count;
        bool isSolo = count == 1;
        double baseCardW = Math.Clamp(_cardBaseWidth, 290, 620);
        double cardW = isSolo
            ? baseCardW
            : (count == 2 ? Math.Clamp(baseCardW * 0.80, 275, 430) : Math.Clamp(baseCardW * 0.68, 250, 340));

        double rawContentW = isSolo ? cardW + 34 : (count == 2 ? cardW * 2 + 44 : cardW * 3 + 54);
        // The edit frame needs its own room, or two bosses would stack and misrepresent the real layout
        double frameW = moveMode ? 28 : 0;
        Width = Math.Clamp(rawContentW * scale + frameW, 320, Math.Min(1260, SystemParameters.VirtualScreenWidth - 24));

        double alpha = Math.Clamp(st.Opacity, 0.0, 0.95);
        bool isGhostGlass = isGhostStyle || alpha < 0.16;
        bool isGhostText = isGhostStyle || alpha < 0.30;
        byte glassA = isGhostStyle ? (byte)0 : (byte)Math.Round(alpha * 255);
        var glassBrush = NornPalette.Freeze(Color.FromArgb(glassA, 8, 11, 16));

        // Move frame decoration
        if (moveMode)
        {
            MoveFrame.Background = NornPalette.Freeze(Color.FromArgb(148, 8, 11, 16));
            MoveFrame.BorderBrush = NornPalette.Freeze(Color.FromArgb(195, 56, 189, 248));
            MoveFrame.BorderThickness = new Thickness(1.5);
            MoveFrame.Padding = new Thickness(12, EditPadding, 12, EditPadding);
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

        // Index live briefing hitzone rows by key/name for Perimeter mode integration
        var briefingByKey = new Dictionary<string, BriefingTarget>(StringComparer.OrdinalIgnoreCase);
        var briefingByName = new Dictionary<string, BriefingTarget>(StringComparer.OrdinalIgnoreCase);
        if (st.Briefing?.Targets != null)
        {
            foreach (var bt in st.Briefing.Targets)
            {
                if (!string.IsNullOrEmpty(bt.Key)) briefingByKey[bt.Key] = bt;
                if (!string.IsNullOrEmpty(bt.Name) && !briefingByName.ContainsKey(bt.Name))
                    briefingByName[bt.Name] = bt;
            }
        }

        ContentStack.Children.Clear();

        // 1. Edit bar, on the side away from the screen edge so the strip itself does not shift
        Border? editBar = null;
        if (moveMode)
        {
            var bar = new DockPanel { LastChildFill = true };
            var barBorder = new Border
            {
                Background = NornPalette.Freeze(Color.FromArgb(235, 12, 17, 25)),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(8, 4, 8, 4),
                Margin = _anchorToBottom ? new Thickness(0, 0, 0, 6) : new Thickness(0, 6, 0, 0),
                Child = bar,
            };

            var doneBtn = NornPalette.MakeClickablePill(
                $"Done {KeyFor("edit")}",
                NornPalette.Emerald200,
                NornPalette.Freeze(Color.FromArgb(70, 16, 185, 129)),
                ghostText: false,
                onClick: () => _ = _client.PostConfigAsync(new { hpBarMoveMode = false }),
                tooltip: $"Save and leave edit mode ({KeyFor("edit")})",
                fontSize: NornType.Small);
            doneBtn.MouseLeftButtonDown += (_, e) => e.Handled = true;
            DockPanel.SetDock(doneBtn, Dock.Right);
            bar.Children.Add(doneBtn);

            bar.Children.Add(new NornText
            {
                Text = $"BOSS HP ↔ {Math.Round(baseCardW)}px · {(isPreview ? "PREVIEW" : "LIVE")}",
                FontFamily = NornPalette.FontMono,
                FontSize = NornType.Small,
                FontWeight = FontWeights.Bold,
                Foreground = NornPalette.Sky200,
                VerticalAlignment = VerticalAlignment.Center,
            });
            editBar = barBorder;
            if (_anchorToBottom) ContentStack.Children.Add(barBorder);
        }
        else if ((st.Briefing?.Mission?.SurvivalPhase ?? 0) > 0)
        {
            var m = st.Briefing!.Mission!;
            var pillStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            pillStack.Children.Add(new Ellipse
            {
                Width = 6,
                Height = 6,
                Fill = NornPalette.Slate300,
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center,
            });
            string label = string.IsNullOrEmpty(m.Name)
                ? $"PHASE {m.SurvivalPhase} / {m.SurvivalTotal}"
                : $"PHASE {m.SurvivalPhase} / {m.SurvivalTotal} · {m.Name}";
            pillStack.Children.Add(new NornText
            {
                Text = label,
                FontFamily = NornPalette.FontMono,
                FontSize = NornType.Small,
                FontWeight = FontWeights.Bold,
                Foreground = NornPalette.Slate100,
                GhostOutline = isGhostText,
            });
            ContentStack.Children.Add(new Border
            {
                Background = isGhostStyle ? Brushes.Transparent : NornPalette.Freeze(Color.FromArgb((byte)Math.Round(Math.Min(0.85, alpha) * 255), 8, 11, 16)),
                CornerRadius = new CornerRadius(99),
                Padding = new Thickness(10, 2, 10, 2),
                Margin = new Thickness(0, 0, 0, 4),
                HorizontalAlignment = HorizontalAlignment.Center,
                Child = pillStack,
            });
        }

        // 2. Boss Cards WrapPanel
        var wrap = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            MaxWidth = rawContentW - 8,
        };

        foreach (var enemy in displayed)
        {
            string key = $"{enemy.Uid}-{enemy.Ptr}";
            instanceTags.TryGetValue(key, out string? tag);

            string? periHitLine = null;
            List<string>? periWeaks = null;
            if (isPerimeterStyle)
            {
                if (briefingByKey.TryGetValue($"live-{enemy.Uid}-{enemy.Ptr}", out var bt) ||
                    briefingByName.TryGetValue(enemy.Name, out bt))
                {
                    periHitLine = FormatInlineHitzone(bt);
                    periWeaks = bt.Weaknesses;
                }
                else if (isPreview && PreviewHitzones.TryGetValue(enemy.Name, out var prev))
                {
                    periHitLine = prev.hitLine;
                    periWeaks = prev.weaknesses.ToList();
                }
            }

            wrap.Children.Add(BuildBossCard(
                enemy,
                tag,
                isSolo,
                cardW,
                glassBrush,
                isGhostStyle,
                isGhostGlass,
                isGhostText,
                periHitLine,
                periWeaks,
                _alerts.GetValueOrDefault(key)));
        }

        ContentStack.Children.Add(wrap);
        if (editBar != null && !_anchorToBottom) ContentStack.Children.Add(editBar);
        RefreshVisibilityAndInteractivity();
        RepositionFromAnchor();
    }

    private static string FormatInlineHitzone(BriefingTarget bt)
    {
        var parts = new List<string>();
        var blades = bt.BladeHits.Take(2).Select(h => h.DmgPct.HasValue ? $"{h.Part} {h.DmgPct}%" : h.Part).ToList();
        if (blades.Count > 0) parts.Add("⚔ " + string.Join(" · ", blades));
        var gun = bt.GunHits.FirstOrDefault();
        if (gun != null) parts.Add("◎ " + (gun.DmgPct.HasValue ? $"{gun.Part} {gun.DmgPct}%" : gun.Part));
        return string.Join(" | ", parts);
    }

    private static UIElement BuildBossCard(
        LiveEnemy enemy,
        string? tag,
        bool isSolo,
        double cardW,
        SolidColorBrush glassBrush,
        bool isGhostStyle,
        bool isGhostGlass,
        bool isGhostText,
        string? perimeterHitzoneLine,
        List<string>? perimeterWeaknesses,
        BossAlerts? alerts)
    {
        var (barGrad, pctBrush, railColor) = NornPalette.HpPalette(enemy.HpPct, enemy.LowHp);
        bool isEnraged = enemy.Enraged;
        Color leftRail = isEnraged ? Color.FromRgb(230, 57, 70) : railColor;

        var outer = new Border
        {
            Width = cardW,
            Margin = new Thickness(4, 0, 4, 5),
            CornerRadius = new CornerRadius(isGhostStyle ? 0 : 6),
            Background = glassBrush,
            BorderBrush = isGhostStyle
                ? Brushes.Transparent
                : (isEnraged ? NornPalette.BorderEnraged : (isGhostGlass ? NornPalette.BorderGhost : NornPalette.BorderGlass)),
            BorderThickness = new Thickness(isGhostStyle ? 0 : (isEnraged || !isGhostGlass ? 1 : 0)),
            ClipToBounds = true,
        };

        var grid = new Grid();
        if (!isGhostStyle)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var rail = new Border { Background = NornPalette.Freeze(leftRail) };
            Grid.SetColumn(rail, 0);
            grid.Children.Add(rail);
        }

        if (alerts != null)
        {
            var glow = new Border { Background = alerts.RageFlash, CornerRadius = new CornerRadius(5) };
            if (!isGhostStyle) Grid.SetColumnSpan(glow, 2);
            grid.Children.Add(glow);
        }

        var body = new StackPanel { Margin = isGhostStyle ? new Thickness(4, 2, 4, 2) : new Thickness(10, 6, 10, 6) };
        if (!isGhostStyle) Grid.SetColumn(body, 1);
        grid.Children.Add(body);

        // Row 1: Enemy Name + Tag + ENRAGED + HP Readout
        var row1 = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, isGhostStyle ? 3 : 5) };

        string curStr = isSolo ? enemy.Hp.ToString("N0", CultureInfo.InvariantCulture) : NornPalette.FormatCompactHp(enemy.Hp);
        string maxStr = isSolo ? enemy.MaxHp.ToString("N0", CultureInfo.InvariantCulture) : NornPalette.FormatCompactHp(enemy.MaxHp);

        var hpRight = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom };
        hpRight.Children.Add(new NornText
        {
            Text = curStr,
            FontFamily = NornPalette.FontMono,
            FontSize = NornType.Small,
            FontWeight = FontWeights.SemiBold,
            Foreground = NornPalette.Slate200,
            GhostOutline = isGhostText,
        });
        hpRight.Children.Add(new NornText
        {
            Text = $"/{maxStr}",
            FontFamily = NornPalette.FontMono,
            FontSize = NornType.Small,
            Foreground = NornPalette.Faint(isGhostText),
            GhostOutline = isGhostText,
            Margin = new Thickness(0, 0, 5, 0),
        });
        hpRight.Children.Add(new NornText
        {
            Text = $"{Math.Round(enemy.HpPct)}%",
            FontFamily = NornPalette.FontMono,
            FontSize = NornType.Body,
            FontWeight = FontWeights.Bold,
            Foreground = pctBrush,
            GhostOutline = isGhostText,
        });
        DockPanel.SetDock(hpRight, Dock.Right);
        row1.Children.Add(hpRight);

        var leftInfo = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        leftInfo.Children.Add(new NornText
        {
            Text = isGhostStyle ? enemy.Name.ToUpperInvariant() : enemy.Name,
            FontFamily = NornPalette.FontDisplay,
            FontSize = NornType.Title,
            FontWeight = FontWeights.Bold,
            Foreground = NornPalette.White,
            GhostOutline = isGhostText,
            MaxWidth = Math.Max(90, cardW - (isEnraged ? 190 : 145)),
        });
        if (!string.IsNullOrEmpty(tag))
        {
            var tagPill = NornPalette.MakePill(
                tag,
                NornPalette.Slate200,
                isGhostStyle ? Brushes.Transparent : NornPalette.Freeze(Color.FromArgb(40, 255, 255, 255)),
                isGhostText,
                fontSize: NornType.Small,
                padding: new Thickness(3, 0.5, 3, 0.5));
            tagPill.Margin = new Thickness(4, 0, 0, 0);
            leftInfo.Children.Add(tagPill);
        }
        if (isEnraged)
        {
            if (isGhostStyle)
            {
                leftInfo.Children.Add(new NornText
                {
                    Text = " ● ENRAGED",
                    FontFamily = NornPalette.FontMono,
                    FontSize = NornType.Small,
                    FontWeight = FontWeights.Bold,
                    Foreground = NornPalette.Rose300,
                    GhostOutline = true,
                });
            }
            else
            {
                var enrPill = NornPalette.MakePill(
                    "ENRAGED",
                    NornPalette.Rose200,
                    NornPalette.Freeze(Color.FromArgb(75, 244, 63, 94)),
                    isGhostText,
                    fontSize: NornType.Small,
                    padding: new Thickness(5, 0.5, 5, 0.5));
                enrPill.Margin = new Thickness(5, 0, 0, 0);
                leftInfo.Children.Add(enrPill);
            }
        }
        row1.Children.Add(leftInfo);
        body.Children.Add(row1);

        // Row 2: Segmented HP Bar with 25% / 50% / 75% Ticks
        double barInnerW = Math.Max(100, cardW - (isGhostStyle ? 10 : 24));
        double fillPct = Math.Clamp(enemy.HpPct, 0, 100) / 100.0;
        var barTrack = new Border
        {
            Height = isGhostStyle ? 6 : 8,
            CornerRadius = new CornerRadius(3),
            // Slate track in Ghost: a black one vanished on dark maps, hiding how much HP was missing
            Background = isGhostStyle
                ? NornPalette.Freeze(Color.FromArgb(200, 71, 85, 105))
                : NornPalette.Freeze(Color.FromArgb((byte)(isGhostText ? 220 : 180), 0, 0, 0)),
            BorderBrush = isGhostText ? NornPalette.Freeze(Color.FromArgb(200, 0, 0, 0)) : null,
            BorderThickness = isGhostText ? new Thickness(1) : new Thickness(0),
            ClipToBounds = true,
        };
        var barGrid = new Grid();
        var fillBorder = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            Width = Math.Max(0, barInnerW * fillPct),
            CornerRadius = new CornerRadius(3),
            Background = barGrad,
        };
        fillBorder.Child = new Border
        {
            Height = 1.5,
            VerticalAlignment = VerticalAlignment.Top,
            Background = NornPalette.Freeze(Color.FromArgb(70, 255, 255, 255)),
            CornerRadius = new CornerRadius(2),
        };
        barGrid.Children.Add(fillBorder);

        var tickGrid = new Grid();
        for (int i = 0; i < 4; i++)
            tickGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int i = 1; i <= 3; i++)
        {
            var tick = new Rectangle
            {
                Width = 1,
                HorizontalAlignment = HorizontalAlignment.Left,
                Fill = NornPalette.Freeze(Color.FromArgb((byte)(i == 2 ? 175 : 140), 0, 0, 0)),
            };
            Grid.SetColumn(tick, i);
            tickGrid.Children.Add(tick);
        }
        barGrid.Children.Add(tickGrid);
        barTrack.Child = barGrid;
        body.Children.Add(barTrack);

        // Row 3: Status Timers + Bond Durability
        if ((enemy.Statuses?.Count ?? 0) > 0 || (enemy.Bonds?.Count ?? 0) > 0 || (alerts?.Ended.Count ?? 0) > 0)
        {
            var footer = new WrapPanel { Margin = new Thickness(0, isGhostStyle ? 3 : 5, 0, 0) };

            if (enemy.Statuses != null)
            {
                foreach (var st in enemy.Statuses)
                {
                    var (sFg, sBg, sBar) = NornPalette.StatusStyle(st.Id);
                    string secLbl = st.Sec >= 10
                        ? $"{Math.Round(st.Sec)}s"
                        : $"{st.Sec.ToString("0.0", CultureInfo.InvariantCulture)}s";
                    var chipGrid = new Grid();
                    chipGrid.Children.Add(new NornText
                    {
                        Text = $"{st.Label} {secLbl}",
                        FontFamily = NornPalette.FontMono,
                        FontSize = NornType.Small,
                        FontWeight = FontWeights.Bold,
                        Foreground = sFg,
                        GhostOutline = isGhostText,
                        Margin = new Thickness(isGhostStyle ? 2 : 5, 1, isGhostStyle ? 2 : 5, 3),
                    });
                    chipGrid.Children.Add(new Border
                    {
                        Height = 2,
                        VerticalAlignment = VerticalAlignment.Bottom,
                        HorizontalAlignment = HorizontalAlignment.Left,
                        Width = Math.Max(4, 48 * Math.Clamp(st.Pct, 4, 100) / 100.0),
                        Background = NornPalette.Freeze(sBar),
                    });
                    footer.Children.Add(new Border
                    {
                        Background = isGhostStyle ? NornPalette.Freeze(Color.FromArgb(95, 0, 0, 0)) : sBg,
                        CornerRadius = new CornerRadius(3),
                        ClipToBounds = true,
                        Margin = new Thickness(0, 0, 6, 2),
                        Child = chipGrid,
                    });
                }
            }

            if (alerts != null)
            {
                foreach (var ended in alerts.Ended.Values)
                {
                    footer.Children.Add(new Border
                    {
                        Background = ended.Flash,
                        CornerRadius = new CornerRadius(3),
                        Margin = new Thickness(0, 0, 6, 2),
                        Child = new NornText
                        {
                            Text = $"{ended.Status.Label} END",
                            FontFamily = NornPalette.FontMono,
                            FontSize = NornType.Small,
                            FontWeight = FontWeights.Bold,
                            Foreground = NornPalette.White,
                            GhostOutline = true,
                            Margin = new Thickness(isGhostStyle ? 2 : 5, 1, isGhostStyle ? 2 : 5, 3),
                        },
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
                        Margin = new Thickness(0, 0, 6, 2),
                        VerticalAlignment = VerticalAlignment.Center,
                    };
                    if (b.Broken)
                    {
                        sp.Children.Add(new NornText
                        {
                            Text = "✓ ",
                            FontFamily = NornPalette.FontMono,
                            FontSize = NornType.Small,
                            FontWeight = FontWeights.Bold,
                            Foreground = NornPalette.Emerald400,
                            GhostOutline = isGhostText,
                        });
                        sp.Children.Add(new NornText
                        {
                            Text = b.Label,
                            FontFamily = NornPalette.FontMono,
                            FontSize = NornType.Small,
                            Foreground = NornPalette.Freeze(Color.FromArgb(205, 52, 211, 153)),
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
                            FontSize = NornType.Small,
                            FontWeight = nearBreak ? FontWeights.Bold : FontWeights.Normal,
                            Foreground = nearBreak ? NornPalette.CritGold : NornPalette.Muted(isGhostText),
                            GhostOutline = isGhostText,
                        });
                        sp.Children.Add(new NornText
                        {
                            Text = $"{Math.Round(b.Pct)}%",
                            FontFamily = NornPalette.FontMono,
                            FontSize = NornType.Small,
                            FontWeight = nearBreak ? FontWeights.Bold : FontWeights.SemiBold,
                            Foreground = nearBreak ? NornPalette.CritGold : NornPalette.Slate200,
                            GhostOutline = isGhostText,
                        });
                    }
                    footer.Children.Add(sp);
                }
            }

            body.Children.Add(footer);
        }

        // Row 4 (Perimeter Style only): Integrated Active Hitzone Line right under Boss HP!
        if (!string.IsNullOrEmpty(perimeterHitzoneLine))
        {
            var periDock = new DockPanel
            {
                LastChildFill = true,
                Margin = new Thickness(0, 4, 0, 0),
            };
            if (perimeterWeaknesses != null && perimeterWeaknesses.Count > 0)
            {
                var els = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                foreach (var w in perimeterWeaknesses.Take(3))
                {
                    var (code, _, fg, _) = NornPalette.ElementStyle(w);
                    els.Children.Add(new NornText
                    {
                        Text = code,
                        FontFamily = NornPalette.FontMono,
                        FontSize = NornType.Small,
                        FontWeight = FontWeights.Bold,
                        Foreground = fg,
                        GhostOutline = isGhostText,
                        Margin = new Thickness(5, 0, 0, 0),
                    });
                }
                DockPanel.SetDock(els, Dock.Right);
                periDock.Children.Add(els);
            }
            periDock.Children.Add(new NornText
            {
                Text = perimeterHitzoneLine,
                FontFamily = NornPalette.FontMono,
                FontSize = NornType.Small,
                FontWeight = FontWeights.Bold,
                Foreground = NornPalette.CritGold,
                GhostOutline = isGhostText,
            });
            body.Children.Add(new Border
            {
                BorderBrush = NornPalette.Divider,
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(0, 3, 0, 0),
                Margin = new Thickness(0, 3, 0, 0),
                Child = periDock,
            });
        }

        outer.Child = grid;
        return outer;
    }

    private void HpEdgeThumb_DragDelta(object sender, DragDeltaEventArgs e)
    {
        if (!_moveMode || _latestState == null) return;
        double delta = sender == HpLeftThumb ? -e.HorizontalChange : e.HorizontalChange;
        _cardBaseWidth = Math.Clamp(_cardBaseWidth + delta * 1.4, 290, 620);
        _latestState.HpBarWidth = _cardBaseWidth;
        RenderHpStrip(_latestState);
    }

    private void HpEdgeThumb_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (!_moveMode) return;
        _ = _client.PostConfigAsync(new { hpBarWidth = Math.Round(_cardBaseWidth) });
    }

    private void RootGrid_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!_moveMode) return;
        if (e.OriginalSource is FrameworkElement fe && fe is Thumb) return;
        try
        {
            _isMoving = true;
            DragMove();
            _anchorCenterX = Left + Width / 2.0;
            _anchorTop = Top + EditPadding;
            _anchorBottom = Top + ActualHeight - EditPadding;
            // Anchor to the nearest side: the strip then grows away from the screen edge
            _anchorToBottom = Top + ActualHeight / 2.0 > EdgeSnap.MonitorCenter(_hwnd).y / GetDpiScale().y;
            _hasAnchor = true;
            _ = SavePositionAsync();
        }
        catch
        {
            // Ignore if mouse already released
        }
        finally
        {
            _isMoving = false;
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
            hpBarY = _anchorToBottom ? (double?)null : Math.Round(_anchorTop),
            hpBarBottom = _anchorToBottom ? Math.Round(_anchorBottom) : (double?)null,
            hpBarWidth = Math.Round(_cardBaseWidth),
        });
    }

    private void HpBarWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _client.StateUpdated -= OnStateUpdated;
    }
}
