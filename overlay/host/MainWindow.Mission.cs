using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace NornOverlayHost;

// MISSION tab: briefing, loadout and where to hit; two columns when the panel is wide
public partial class MainWindow
{
    private void RenderPrepBody(TelemetryState st, bool ghostText, bool isNarrow, bool isWide)
    {
        BodyScroll.Padding = new Thickness(11, 8, 11, 8);
        BodyStack.Children.Clear();

        var b = st.Briefing;
        var m = b?.Mission;
        if (b == null || m == null)
        {
            BodyStack.Children.Add(new NornText
            {
                Text = "Connecting to NORN tactical database...",
                FontSize = NornType.Body,
                Foreground = NornPalette.Muted(ghostText),
                GhostOutline = ghostText,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 14, 0, 14),
            });
            return;
        }

        // Left Column (Mission Header + Loadout) & Right Column (WHERE TO HIT)
        var leftCol = new StackPanel();
        var rightCol = new StackPanel();

        leftCol.Children.Add(BuildMissionHeader(st, b, m, ghostText, isNarrow, isWide));

        if (b.TotalTargets == 0)
        {
            leftCol.Children.Add(new NornText
            {
                Text = "Training / cutscene mission — no Aragami combat dossier linked.",
                FontSize = NornType.Body,
                Foreground = NornPalette.Muted(ghostText),
                GhostOutline = ghostText,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 10, 0, 10),
            });
            BodyStack.Children.Add(leftCol);
            return;
        }

        leftCol.Children.Add(BuildLoadout(b, ghostText, isWide));
        AddWhereToHit(rightCol, st, b, ghostText);

        // Responsive Reflow: 2 columns side-by-side when stretched wide (>= 480px)!
        if (isWide)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.05, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });

            Grid.SetColumn(leftCol, 0);
            var midDivider = new Border
            {
                Width = 1,
                Background = NornPalette.Divider,
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            Grid.SetColumn(midDivider, 1);
            Grid.SetColumn(rightCol, 2);

            grid.Children.Add(leftCol);
            grid.Children.Add(midDivider);
            grid.Children.Add(rightCol);
            BodyStack.Children.Add(grid);
        }
        else
        {
            BodyStack.Children.Add(leftCol);
            BodyStack.Children.Add(new Border
            {
                Height = 1,
                Background = NornPalette.Divider,
                Margin = new Thickness(0, 0, 0, 7),
            });
            BodyStack.Children.Add(rightCol);
        }
    }

    private DockPanel BuildMissionHeader(TelemetryState st, BriefingData b, BriefingMission m, bool ghostText, bool isNarrow, bool isWide)
    {
        var mHeader = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 9) };
        if (b.Flagship != null && !isNarrow)
        {
            var banner = BuildFlagshipCutIn(b.Flagship, RenderAll);
            DockPanel.SetDock(banner, Dock.Right);
            mHeader.Children.Add(banner);
        }

        var mInfo = new StackPanel { Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        var metaSp = new StackPanel { Orientation = Orientation.Horizontal };
        metaSp.Children.Add(new NornText
        {
            Text = $"{m.RankLabel} {m.Category}",
            FontFamily = NornPalette.FontMono,
            FontSize = NornType.Small,
            FontWeight = FontWeights.Bold,
            Foreground = NornPalette.Slate200,
            GhostOutline = ghostText,
        });
        if (m.IsSurvival)
        {
            metaSp.Children.Add(new NornText
            {
                Text = m.SurvivalPhase > 0 ? $" · PHASE {m.SurvivalPhase}/{m.SurvivalTotal}" : $" · {m.SurvivalTotal}P SURVIVAL",
                FontFamily = NornPalette.FontMono,
                FontSize = NornType.Small,
                FontWeight = FontWeights.Bold,
                Foreground = NornPalette.Slate200,
                GhostOutline = ghostText,
            });
        }
        // The header already says FIELD; repeat it only where the banner leaves room
        if (st.Field?.InField == true && !isWide && Width / UiScale >= 360)
        {
            metaSp.Children.Add(new NornText
            {
                Text = " · IN FIELD",
                FontFamily = NornPalette.FontMono,
                FontSize = NornType.Small,
                FontWeight = FontWeights.Bold,
                Foreground = NornPalette.Emerald300,
                GhostOutline = ghostText,
            });
        }
        mInfo.Children.Add(metaSp);
        mInfo.Children.Add(new NornText
        {
            Text = m.Title,
            FontFamily = NornPalette.FontDisplay,
            FontSize = NornType.Hero,
            FontWeight = FontWeights.Bold,
            Foreground = NornPalette.White,
            GhostOutline = ghostText,
            Margin = new Thickness(0, 1, 0, 1),
        });
        mInfo.Children.Add(new NornText
        {
            Text = m.Field,
            FontSize = NornType.Body,
            Foreground = NornPalette.Muted(ghostText),
            GhostOutline = ghostText,
        });
        mHeader.Children.Add(mInfo);
        return mHeader;
    }

    // What to equip: elements to hit with, elements to guard from, damage types and Blood Art
    private static Border BuildLoadout(BriefingData b, bool ghostText, bool isWide)
    {
        var loadoutOuter = new Border
        {
            BorderBrush = NornPalette.Freeze(Color.FromArgb(155, 100, 116, 139)),
            BorderThickness = new Thickness(2, 0, 0, 0),
            Padding = new Thickness(9, 1, 0, 1),
            Margin = new Thickness(0, 0, 0, isWide ? 0 : 9),
        };
        var loadoutStack = new StackPanel();

        var weakWrap = new WrapPanel();
        if (b.BestElements.Count > 0)
        {
            foreach (var rec in b.BestElements.Take(3))
            {
                var (_, _, fg, bg) = NornPalette.ElementStyle(rec.Element);
                // How many of the mission's targets are weak to it, and how many resist it
                string share = b.TotalTargets == 1 ? "" : (rec.Weak == b.TotalTargets ? " ALL" : $" {rec.Weak} of {b.TotalTargets}");
                string resists = rec.Resist > 0 ? $" · {rec.Resist} {(rec.Resist == 1 ? "resists" : "resist")}" : "";
                var pill = NornPalette.MakePill(
                    $"{rec.Element}{share}{resists}",
                    fg,
                    bg,
                    ghostText,
                    fontSize: NornType.Small,
                    padding: new Thickness(6, 1.5, 6, 1.5));
                pill.Margin = new Thickness(0, 0, 5, 3);
                pill.ToolTip = $"{rec.Weak} of {b.TotalTargets} targets are weak to {rec.Element}" + (rec.Resist > 0 ? $", {rec.Resist} resist it" : "");
                weakWrap.Children.Add(pill);
            }
        }
        else
        {
            weakWrap.Children.Add(new NornText
            {
                Text = "Non-Elemental",
                FontSize = NornType.Body,
                Foreground = NornPalette.Muted(ghostText),
                GhostOutline = ghostText,
            });
        }
        loadoutStack.Children.Add(LoadoutRow("WEAK", NornPalette.Emerald400, weakWrap, ghostText));

        var defWrap = new WrapPanel();
        if (b.Incoming.Count > 0)
        {
            foreach (var inc in b.Incoming)
            {
                var (code, _, fg, bg) = NornPalette.ElementStyle(inc.Element);
                var pill = NornPalette.MakePill(code, fg, bg, ghostText, fontSize: NornType.Small, padding: new Thickness(6, 1.5, 6, 1.5));
                pill.Margin = new Thickness(0, 0, 5, 3);
                defWrap.Children.Add(pill);
            }
        }
        else
        {
            defWrap.Children.Add(new NornText
            {
                Text = "Physical only",
                FontSize = NornType.Body,
                Foreground = NornPalette.Muted(ghostText),
                GhostOutline = ghostText,
            });
        }
        loadoutStack.Children.Add(LoadoutRow("DEF", NornPalette.Rose300, defWrap, ghostText));

        var dmgWrap = new WrapPanel();
        foreach (var pt in b.PhysicalTypes)
        {
            var (lbl, fg, bg) = NornPalette.PhysicalStyle(pt.Type);
            var pill = NornPalette.MakePill(lbl, fg, bg, ghostText, fontSize: NornType.Small, padding: new Thickness(6, 1.5, 6, 1.5));
            pill.Margin = new Thickness(0, 0, 5, 3);
            dmgWrap.Children.Add(pill);
        }
        loadoutStack.Children.Add(LoadoutRow("DMG", NornPalette.Muted(ghostText), dmgWrap, ghostText));

        // Recommended Blood Art
        if (b.RecommendedArt != null)
        {
            var artSp = new StackPanel { Margin = new Thickness(0, 2, 0, 0) };
            var artTop = new StackPanel { Orientation = Orientation.Horizontal };
            artTop.Children.Add(new NornText
            {
                Text = $"★ {b.RecommendedArt.Name}",
                FontSize = NornType.Body,
                FontWeight = FontWeights.SemiBold,
                Foreground = NornPalette.CritGold,
                GhostOutline = ghostText,
            });
            if (!string.IsNullOrEmpty(b.RecommendedArt.Role))
            {
                artTop.Children.Add(new NornText
                {
                    Text = $" · {b.RecommendedArt.Role}",
                    FontFamily = NornPalette.FontMono,
                    FontSize = NornType.Small,
                    Foreground = NornPalette.Slate200,
                    GhostOutline = ghostText,
                    VerticalAlignment = VerticalAlignment.Bottom,
                });
            }
            artSp.Children.Add(artTop);
            if (!string.IsNullOrEmpty(b.RecommendedArt.Reason))
            {
                artSp.Children.Add(new NornText
                {
                    Text = b.RecommendedArt.Reason,
                    FontSize = NornType.Small,
                    Foreground = NornPalette.Muted(ghostText),
                    GhostOutline = ghostText,
                    Wrap = true,
                    Margin = new Thickness(0, 1, 0, 0),
                });
            }
            if (!string.IsNullOrEmpty(b.RecommendedArt.Unlock))
            {
                artSp.Children.Add(new NornText
                {
                    Text = b.RecommendedArt.Unlock,
                    FontSize = NornType.Small,
                    Foreground = NornPalette.Slate200,
                    GhostOutline = ghostText,
                    Wrap = true,
                    Margin = new Thickness(0, 1, 0, 0),
                });
            }
            loadoutStack.Children.Add(artSp);
        }

        loadoutOuter.Child = loadoutStack;
        return loadoutOuter;
    }

    private static DockPanel LoadoutRow(string label, Brush color, WrapPanel pills, bool ghostText)
    {
        var row = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 5) };
        var title = new NornText
        {
            Text = label,
            FontFamily = NornPalette.FontMono,
            FontSize = NornType.Small,
            FontWeight = FontWeights.Bold,
            Foreground = color,
            GhostOutline = ghostText,
            Width = 42,
            VerticalAlignment = VerticalAlignment.Center,
        };
        DockPanel.SetDock(title, Dock.Left);
        row.Children.Add(title);
        row.Children.Add(pills);
        return row;
    }

    private void AddWhereToHit(StackPanel column, TelemetryState st, BriefingData b, bool ghostText)
    {
        var wthHeader = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 6) };
        if (b.HiddenSmallCount > 0 || st.ShowSmallEnemies)
        {
            var smallBtn = SmallToggle(st, b, ghostText, new Thickness(6, 2, 6, 2));
            DockPanel.SetDock(smallBtn, Dock.Right);
            wthHeader.Children.Add(smallBtn);
        }
        wthHeader.Children.Add(new NornText
        {
            Text = $"WHERE TO HIT · {st.Blade.ToUpperInvariant()} + {st.Gun.ToUpperInvariant()}",
            FontFamily = NornPalette.FontDisplay,
            FontSize = NornType.Body,
            FontWeight = FontWeights.Bold,
            Foreground = NornPalette.Gold,
            GhostOutline = ghostText,
            VerticalAlignment = VerticalAlignment.Center,
        });
        column.Children.Add(wthHeader);

        if (b.AllDefeatedInField)
        {
            column.Children.Add(new NornText
            {
                Text = $"ALL TARGETS DEFEATED · {b.DefeatedCount} DOWN",
                FontFamily = NornPalette.FontMono,
                FontSize = NornType.Body,
                FontWeight = FontWeights.Bold,
                Foreground = NornPalette.Emerald300,
                GhostOutline = ghostText,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 8, 0, 6),
            });
        }
        else
        {
            foreach (var t in b.Targets)
            {
                column.Children.Add(BuildPrepTargetRow(t, ghostText));
            }
        }
    }

    private static UIElement BuildFlagshipCutIn(BriefingFlagship f, Action onImageReady)
    {
        var (_, elColor, _, _) = NornPalette.ElementStyle(f.PrimaryElement);
        var host = new Grid
        {
            Width = 128,
            Height = 48,
            Clip = new PathGeometry(new[]
            {
                new PathFigure(
                    new Point(10, 0),
                    new PathSegment[]
                    {
                        new LineSegment(new Point(128, 0), true),
                        new LineSegment(new Point(128, 48), true),
                        new LineSegment(new Point(0, 48), true),
                        new LineSegment(new Point(0, 34), true),
                    },
                    closed: true),
            }),
        };

        var grad = new LinearGradientBrush(Color.FromArgb(80, elColor.R, elColor.G, elColor.B), Color.FromRgb(13, 20, 31), 35);
        grad.Freeze();
        host.Children.Add(new Border { Background = grad });

        var bmp = NornPalette.LoadCachedImage(f.ImagePath, f.ImageUrl, onImageReady);
        if (bmp != null)
        {
            host.Children.Add(new Image
            {
                Source = bmp,
                Stretch = Stretch.UniformToFill,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            });
        }

        var vig = new LinearGradientBrush(Color.FromArgb(30, 7, 10, 16), Color.FromArgb(235, 7, 10, 16), 90);
        vig.Freeze();
        host.Children.Add(new Border { Background = vig });

        var railGrad = new LinearGradientBrush(Color.FromRgb(203, 213, 225), elColor, 90);
        railGrad.Freeze();
        host.Children.Add(new Border
        {
            Width = 3,
            HorizontalAlignment = HorizontalAlignment.Left,
            Background = railGrad,
        });

        if (f.ExtraCount > 0)
        {
            var extra = NornPalette.MakePill(
                $"+{f.ExtraCount}",
                NornPalette.Slate200,
                NornPalette.Freeze(Color.FromArgb(195, 0, 0, 0)),
                ghostText: false,
                fontSize: NornType.Small,
                padding: new Thickness(4, 0.5, 4, 0.5));
            extra.HorizontalAlignment = HorizontalAlignment.Right;
            extra.VerticalAlignment = VerticalAlignment.Top;
            extra.Margin = new Thickness(0, 2, 3, 0);
            host.Children.Add(extra);
        }

        host.Children.Add(new NornText
        {
            Text = f.Name,
            FontFamily = NornPalette.FontDisplay,
            FontSize = NornType.Body,
            FontWeight = FontWeights.Bold,
            Foreground = NornPalette.White,
            GhostOutline = true,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(8, 0, 6, 2),
        });
        return host;
    }

    private static UIElement BuildPrepTargetRow(BriefingTarget t, bool ghostText)
    {
        var railBrush = t.Enraged
            ? NornPalette.Rose500
            : (t.AutoSwitched ? NornPalette.Slate300 : NornPalette.Freeze(Color.FromArgb(155, 100, 116, 139)));

        var outer = new Border
        {
            BorderBrush = railBrush,
            BorderThickness = new Thickness(2, 0, 0, 0),
            Background = t.Enraged ? NornPalette.Freeze(Color.FromArgb(26, 244, 63, 94)) : Brushes.Transparent,
            Padding = new Thickness(9, 4, 4, 4),
            Margin = new Thickness(0, 0, 0, 6),
        };
        var sp = new StackPanel();
        int bestPct = BestPct(t);

        var top = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 4) };
        var sizeState = new NornText
        {
            Text = $"{t.Size} · {t.StateUsed}",
            FontFamily = NornPalette.FontMono,
            FontSize = NornType.Small,
            FontWeight = t.AutoSwitched ? FontWeights.Bold : FontWeights.Normal,
            Foreground = t.AutoSwitched ? (t.Enraged ? NornPalette.Rose300 : NornPalette.Slate200) : NornPalette.Faint(ghostText),
            GhostOutline = ghostText,
            VerticalAlignment = VerticalAlignment.Center,
        };
        DockPanel.SetDock(sizeState, Dock.Right);
        top.Children.Add(sizeState);

        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(new NornText
        {
            Text = t.Name,
            FontFamily = NornPalette.FontDisplay,
            FontSize = NornType.Title,
            FontWeight = FontWeights.Bold,
            Foreground = NornPalette.White,
            GhostOutline = ghostText,
            MaxWidth = 170,
        });
        if (!string.IsNullOrEmpty(t.InstanceTag))
        {
            var tg = NornPalette.MakePill(t.InstanceTag, NornPalette.Slate200, NornPalette.Freeze(Color.FromArgb(40, 255, 255, 255)), ghostText, NornType.Small);
            tg.Margin = new Thickness(5, 0, 0, 0);
            left.Children.Add(tg);
        }
        foreach (var w in t.Weaknesses.Take(3))
        {
            var (code, _, fg, bg) = NornPalette.ElementStyle(w);
            var wp = NornPalette.MakePill(code, fg, bg, ghostText, fontSize: NornType.Small, padding: new Thickness(5, 1, 5, 1));
            wp.Margin = new Thickness(5, 0, 0, 0);
            left.Children.Add(wp);
        }
        top.Children.Add(left);
        sp.Children.Add(top);

        if (t.BladeHits.Count > 0)
        {
            var bRow = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 3) };
            var lbl = new NornText
            {
                Text = "BLADE",
                FontFamily = NornPalette.FontMono,
                FontSize = NornType.Small,
                FontWeight = FontWeights.Bold,
                Foreground = NornPalette.Slate300,
                GhostOutline = ghostText,
                Width = 42,
                VerticalAlignment = VerticalAlignment.Center,
            };
            DockPanel.SetDock(lbl, Dock.Left);
            bRow.Children.Add(lbl);
            var wrap = new WrapPanel();
            foreach (var h in t.BladeHits.Take(3))
            {
                int pct = h.DmgPct ?? 0;
                var bg = NornPalette.HitFill(pct, bestPct, ghostText);
                var fg = NornPalette.HitColor(pct, bestPct);
                string txt = h.DmgPct.HasValue ? $"{h.Part} {h.Type.ToUpperInvariant()} {h.DmgPct}%" : $"{h.Part} {h.Type.ToUpperInvariant()}";
                var pill = NornPalette.MakePill(txt, fg, bg, ghostText, fontSize: NornType.Small, weight: pct >= 50 ? FontWeights.Bold : FontWeights.Normal);
                pill.Margin = new Thickness(0, 0, 4, 2);
                wrap.Children.Add(pill);
            }
            bRow.Children.Add(wrap);
            sp.Children.Add(bRow);
        }

        if (t.GunHits.Count > 0)
        {
            var gRow = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 3) };
            var lbl = new NornText
            {
                Text = "GUN",
                FontFamily = NornPalette.FontMono,
                FontSize = NornType.Small,
                FontWeight = FontWeights.Bold,
                Foreground = NornPalette.Slate300,
                GhostOutline = ghostText,
                Width = 42,
                VerticalAlignment = VerticalAlignment.Center,
            };
            DockPanel.SetDock(lbl, Dock.Left);
            gRow.Children.Add(lbl);
            var wrap = new WrapPanel();
            foreach (var h in t.GunHits.Take(2))
            {
                int pct = h.DmgPct ?? 0;
                var bg = NornPalette.HitFill(pct, bestPct, ghostText);
                var fg = NornPalette.HitColor(pct, bestPct);
                string txt = h.DmgPct.HasValue ? $"{h.Part} {h.Type.ToUpperInvariant()} {h.DmgPct}%" : $"{h.Part} {h.Type.ToUpperInvariant()}";
                var pill = NornPalette.MakePill(txt, fg, bg, ghostText, fontSize: NornType.Small, weight: pct >= 50 ? FontWeights.Bold : FontWeights.Normal);
                pill.Margin = new Thickness(0, 0, 4, 2);
                wrap.Children.Add(pill);
            }
            gRow.Children.Add(wrap);
            sp.Children.Add(gRow);
        }

        if (!string.IsNullOrEmpty(t.Note))
        {
            sp.Children.Add(new NornText
            {
                Text = t.Note,
                FontSize = NornType.Small,
                Foreground = NornPalette.Muted(ghostText),
                GhostOutline = ghostText,
                Wrap = true,
                Margin = new Thickness(0, 0, 0, 3),
            });
        }

        if (t.BladeAvoid.Count > 0 || t.Bonds.Count > 0)
        {
            var info = new WrapPanel { Margin = new Thickness(0, 1, 0, 0) };
            if (t.BladeAvoid.Count > 0)
            {
                string avoidStr = string.Join(" · ", t.BladeAvoid.Select(x => $"{x.Part} {x.DmgPct}%"));
                info.Children.Add(new NornText
                {
                    Text = $"AVOID {avoidStr}",
                    FontFamily = NornPalette.FontMono,
                    FontSize = NornType.Small,
                    Foreground = NornPalette.Muted(ghostText),
                    GhostOutline = ghostText,
                    Margin = new Thickness(0, 0, 10, 0),
                });
            }
            if (t.Bonds.Count > 0)
            {
                info.Children.Add(new NornText
                {
                    Text = $"BONDS {string.Join(" · ", t.Bonds)}",
                    FontFamily = NornPalette.FontMono,
                    FontSize = NornType.Small,
                    Foreground = NornPalette.Slate200,
                    GhostOutline = ghostText,
                });
            }
            sp.Children.Add(info);
        }

        outer.Child = sp;
        return outer;
    }
}
