using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using Ufuq.App.Platform;
using Ufuq.App.Services;
using Ufuq.Core.Agents;
using Ufuq.Core.Clipboard;
using Ufuq.Core.GitHub;
using Ufuq.Core.Meetings;
using Ufuq.Core.Notch;
using Ufuq.Core.Prayer;
using Ufuq.Core.Usage;
using Windows.Foundation;
using XamlPath = Microsoft.UI.Xaml.Shapes.Path;

namespace Ufuq.App.UI;

internal sealed partial class NotchWindow
{
    private sealed class ProgressBarRefs(ColumnDefinition fillCol, ColumnDefinition emptyCol, Border fillBorder)
    {
        public void Update(float fraction, uint fillHex)
        {
            var f = float.IsFinite(fraction) ? Math.Clamp(fraction, 0f, 1f) : 0f;
            fillCol.Width = new GridLength(f > 0f ? f : 0.0001, GridUnitType.Star);
            emptyCol.Width = new GridLength(f < 1f ? 1f - f : 0.0001, GridUnitType.Star);
            fillBorder.Background = BrushFromHex(fillHex);
            fillBorder.Visibility = f > 0f ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private sealed class RingGaugeRefs(XamlPath arcPath, Ellipse fullRing, TextBlock? centerText, double diameter, double strokeWidth)
    {
        public void Update(float fraction, uint strokeHex, string? label = null)
        {
            var f = float.IsFinite(fraction) ? Math.Clamp(fraction, 0f, 1f) : 0f;
            var brush = BrushFromHex(strokeHex);
            if (f >= 0.995f)
            {
                arcPath.Visibility = Visibility.Collapsed;
                fullRing.Stroke = brush;
                fullRing.Visibility = Visibility.Visible;
            }
            else if (f <= 0.005f)
            {
                arcPath.Visibility = Visibility.Collapsed;
                fullRing.Visibility = Visibility.Collapsed;
            }
            else
            {
                fullRing.Visibility = Visibility.Collapsed;
                arcPath.Stroke = brush;
                arcPath.Data = BuildArcGeometry(diameter, strokeWidth, f);
                arcPath.Visibility = Visibility.Visible;
            }
            if (centerText is not null && label is not null)
            {
                centerText.Text = label;
            }
        }
    }

    private sealed class BentoLiveRefs
    {
        public TextBlock? PrayerCountdown;
        public TextBlock? PrayerSubtitle;
        public ProgressBarRefs? PrayerBar;
        public bool PrayerCompactSubtitle;
        public TextBlock? TimerValue;
        public TextBlock? TimerStatusText;
        public TextBlock? TimerPhaseBadge;
        public ProgressBarRefs? TimerBar;
        public RingGaugeRefs? TimerRing;
        public bool TimerShowSecondsRingText;
        public Button? TimerToggleBtn;
        public FontIcon? TimerToggleIcon;
        public TextBlock? TimerToggleLabel;
        public TextBlock? SystemCpuValue;
        public TextBlock? SystemRamValue;
        public TextBlock? SystemNetText;
        public Polyline? SystemCpuSparkline;
        public double SystemSparklineWidth;
        public double SystemSparklineHeight;
        public ProgressBarRefs? SystemCpuBar;
        public ProgressBarRefs? SystemRamBar;
        public RingGaugeRefs? SystemCpuRing;
        public RingGaugeRefs? SystemRamRing;
        public Button? SystemAwakeBtn;
        public FontIcon? SystemAwakeIcon;
        public TextBlock? SystemAwakeLabel;
        public string SystemAwakeOffLabel = "Awake";
        public TextBlock? BatteryPercentText;
        public ProgressBarRefs? BatteryBar;
        public RingGaugeRefs? BatteryRing;
        public bool BatteryRingText;
        public TextBlock? BatteryStatusText;
        public TextBlock? TranscribeBadge;
        public TextBlock? TranscribeText;
        public Button? TranscribeRecBtn;
        public FontIcon? TranscribeRecIcon;
        public TextBlock? TranscribeRecLabel;
        public FontIcon? NowPlayingPlayIcon;
        public ProgressBarRefs? NowPlayingBar;
        public TextBlock? NowPlayingElapsedText;
        public bool NowPlayingScrubbing;
        public List<(AgentSession Session, TextBlock Label)> AgentLabels = [];
        public List<Ellipse[]> MatrixDotGroups = [];
    }

    private void UpdateExpandedInPlace(IslandViewSnapshot snap, uint accentHex)
    {
        if (_bentoRefs is not { } refs) return;
        var now = DateTimeOffset.Now;

        if (refs.PrayerCountdown is not null)
        {
            var rem = snap.Prayer?.Next.Remaining(now) ?? TimeSpan.Zero;
            refs.PrayerCountdown.Text = PrayerFormat.Countdown(rem);
        }
        if (refs.PrayerSubtitle is not null)
        {
            var nextName = snap.Prayer?.Next.DisplayName ?? "Prayer";
            refs.PrayerSubtitle.Text = refs.PrayerCompactSubtitle
                ? $"until {nextName}"
                : $"until {nextName} · {snap.Hijri.Formatted}";
        }
        refs.PrayerBar?.Update(snap.PrayerProgress, accentHex);

        var timerAccentHex = snap.Timer.Mode == PomodoroMode.Pomodoro && snap.Timer.Phase != PomodoroPhase.Focus
            ? DesignTokens.ProviderAntigravity
            : accentHex;
        if (refs.TimerValue is not null)
        {
            refs.TimerValue.Text = snap.Timer.Formatted;
        }
        if (refs.TimerPhaseBadge is not null)
        {
            refs.TimerPhaseBadge.Text = snap.Timer.PhaseLabel;
            refs.TimerPhaseBadge.Foreground = BrushFromHex(timerAccentHex);
        }
        if (refs.TimerStatusText is not null)
        {
            refs.TimerStatusText.Text = FormatTimerStatus(snap.Timer);
        }
        var timerFrac = snap.Timer.Duration.TotalSeconds > 0
            ? (float)(1.0 - (snap.Timer.Remaining.TotalSeconds / snap.Timer.Duration.TotalSeconds))
            : 0f;
        refs.TimerBar?.Update(timerFrac, timerAccentHex);
        refs.TimerRing?.Update(timerFrac, timerAccentHex, refs.TimerShowSecondsRingText ? snap.Timer.Formatted : null);
        if (refs.TimerToggleIcon is not null)
        {
            refs.TimerToggleIcon.Glyph = snap.Timer.Running ? "\uE769" : "\uE768";
        }
        if (refs.TimerToggleLabel is not null)
        {
            refs.TimerToggleLabel.Text = snap.Timer.Running ? "Pause" : "Start";
        }

        var cpuPct = (int)Math.Round(snap.CpuPercent);
        var ramPct = (int)Math.Round(snap.RamPercent);
        var cpuHex = cpuPct >= 90 ? DesignTokens.StateCritical : cpuPct >= 75 ? DesignTokens.StateWarning : accentHex;
        var ramHex = ramPct >= 90 ? DesignTokens.StateCritical : ramPct >= 80 ? DesignTokens.StateWarning : DesignTokens.ProviderAntigravity;

        if (refs.SystemCpuValue is not null) refs.SystemCpuValue.Text = $"{cpuPct}%";
        if (refs.SystemRamValue is not null) refs.SystemRamValue.Text = $"{ramPct}%";
        if (refs.SystemNetText is not null)
        {
            refs.SystemNetText.Text = $"↓ {NativeWin32.FormatBytesPerSec(snap.NetRxBytesPerSec)}  ↑ {NativeWin32.FormatBytesPerSec(snap.NetTxBytesPerSec)}";
        }
        if (refs.SystemCpuSparkline is not null)
        {
            UpdateSparklinePoints(refs.SystemCpuSparkline, snap.CpuHistory, refs.SystemSparklineWidth, refs.SystemSparklineHeight);
            refs.SystemCpuSparkline.Stroke = BrushFromHex(cpuHex);
        }
        refs.SystemCpuBar?.Update((float)(snap.CpuPercent / 100.0), cpuHex);
        refs.SystemRamBar?.Update((float)(snap.RamPercent / 100.0), ramHex);
        refs.SystemCpuRing?.Update((float)(snap.CpuPercent / 100.0), cpuHex, $"{cpuPct}");
        refs.SystemRamRing?.Update((float)(snap.RamPercent / 100.0), ramHex, $"{ramPct}");
        if (refs.SystemAwakeBtn is not null)
        {
            var fg = BrushFromHex(snap.StayAwake ? DesignTokens.NotchBg : DesignTokens.TextPrimary);
            refs.SystemAwakeBtn.Background = snap.StayAwake
                ? BrushFromHex(accentHex)
                : BrushFromHex(DesignTokens.TextPrimary, DesignTokens.FillPillAlpha);
            refs.SystemAwakeBtn.BorderThickness = new Thickness(snap.StayAwake ? 0 : 1);
            if (refs.SystemAwakeIcon is not null) refs.SystemAwakeIcon.Foreground = fg;
            if (refs.SystemAwakeLabel is not null)
            {
                refs.SystemAwakeLabel.Text = snap.StayAwake ? "Awake On" : refs.SystemAwakeOffLabel;
                refs.SystemAwakeLabel.Foreground = fg;
            }
        }

        var battHex = snap.Battery.Percent <= 20 && !snap.Battery.Charging ? DesignTokens.StateCritical : accentHex;
        if (refs.BatteryPercentText is not null) refs.BatteryPercentText.Text = $"{snap.Battery.Percent}%";
        refs.BatteryBar?.Update(snap.Battery.Percent / 100f, battHex);
        refs.BatteryRing?.Update(snap.Battery.Percent / 100f, battHex, refs.BatteryRingText ? $"{snap.Battery.Percent}%" : null);
        if (refs.BatteryStatusText is not null) refs.BatteryStatusText.Text = snap.Battery.StatusText;

        if (refs.TranscribeBadge is not null)
        {
            refs.TranscribeBadge.Text = snap.TranscribeRecording ? "REC" : "READY";
            refs.TranscribeBadge.Foreground = BrushFromHex(snap.TranscribeRecording ? DesignTokens.StateCritical : accentHex);
        }
        if (refs.TranscribeText is not null)
        {
            refs.TranscribeText.Text = string.IsNullOrWhiteSpace(snap.Transcript)
                ? (snap.TranscribeStatus ?? "Press Record to transcribe")
                : snap.Transcript;
        }
        if (refs.TranscribeRecBtn is not null)
        {
            refs.TranscribeRecBtn.Background = BrushFromHex(snap.TranscribeRecording ? DesignTokens.StateCritical : DesignTokens.TextPrimary);
            if (refs.TranscribeRecIcon is not null)
            {
                refs.TranscribeRecIcon.Glyph = snap.TranscribeRecording ? "\uE71A" : "\uE720";
            }
            if (refs.TranscribeRecLabel is not null)
            {
                refs.TranscribeRecLabel.Text = snap.TranscribeRecording ? "Stop" : "Record";
            }
        }

        if (refs.NowPlayingPlayIcon is not null)
        {
            refs.NowPlayingPlayIcon.Glyph = snap.NowPlaying?.IsPlaying == true ? "\uE769" : "\uE768";
        }
        if (!refs.NowPlayingScrubbing && snap.NowPlaying is { } npLive && npLive.DurationSeconds is > 1.0)
        {
            var elapsed = npLive.CurrentElapsed(now);
            var frac = (float)Math.Clamp(elapsed / npLive.DurationSeconds.Value, 0.0, 1.0);
            refs.NowPlayingBar?.Update(frac, accentHex);
            if (refs.NowPlayingElapsedText is not null)
            {
                refs.NowPlayingElapsedText.Text = FormatTime(elapsed);
            }
        }

        foreach (var (session, label) in refs.AgentLabels)
        {
            label.Text = $"{session.Title} · {AgentStateMachine.FormatStateWord(session, now)}";
        }
    }

    private static Thickness EditHeaderMargin(IslandViewSnapshot snap, double bottom = 0) =>
        new(0, 0, snap.IsEditMode ? 58 : 0, bottom);

    private static UIElement BuildPrayerTile(
        IslandViewSnapshot snap,
        BentoGridPlacement placement,
        double colWidth,
        double rowHeight,
        uint accentHex,
        BentoLiveRefs refs)
    {
        var cols = placement.Cols;
        var rows = placement.Rows;
        var compactCol = colWidth < 148.0;
        var compactRow = rowHeight < 120.0;
        var now = DateTimeOffset.Now;
        var p = snap.Prayer;
        var nextName = p?.Next.DisplayName ?? "Prayer";
        var rem = p?.Next.Remaining(now) ?? TimeSpan.Zero;
        var zone = snap.Settings.Location.TimeZone;

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var header = new Grid { Margin = EditHeaderMargin(snap, rows == 1 ? 4 : 6) };
        header.Children.Add(MakeTileTitle("PRAYER"));
        if (!snap.IsEditMode && cols >= 2)
        {
            header.Children.Add(new TextBlock
            {
                Text = p?.LocationName ?? "Jakarta",
                Foreground = BrushFromHex(DesignTokens.TextMuted),
                FontFamily = DesignTokens.MonoFont,
                FontSize = 10,
                HorizontalAlignment = HorizontalAlignment.Right,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
        }
        root.Children.Add(header);

        // 1x1: compact countdown + bar + next prayer pill
        if (rows == 1 && cols == 1)
        {
            var stack = new Grid();
            stack.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            stack.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            stack.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            stack.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var sub = new TextBlock
            {
                Text = $"{nextName} in",
                Foreground = BrushFromHex(accentHex),
                FontSize = compactCol ? 10 : 11,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            refs.PrayerSubtitle = sub;
            refs.PrayerCompactSubtitle = true;
            stack.Children.Add(sub);

            var cd = DesignTokens.ApplyTabular(new TextBlock
            {
                Text = PrayerFormat.Countdown(rem),
                FontFamily = DesignTokens.DisplayFont,
                Foreground = BrushFromHex(DesignTokens.TextPrimary),
                FontSize = compactCol || compactRow ? 21 : 25,
                FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                CharacterSpacing = -25,
            });
            refs.PrayerCountdown = cd;
            Grid.SetRow(cd, 1);
            stack.Children.Add(cd);

            var (bar, barRefs) = MakeProgressBarWithRefs(snap.PrayerProgress, accentHex);
            refs.PrayerBar = barRefs;
            bar.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetRow(bar, 2);
            stack.Children.Add(bar);

            if (p is not null && p.Today.FirstOrDefault(s => s.Slot == p.NextSlot) is { } nextSlot)
            {
                var pill = MakePrayerSlotCell(nextSlot, p.Date, zone, isNext: true, accentHex, compact: true);
                Grid.SetRow(pill, 3);
                stack.Children.Add(pill);
            }

            Grid.SetRow(stack, 1);
            root.Children.Add(stack);
            return root;
        }

        // 2x1, 3x1, 4x1: horizontal split (countdown + bar left, upcoming pills or 3-col schedule right)
        if (rows == 1)
        {
            var split = new Grid { ColumnSpacing = 12 };
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(cols >= 3 ? 1.85 : 1.05, GridUnitType.Star) });

            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 3 };
            var sub = new TextBlock
            {
                Text = $"{nextName} in",
                Foreground = BrushFromHex(accentHex),
                FontSize = 11,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            };
            refs.PrayerSubtitle = sub;
            refs.PrayerCompactSubtitle = true;
            left.Children.Add(sub);

            var cd = DesignTokens.ApplyTabular(new TextBlock
            {
                Text = PrayerFormat.Countdown(rem),
                FontFamily = DesignTokens.DisplayFont,
                Foreground = BrushFromHex(DesignTokens.TextPrimary),
                FontSize = cols >= 3 ? 28 : 24,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                CharacterSpacing = -25,
            });
            refs.PrayerCountdown = cd;
            left.Children.Add(cd);

            var (bar, barRefs) = MakeProgressBarWithRefs(snap.PrayerProgress, accentHex);
            refs.PrayerBar = barRefs;
            bar.Margin = new Thickness(0, 2, 0, 0);
            left.Children.Add(bar);
            split.Children.Add(left);

            if (p is not null)
            {
                FrameworkElement rightEl = cols >= 3
                    ? BuildPrayerTimesGrid(p, zone, columns: 3, accentHex: accentHex, compact: true)
                    : BuildUpcomingPrayerStack(p, zone, accentHex);
                rightEl.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(rightEl, 1);
                split.Children.Add(rightEl);
            }

            Grid.SetRow(split, 1);
            root.Children.Add(split);
            return root;
        }

        // 3x2, 4x2: hero split (big countdown left, 2-col or 3-col schedule right)
        if (cols >= 3)
        {
            var split = new Grid { ColumnSpacing = 16 };
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(cols >= 4 ? 1.65 : 1.35, GridUnitType.Star) });

            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 5 };
            var cd = DesignTokens.ApplyTabular(new TextBlock
            {
                Text = PrayerFormat.Countdown(rem),
                FontFamily = DesignTokens.DisplayFont,
                Foreground = BrushFromHex(DesignTokens.TextPrimary),
                FontSize = compactCol ? 38 : 44,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                CharacterSpacing = -30,
            });
            refs.PrayerCountdown = cd;
            left.Children.Add(cd);

            var sub = new TextBlock
            {
                Text = $"until {nextName} · {snap.Hijri.Formatted}",
                Foreground = BrushFromHex(DesignTokens.TextSecondary),
                FontSize = 11.5,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            refs.PrayerSubtitle = sub;
            refs.PrayerCompactSubtitle = false;
            left.Children.Add(sub);

            var (bar, barRefs) = MakeProgressBarWithRefs(snap.PrayerProgress, accentHex);
            refs.PrayerBar = barRefs;
            bar.Margin = new Thickness(0, 4, 0, 0);
            left.Children.Add(bar);
            split.Children.Add(left);

            if (p is not null)
            {
                var grid = BuildPrayerTimesGrid(p, zone, columns: cols >= 4 ? 3 : 2, accentHex: accentHex, compact: false);
                grid.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(grid, 1);
                split.Children.Add(grid);
            }

            Grid.SetRow(split, 1);
            root.Children.Add(split);
            return root;
        }

        // 1x2 and 2x2: vertical layout (2x2 uses crisp 2-column times grid like Mac!)
        var narrow = cols == 1;
        var body = new Grid();
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var cdPanel = new StackPanel { Spacing = 2, Margin = new Thickness(0, 0, 0, narrow ? 6 : 8) };
        var mainCd = DesignTokens.ApplyTabular(new TextBlock
        {
            Text = PrayerFormat.Countdown(rem),
            FontFamily = DesignTokens.DisplayFont,
            Foreground = BrushFromHex(DesignTokens.TextPrimary),
            FontSize = narrow ? (compactCol ? 24 : 28) : (compactCol ? 34 : 42),
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            CharacterSpacing = -30,
        });
        refs.PrayerCountdown = mainCd;
        cdPanel.Children.Add(mainCd);

        var mainSub = new TextBlock
        {
            Text = narrow ? $"until {nextName}" : $"until {nextName} · {snap.Hijri.Formatted}",
            Foreground = BrushFromHex(DesignTokens.TextSecondary),
            FontSize = narrow ? 10 : 11,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        refs.PrayerSubtitle = mainSub;
        refs.PrayerCompactSubtitle = narrow;
        cdPanel.Children.Add(mainSub);
        body.Children.Add(cdPanel);

        var (mainBar, mainBarRefs) = MakeProgressBarWithRefs(snap.PrayerProgress, accentHex);
        refs.PrayerBar = mainBarRefs;
        mainBar.Margin = new Thickness(0, 0, 0, narrow ? 6 : 8);
        Grid.SetRow(mainBar, 1);
        body.Children.Add(mainBar);

        if (p is not null)
        {
            var timesGrid = BuildPrayerTimesGrid(p, zone, columns: narrow ? 1 : 2, accentHex: accentHex, compact: narrow || compactCol);
            Grid.SetRow(timesGrid, 2);
            body.Children.Add(timesGrid);
        }

        Grid.SetRow(body, 1);
        root.Children.Add(body);
        return root;
    }

    private static FrameworkElement BuildUpcomingPrayerStack(PrayerSnapshot p, TimeZoneInfo zone, uint accentHex)
    {
        var stack = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        var idx = p.Today.ToList().FindIndex(s => s.Slot == p.NextSlot);
        if (idx < 0) idx = 0;
        for (var offset = 0; offset < Math.Min(2, p.Today.Count); offset++)
        {
            var slot = p.Today[(idx + offset) % p.Today.Count];
            stack.Children.Add(MakePrayerSlotCell(slot, p.Date, zone, slot.Slot == p.NextSlot, accentHex, compact: true));
        }
        return stack;
    }

    private static Grid BuildPrayerTimesGrid(PrayerSnapshot p, TimeZoneInfo zone, int columns, uint accentHex, bool compact)
    {
        var rowsCount = (int)Math.Ceiling(p.Today.Count / (double)columns);
        var grid = new Grid { ColumnSpacing = 6, RowSpacing = compact ? 1 : 3 };
        for (var c = 0; c < columns; c++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var r = 0; r < rowsCount; r++) grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        for (var i = 0; i < p.Today.Count; i++)
        {
            var slot = p.Today[i];
            var cell = MakePrayerSlotCell(slot, p.Date, zone, p.NextSlot == slot.Slot, accentHex, compact);
            Grid.SetColumn(cell, i % columns);
            Grid.SetRow(cell, i / columns);
            grid.Children.Add(cell);
        }
        return grid;
    }

    private static Border MakePrayerSlotCell(SlotTime slot, DateOnly date, TimeZoneInfo zone, bool isNext, uint accentHex, bool compact)
    {
        var name = slot.Slot == PrayerTimeSlot.Dhuhr && date.DayOfWeek == DayOfWeek.Friday
            ? "Jumat"
            : slot.Slot.DisplayName();

        var row = new Grid { ColumnSpacing = 4 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        row.Children.Add(new TextBlock
        {
            Text = name,
            Foreground = BrushFromHex(isNext ? accentHex : DesignTokens.TextSecondary),
            FontSize = compact ? 10 : 11,
            FontWeight = isNext ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });

        var clock = DesignTokens.ApplyTabular(new TextBlock
        {
            Text = PrayerFormat.Clock(slot.Time, zone),
            Foreground = BrushFromHex(isNext ? accentHex : DesignTokens.TextPrimary),
            FontSize = compact ? 10 : 11,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
        });
        Grid.SetColumn(clock, 1);
        row.Children.Add(clock);

        return new Border
        {
            CornerRadius = new CornerRadius(7),
            Padding = compact ? new Thickness(5, 1, 5, 1) : new Thickness(7, 2, 7, 2),
            Background = isNext ? BrushFromHex(accentHex, 40) : null,
            BorderBrush = isNext ? BrushFromHex(accentHex, 82) : null,
            BorderThickness = new Thickness(isNext ? 1 : 0),
            Child = row,
        };
    }

    private UIElement BuildAiTile(IslandViewSnapshot snap, BentoGridPlacement placement, double colWidth, uint accentHex)
    {
        var cols = placement.Cols;
        var rows = placement.Rows;
        var narrow = cols == 1;
        var compactRow = rows == 1;
        var compactCol = colWidth < 148.0;

        var livePeers = snap.LinkedPeers.Where(p => p.IsLive).ToList();
        var activePeer = _selectedAiPeerId is not null
            ? livePeers.FirstOrDefault(p => p.DeviceId == _selectedAiPeerId)
            : null;
        if (activePeer is null) _selectedAiPeerId = null;

        var usageSamples = activePeer is not null ? activePeer.Usage : snap.Usage;

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        if (livePeers.Count > 0 && narrow) root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var header = new Grid { ColumnSpacing = 6, Margin = EditHeaderMargin(snap, compactRow ? 4 : 6) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        header.Children.Add(MakeTileTitle("AI USAGE"));

        if (livePeers.Count > 0 && !narrow)
        {
            var switcherScroll = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = BuildEnvironmentSwitcher("This PC", livePeers, _selectedAiPeerId, id =>
                {
                    _selectedAiPeerId = id;
                    ApplySnapshot(_latest, immediate: true);
                }),
            };
            Grid.SetColumn(switcherScroll, 1);
            header.Children.Add(switcherScroll);
        }
        else if (compactRow && cols <= 2 && usageSamples.Count > 2)
        {
            var more = new TextBlock
            {
                Text = $"+{usageSamples.Count - 2} more",
                Foreground = BrushFromHex(DesignTokens.TextMuted),
                FontFamily = DesignTokens.MonoFont,
                FontSize = 10,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(more, 1);
            header.Children.Add(more);
        }

        if (!snap.IsEditMode)
        {
            var refreshBtn = new Button
            {
                Content = new FontIcon { Glyph = "\uE72C", FontSize = 11, Foreground = BrushFromHex(DesignTokens.TextSecondary) },
                Background = BrushFromHex(0x000000, 0),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(4),
                HorizontalAlignment = HorizontalAlignment.Right,
            };
            refreshBtn.Click += (_, _) => _controller.RequestRefreshUsage();
            Grid.SetColumn(refreshBtn, 2);
            header.Children.Add(refreshBtn);
        }
        root.Children.Add(header);

        var bodyRowIndex = 1;
        if (livePeers.Count > 0 && narrow)
        {
            var switcherScroll = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Margin = new Thickness(0, 0, 0, 4),
                Content = BuildEnvironmentSwitcher("This PC", livePeers, _selectedAiPeerId, id =>
                {
                    _selectedAiPeerId = id;
                    ApplySnapshot(_latest, immediate: true);
                }),
            };
            Grid.SetRow(switcherScroll, 1);
            root.Children.Add(switcherScroll);
            bodyRowIndex = 2;
        }

        if (usageSamples.Count == 0)
        {
            var empty = new TextBlock
            {
                Text = activePeer is not null
                    ? $"No AI usage reported from {activePeer.DisplayName}."
                    : "No Claude, Codex, or Antigravity logs found yet.",
                Foreground = BrushFromHex(DesignTokens.TextSecondary),
                FontSize = narrow ? 11 : 12,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetRow(empty, bodyRowIndex);
            root.Children.Add(empty);
            return root;
        }

        // Wide single-row (2x1, 3x1, 4x1): side-by-side mini cards!
        if (compactRow && cols >= 2 && usageSamples.Count <= cols)
        {
            var cardGrid = new Grid { ColumnSpacing = 8 };
            var shown = usageSamples.Take(cols).ToList();
            for (var i = 0; i < shown.Count; i++)
            {
                cardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var card = BuildAiMiniCard(shown[i], accentHex);
                Grid.SetColumn(card, i);
                cardGrid.Children.Add(card);
            }
            Grid.SetRow(cardGrid, bodyRowIndex);
            root.Children.Add(cardGrid);
            return root;
        }

        // Wide 2-row (3x2, 4x2) or wide 1-row overflow: 2-column card grid
        if (cols >= 3 && usageSamples.Count > 1)
        {
            var grid = new Grid { ColumnSpacing = 10, RowSpacing = compactRow ? 4 : 8 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var maxShow = compactRow ? 4 : 6;
            var shown = usageSamples.Take(maxShow).ToList();
            var numRows = (int)Math.Ceiling(shown.Count / 2.0);
            for (var r = 0; r < numRows; r++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            for (var i = 0; i < shown.Count; i++)
            {
                var item = compactRow
                    ? BuildAiRow(shown[i], accentHex, narrow: true, cardSurface: false, compactCol: compactCol)
                    : BuildAiRow(shown[i], accentHex, narrow: false, cardSurface: true, compactCol: compactCol);
                Grid.SetColumn(item, i % 2);
                Grid.SetRow(item, i / 2);
                grid.Children.Add(item);
            }

            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = grid,
            };
            Grid.SetRow(scroll, bodyRowIndex);
            root.Children.Add(scroll);
            return root;
        }

        var rowsStack = new StackPanel { Spacing = compactRow || narrow ? 5 : 8 };
        var useCardSurface = !compactRow && usageSamples.Count <= 3;
        foreach (var sample in usageSamples)
        {
            rowsStack.Children.Add(BuildAiRow(sample, accentHex, narrow, cardSurface: useCardSurface, compactCol: compactCol));
        }
        var rowsScroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = rowsStack,
        };
        Grid.SetRow(rowsScroll, bodyRowIndex);
        root.Children.Add(rowsScroll);
        return root;
    }

    private static (uint ColorHex, float BarFrac, string RightText, string Detail) DescribeAiSample(AiUsageSample sample, uint accentHex)
    {
        var dotColor = sample.Kind switch
        {
            UsageProvider.Claude => DesignTokens.ProviderClaude,
            UsageProvider.Codex => DesignTokens.ProviderCodex,
            UsageProvider.Antigravity => DesignTokens.ProviderAntigravity,
            _ => accentHex,
        };
        var barColor = sample.IsTokenCount
            ? dotColor
            : (sample.Fraction >= 0.95 ? DesignTokens.StateCritical : sample.Fraction >= 0.80 ? DesignTokens.StateWarning : dotColor);
        var barFrac = sample.IsTokenCount ? (sample.Tokens > 0 ? 0.35f : 0f) : (float)Math.Clamp(sample.Fraction, 0, 1);
        var rightText = sample.IsTokenCount
            ? TokenFormat.Compact(sample.Tokens ?? 0)
            : $"{(int)(sample.Fraction * 100)}%";
        var detail = sample.IsTokenCount
            ? (sample.WeeklyTokens is { } wk ? $"5h local · Wk {TokenFormat.Compact(wk)}" : "5h local tokens")
            : (sample.ResetsIn is { } r ? $"{sample.Window} · resets {TokenFormat.HoursMinutes(r)}" : sample.Window ?? string.Empty);
        return (barColor, barFrac, rightText, detail);
    }

    private static FrameworkElement BuildAiMiniCard(AiUsageSample sample, uint accentHex)
    {
        var (color, frac, ringText, detail) = DescribeAiSample(sample, accentHex);

        var card = new Border
        {
            CornerRadius = new CornerRadius(12),
            Background = BrushFromHex(DesignTokens.TextPrimary, 12),
            BorderBrush = BrushFromHex(DesignTokens.TextPrimary, 18),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(9, 7, 9, 7),
        };

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var top = new Grid { ColumnSpacing = 7, VerticalAlignment = VerticalAlignment.Center };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var (ring, _) = MakeRingGaugeWithRefs(frac, color, 28, 2.8, ringText, 9.5);
        top.Children.Add(ring);

        var nameStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 0 };
        nameStack.Children.Add(new TextBlock
        {
            Text = sample.Provider,
            Foreground = BrushFromHex(DesignTokens.TextPrimary),
            FontSize = 12,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        if (sample.IsBetaSource)
        {
            nameStack.Children.Add(new TextBlock
            {
                Text = "Beta source",
                Foreground = BrushFromHex(DesignTokens.TextMuted),
                FontSize = 9.5,
            });
        }
        Grid.SetColumn(nameStack, 1);
        top.Children.Add(nameStack);
        root.Children.Add(top);

        var detailBlock = DesignTokens.ApplyTabular(new TextBlock
        {
            Text = detail,
            Foreground = BrushFromHex(DesignTokens.TextSecondary),
            FontSize = 10,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        Grid.SetRow(detailBlock, 1);
        root.Children.Add(detailBlock);

        card.Child = root;
        return card;
    }

    private static FrameworkElement BuildAiRow(AiUsageSample sample, uint accentHex, bool narrow, bool cardSurface, bool compactCol)
    {
        var (barColor, barFrac, rightText, detail) = DescribeAiSample(sample, accentHex);

        var panel = new StackPanel { Spacing = 3 };
        var top = new Grid { ColumnSpacing = 4 };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new Grid { ColumnSpacing = 5, VerticalAlignment = VerticalAlignment.Center };
        left.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        left.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        left.Children.Add(new Ellipse { Width = 6, Height = 6, Fill = BrushFromHex(barColor), VerticalAlignment = VerticalAlignment.Center });
        var nameBlock = new TextBlock
        {
            Text = sample.Provider,
            Foreground = BrushFromHex(DesignTokens.TextPrimary),
            FontSize = narrow || compactCol ? 11 : 12,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        Grid.SetColumn(nameBlock, 1);
        left.Children.Add(nameBlock);
        top.Children.Add(left);

        var valBlock = DesignTokens.ApplyTabular(new TextBlock
        {
            Text = rightText,
            Foreground = BrushFromHex(DesignTokens.TextPrimary),
            FontSize = narrow || compactCol ? 11 : 12,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Right,
        });
        Grid.SetColumn(valBlock, 1);
        top.Children.Add(valBlock);
        panel.Children.Add(top);

        panel.Children.Add(MakeProgressBar(barFrac, barColor));
        panel.Children.Add(new TextBlock
        {
            Text = detail,
            Foreground = BrushFromHex(DesignTokens.TextMuted),
            FontSize = 10,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });

        if (!cardSurface) return panel;
        return new Border
        {
            CornerRadius = new CornerRadius(12),
            Background = BrushFromHex(DesignTokens.TextPrimary, 12),
            BorderBrush = BrushFromHex(DesignTokens.TextPrimary, 16),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(9, 7, 9, 7),
            Child = panel,
        };
    }

    private UIElement BuildAgentsTile(IslandViewSnapshot snap, BentoGridPlacement placement, uint accentHex, BentoLiveRefs refs)
    {
        var cols = placement.Cols;
        var narrow = cols == 1;
        var compactRow = placement.Rows == 1;

        var livePeers = snap.LinkedPeers.Where(p => p.IsLive).ToList();
        var activePeer = _selectedAgentsPeerId is not null
            ? livePeers.FirstOrDefault(p => p.DeviceId == _selectedAgentsPeerId)
            : null;
        if (activePeer is null) _selectedAgentsPeerId = null;

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        if (livePeers.Count > 0 && narrow) root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var header = new Grid { ColumnSpacing = 6, Margin = EditHeaderMargin(snap, compactRow ? 3 : 5) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.Children.Add(MakeTileTitle("AGENTS"));

        if (livePeers.Count > 0 && !narrow)
        {
            var switcherScroll = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = BuildEnvironmentSwitcher("This PC", livePeers, _selectedAgentsPeerId, id =>
                {
                    _selectedAgentsPeerId = id;
                    ApplySnapshot(_latest, immediate: true);
                }),
            };
            Grid.SetColumn(switcherScroll, 1);
            header.Children.Add(switcherScroll);
        }
        root.Children.Add(header);

        var bodyRowIndex = 1;
        if (livePeers.Count > 0 && narrow)
        {
            var switcherScroll = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Margin = new Thickness(0, 0, 0, 4),
                Content = BuildEnvironmentSwitcher("This PC", livePeers, _selectedAgentsPeerId, id =>
                {
                    _selectedAgentsPeerId = id;
                    ApplySnapshot(_latest, immediate: true);
                }),
            };
            Grid.SetRow(switcherScroll, 1);
            root.Children.Add(switcherScroll);
            bodyRowIndex = 2;
        }

        var agents = activePeer is not null ? activePeer.Agents : snap.Agents;
        if (agents.Count == 0)
        {
            var empty = new TextBlock
            {
                Text = "No active sessions",
                Foreground = BrushFromHex(DesignTokens.TextMuted),
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetRow(empty, bodyRowIndex);
            root.Children.Add(empty);
            return root;
        }

        var now = DateTimeOffset.Now;
        var maxCount = compactRow ? (cols >= 3 ? 4 : 2) : (cols >= 3 ? 8 : 6);
        var shown = agents.Take(maxCount).ToList();

        FrameworkElement MakeAgentRow(AgentSession a)
        {
            var row = new Grid { ColumnSpacing = 6 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            if (a.State == AgentSessionState.Running)
            {
                var (glyph, dots) = DesignTokens.MakeMatrixGlyphWithDots(DesignTokens.ProviderAntigravity);
                refs.MatrixDotGroups.Add(dots);
                row.Children.Add(glyph);
            }
            else
            {
                var dot = a.State == AgentSessionState.Waiting ? DesignTokens.StateWarning : DesignTokens.TextMuted;
                row.Children.Add(new Ellipse { Width = 6, Height = 6, Fill = BrushFromHex(dot), VerticalAlignment = VerticalAlignment.Center });
            }
            var label = DesignTokens.ApplyTabular(new TextBlock
            {
                Text = $"{a.Title} · {AgentStateMachine.FormatStateWord(a, now)}",
                Foreground = BrushFromHex(a.State == AgentSessionState.Waiting ? DesignTokens.StateWarning : DesignTokens.TextPrimary),
                FontSize = 11,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            Grid.SetColumn(label, 1);
            row.Children.Add(label);
            refs.AgentLabels.Add((a, label));

            if (activePeer is null && !string.IsNullOrWhiteSpace(a.Cwd))
            {
                var cwd = a.Cwd;
                var rowBtn = new Button
                {
                    Content = row,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Padding = new Thickness(4, 2, 4, 2),
                    MinHeight = 0,
                    Background = BrushFromHex(0x000000, 0),
                    BorderThickness = new Thickness(0),
                    CornerRadius = new CornerRadius(7),
                };
                ToolTipService.SetToolTip(rowBtn, $"Open workspace: {cwd}");
                rowBtn.Click += (_, _) => TrayHookHelpers.OpenPath(cwd);
                return rowBtn;
            }
            return row;
        }

        UIElement bodyContent;
        if (cols >= 3 && shown.Count > 2)
        {
            var grid = new Grid { ColumnSpacing = 10, RowSpacing = compactRow ? 4 : 6 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var numRows = (int)Math.Ceiling(shown.Count / 2.0);
            for (var r = 0; r < numRows; r++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (var i = 0; i < shown.Count; i++)
            {
                var rEl = MakeAgentRow(shown[i]);
                Grid.SetColumn(rEl, i % 2);
                Grid.SetRow(rEl, i / 2);
                grid.Children.Add(rEl);
            }
            bodyContent = grid;
        }
        else
        {
            var panel = new StackPanel { Spacing = compactRow ? 3 : 5 };
            foreach (var a in shown) panel.Children.Add(MakeAgentRow(a));
            bodyContent = panel;
        }

        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = bodyContent,
        };
        Grid.SetRow(scroll, bodyRowIndex);
        root.Children.Add(scroll);
        return root;
    }

    private static UIElement BuildEnvironmentSwitcher(
        string localTitle,
        IReadOnlyList<LinkedPeerView> peers,
        string? selectedPeerId,
        Action<string?> onSelect)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        void AddPill(string title, string? peerId)
        {
            var selected = string.Equals(selectedPeerId, peerId, StringComparison.Ordinal);
            var btn = new Button
            {
                Content = new TextBlock
                {
                    Text = title,
                    FontSize = 10,
                    Foreground = BrushFromHex(selected ? DesignTokens.TextPrimary : DesignTokens.TextSecondary),
                    FontWeight = selected ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
                },
                Padding = new Thickness(7, 2, 7, 2),
                CornerRadius = new CornerRadius(10),
                BorderBrush = BrushFromHex(DesignTokens.TextPrimary, (byte)(selected ? 72 : 26)),
                BorderThickness = new Thickness(1),
                Background = selected
                    ? BrushFromHex(DesignTokens.TextPrimary, 42)
                    : BrushFromHex(DesignTokens.TextPrimary, DesignTokens.FillPillAlpha),
            };
            btn.Click += (_, _) => onSelect(peerId);
            row.Children.Add(btn);
        }
        AddPill(localTitle, null);
        foreach (var peer in peers) AddPill(peer.DisplayName, peer.DeviceId);
        return row;
    }

    private static UIElement BuildActionsTile(IslandViewSnapshot snap, BentoGridPlacement placement, uint accentHex)
    {
        var cols = placement.Cols;
        var compactRow = placement.Rows == 1;
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var title = MakeTileTitle("GITHUB ACTIONS");
        title.Margin = EditHeaderMargin(snap, compactRow ? 3 : 5);
        root.Children.Add(title);

        if (snap.Builds.Count == 0)
        {
            var empty = new TextBlock
            {
                Text = "No recent workflows",
                Foreground = BrushFromHex(DesignTokens.TextMuted),
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetRow(empty, 1);
            root.Children.Add(empty);
            return root;
        }

        var limit = compactRow ? (cols >= 3 ? 4 : 2) : (cols >= 3 ? 6 : 4);
        var shown = snap.Builds.Take(limit).ToList();

        Button MakeBuildBtn(GitHubBuild b)
        {
            var color = b.State switch
            {
                GitHubBuildState.Failed => DesignTokens.StateCritical,
                GitHubBuildState.Passed => accentHex,
                _ => DesignTokens.StateWarning,
            };
            var btn = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = compactRow ? new Thickness(3, 1, 3, 1) : new Thickness(4, 2, 4, 2),
                Background = BrushFromHex(0x000000, 0),
                BorderThickness = new Thickness(0),
                Content = new TextBlock
                {
                    Text = $"{b.RepoName} · {b.State} ({b.Branch})",
                    Foreground = BrushFromHex(color),
                    FontSize = 11,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                },
            };
            btn.Click += (_, _) => TrayHookHelpers.OpenPath(b.Url);
            return btn;
        }

        UIElement body;
        if (cols >= 3 && shown.Count > 2)
        {
            var grid = new Grid { ColumnSpacing = 8, RowSpacing = compactRow ? 2 : 4 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var numRows = (int)Math.Ceiling(shown.Count / 2.0);
            for (var r = 0; r < numRows; r++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (var i = 0; i < shown.Count; i++)
            {
                var btn = MakeBuildBtn(shown[i]);
                Grid.SetColumn(btn, i % 2);
                Grid.SetRow(btn, i / 2);
                grid.Children.Add(btn);
            }
            body = grid;
        }
        else
        {
            var panel = new StackPanel { Spacing = compactRow ? 2 : 4 };
            foreach (var b in shown) panel.Children.Add(MakeBuildBtn(b));
            body = panel;
        }

        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = body,
        };
        Grid.SetRow(scroll, 1);
        root.Children.Add(scroll);
        return root;
    }

    private UIElement BuildMeetingsTile(IslandViewSnapshot snap, BentoGridPlacement placement, double colWidth, uint accentHex)
    {
        var cols = placement.Cols;
        var rows = placement.Rows;
        var narrow = cols == 1;
        var compactRow = rows == 1;
        var compactCol = colWidth < 148.0;
        var now = DateTimeOffset.Now;
        var m = snap.NextMeeting;

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var header = new Grid { Margin = EditHeaderMargin(snap, compactRow ? 3 : 6) };
        header.Children.Add(MakeTileTitle("MEETINGS"));
        if (m is not null && !snap.IsEditMode)
        {
            var badgeText = m.StartDate <= now ? "Now" : $"at {m.StartDate:HH:mm}";
            header.Children.Add(new TextBlock
            {
                Text = badgeText,
                Foreground = BrushFromHex(m.CanJoin(now) ? accentHex : DesignTokens.TextSecondary),
                FontFamily = DesignTokens.MonoFont,
                FontSize = 10,
                HorizontalAlignment = HorizontalAlignment.Right,
            });
        }
        root.Children.Add(header);

        UIElement MakeTitleBlock(double fontSize, int maxLines)
        {
            var sp = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            if (m is not null)
            {
                sp.Children.Add(new TextBlock
                {
                    Text = m.Title,
                    Foreground = BrushFromHex(DesignTokens.TextPrimary),
                    FontSize = fontSize,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    MaxLines = maxLines,
                    TextWrapping = maxLines > 1 ? TextWrapping.Wrap : TextWrapping.NoWrap,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                });
                var sub = m.Provider is not null
                    ? $"{m.Provider.Value.DisplayName()} · {m.StartDate:HH:mm}–{m.EndDate:HH:mm}"
                    : $"{m.StartDate:HH:mm}–{m.EndDate:HH:mm}";
                sp.Children.Add(new TextBlock
                {
                    Text = sub,
                    Foreground = BrushFromHex(DesignTokens.TextSecondary),
                    FontSize = 10.5,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                });
            }
            else
            {
                var devText = snap.MediaDevices.IsCameraInUse ? "Camera active"
                    : snap.MediaDevices.IsMicInUse ? "Microphone active" : "No upcoming calls";
                sp.Children.Add(new TextBlock
                {
                    Text = devText,
                    Foreground = BrushFromHex(DesignTokens.TextSecondary),
                    FontSize = fontSize,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                });
                sp.Children.Add(new TextBlock
                {
                    Text = snap.MediaDevices.IsMicMuted ? "Mic muted" : "Ready",
                    Foreground = BrushFromHex(DesignTokens.TextMuted),
                    FontSize = 10,
                });
            }
            return sp;
        }

        var micMuted = snap.MediaDevices.IsMicMuted;
        Button MakeMicBtn(bool labeled)
        {
            var (btn, _, _) = MakeIconOrLabeledButton(
                micMuted ? "\uF781" : "\uE720",
                labeled ? (micMuted ? "Muted" : (snap.MediaDevices.IsMicInUse ? "Mic On" : "Mic")) : null,
                () => _controller.ToggleMicMute(),
                tintHex: micMuted ? DesignTokens.StateCritical : null,
                compact: compactRow || compactCol);
            btn.IsEnabled = snap.MediaDevices.CanMuteMic;
            return btn;
        }

        Border MakeCamBadge(bool labeled)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
            var camColor = snap.MediaDevices.IsCameraInUse ? DesignTokens.AccentPrayer : DesignTokens.TextMuted;
            sp.Children.Add(new FontIcon { Glyph = "\uE714", FontSize = compactCol ? 10 : 11, Foreground = BrushFromHex(camColor) });
            if (labeled)
            {
                sp.Children.Add(new TextBlock
                {
                    Text = snap.MediaDevices.IsCameraInUse ? "Cam On" : "Cam",
                    FontSize = 10.5,
                    Foreground = BrushFromHex(camColor),
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                });
            }
            return new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = labeled ? new Thickness(8, 4, 8, 4) : new Thickness(6, 4, 6, 4),
                Background = BrushFromHex(DesignTokens.TextPrimary, DesignTokens.FillPillAlpha),
                BorderBrush = BrushFromHex(DesignTokens.TextPrimary, DesignTokens.HairlineAlpha),
                BorderThickness = new Thickness(1),
                Child = sp,
            };
        }

        Button? MakeJoinBtn(bool expandedLabel, bool stretch)
        {
            if (m is null || !m.CanJoin(now) || string.IsNullOrWhiteSpace(m.JoinUrl)) return null;
            var btn = new Button
            {
                Content = expandedLabel ? $"Join {m.Provider?.DisplayName() ?? "Meeting"}" : "Join",
                FontSize = compactCol ? 10 : 11,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Padding = compactCol ? new Thickness(8, 3, 8, 3) : new Thickness(12, 4, 12, 4),
                HorizontalAlignment = stretch ? HorizontalAlignment.Stretch : HorizontalAlignment.Left,
                Background = BrushFromHex(DesignTokens.TextPrimary),
                Foreground = BrushFromHex(DesignTokens.NotchBg),
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(12),
            };
            btn.Click += (_, _) => TrayHookHelpers.OpenPath(m.JoinUrl);
            return btn;
        }

        // Wide single-row (2x1+)
        if (compactRow && cols >= 2)
        {
            var row = new Grid { ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(MakeTitleBlock(12.5, 1));

            var acts = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            acts.Children.Add(MakeMicBtn(labeled: cols >= 3));
            acts.Children.Add(MakeCamBadge(labeled: cols >= 3));
            if (MakeJoinBtn(expandedLabel: false, stretch: false) is { } jBtn) acts.Children.Add(jBtn);
            Grid.SetColumn(acts, 1);
            row.Children.Add(acts);
            Grid.SetRow(row, 1);
            root.Children.Add(row);
            return root;
        }

        // 1x1, 1x2, 2x2+
        var content = new Grid();
        content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var isLarge = rows >= 2 && cols >= 2;
        var titleEl = MakeTitleBlock(isLarge ? 15 : 12, narrow ? (rows >= 2 ? 3 : 1) : 2);
        content.Children.Add(titleEl);

        if (isLarge)
        {
            var bottom = new StackPanel { Spacing = 8 };
            var pills = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            pills.Children.Add(MakeMicBtn(labeled: true));
            pills.Children.Add(MakeCamBadge(labeled: true));
            bottom.Children.Add(pills);
            if (MakeJoinBtn(expandedLabel: true, stretch: true) is { } jBtn) bottom.Children.Add(jBtn);
            Grid.SetRow(bottom, 1);
            content.Children.Add(bottom);
        }
        else if (rows >= 2)
        {
            var bottom = new StackPanel { Spacing = 6 };
            var pills = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
            pills.Children.Add(MakeMicBtn(labeled: false));
            pills.Children.Add(MakeCamBadge(labeled: false));
            bottom.Children.Add(pills);
            if (MakeJoinBtn(expandedLabel: true, stretch: true) is { } jBtn) bottom.Children.Add(jBtn);
            Grid.SetRow(bottom, 1);
            content.Children.Add(bottom);
        }
        else
        {
            var bottom = new Grid { ColumnSpacing = 4 };
            bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var pills = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            pills.Children.Add(MakeMicBtn(labeled: false));
            if (!compactCol) pills.Children.Add(MakeCamBadge(labeled: false));
            bottom.Children.Add(pills);
            if (MakeJoinBtn(expandedLabel: false, stretch: false) is { } jBtn)
            {
                jBtn.HorizontalAlignment = HorizontalAlignment.Right;
                Grid.SetColumn(jBtn, 1);
                bottom.Children.Add(jBtn);
            }
            Grid.SetRow(bottom, 1);
            content.Children.Add(bottom);
        }

        Grid.SetRow(content, 1);
        root.Children.Add(content);
        return root;
    }

    private UIElement BuildTranscribeTile(IslandViewSnapshot snap, BentoGridPlacement placement, double colWidth, uint accentHex, BentoLiveRefs refs)
    {
        var cols = placement.Cols;
        var rows = placement.Rows;
        var labeled = cols >= 2;
        var isLarge = rows >= 2 && cols >= 2;
        var compactRow = rows == 1;
        var compactCol = colWidth < 148.0;

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = new Grid { Margin = EditHeaderMargin(snap, compactRow ? 3 : 6) };
        header.Children.Add(MakeTileTitle("VOICE"));
        if (!snap.IsEditMode)
        {
            var badge = new TextBlock
            {
                Text = snap.TranscribeRecording ? "REC" : "READY",
                Foreground = BrushFromHex(snap.TranscribeRecording ? DesignTokens.StateCritical : accentHex),
                FontSize = 10,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Right,
            };
            refs.TranscribeBadge = badge;
            header.Children.Add(badge);
        }
        root.Children.Add(header);

        var transcriptText = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(snap.Transcript)
                ? (snap.TranscribeStatus ?? (isLarge ? "Press Record to start transcribing." : "No text yet"))
                : snap.Transcript,
            Foreground = BrushFromHex(string.IsNullOrWhiteSpace(snap.Transcript) ? DesignTokens.TextSecondary : DesignTokens.TextPrimary),
            FontSize = isLarge ? 12 : 11,
            MaxLines = rows >= 2 ? 7 : 2,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        refs.TranscribeText = transcriptText;

        if (isLarge)
        {
            var box = new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = BrushFromHex(DesignTokens.TextPrimary, 10),
                BorderBrush = BrushFromHex(DesignTokens.TextPrimary, 16),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(9, 7, 9, 7),
                Margin = new Thickness(0, 0, 0, 8),
                Child = new ScrollViewer
                {
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                    Content = transcriptText,
                },
            };
            Grid.SetRow(box, 1);
            root.Children.Add(box);
        }
        else
        {
            transcriptText.VerticalAlignment = VerticalAlignment.Top;
            Grid.SetRow(transcriptText, 1);
            root.Children.Add(transcriptText);
        }

        var btns = new Grid { ColumnSpacing = 4 };
        btns.ColumnDefinitions.Add(new ColumnDefinition { Width = labeled ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
        btns.ColumnDefinitions.Add(new ColumnDefinition { Width = labeled ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
        btns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var (rec, recIcon, recLabel) = MakeIconOrLabeledButton(
            snap.TranscribeRecording ? "\uE71A" : "\uE720",
            labeled ? (snap.TranscribeRecording ? "Stop" : "Record") : null,
            () => _ = _controller.ToggleTranscribeAsync(),
            tintHex: snap.TranscribeRecording ? DesignTokens.StateCritical : DesignTokens.TextPrimary,
            compact: compactCol || !labeled,
            stretch: labeled);
        refs.TranscribeRecBtn = rec;
        refs.TranscribeRecIcon = recIcon;
        refs.TranscribeRecLabel = recLabel;
        btns.Children.Add(rec);

        var (copy, _, _) = MakeIconOrLabeledButton(
            "\uE8C8",
            labeled ? "Copy" : null,
            () => _controller.CopyTranscript(),
            compact: compactCol || !labeled,
            stretch: labeled);
        Grid.SetColumn(copy, 1);
        btns.Children.Add(copy);

        var (clr, _, _) = MakeIconOrLabeledButton(
            "\uE711",
            labeled ? "Clear" : null,
            () => _controller.ClearTranscribe(),
            compact: compactCol || !labeled,
            stretch: labeled);
        if (!labeled) clr.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetColumn(clr, 2);
        btns.Children.Add(clr);

        Grid.SetRow(btns, 2);
        root.Children.Add(btns);
        return root;
    }

    private UIElement BuildTimerTile(IslandViewSnapshot snap, BentoGridPlacement placement, double colWidth, uint accentHex, BentoLiveRefs refs)
    {
        var cols = placement.Cols;
        var rows = placement.Rows;
        var narrow = cols == 1;
        var compactRow = rows == 1;
        var compactCol = colWidth < 148.0;
        var frac = snap.Timer.Duration.TotalSeconds > 0
            ? (float)(1.0 - (snap.Timer.Remaining.TotalSeconds / snap.Timer.Duration.TotalSeconds))
            : 0f;

        var timerAccentHex = snap.Timer.Mode == PomodoroMode.Pomodoro && snap.Timer.Phase != PomodoroPhase.Focus
            ? DesignTokens.ProviderAntigravity
            : accentHex;

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var header = new Grid { Margin = EditHeaderMargin(snap, compactRow ? 3 : 6) };
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        titleRow.Children.Add(MakeTileTitle(snap.Timer.Mode == PomodoroMode.Pomodoro ? "POMODORO" : "TIMER"));
        if (!narrow && !snap.IsEditMode)
        {
            var phaseBadge = new TextBlock
            {
                Text = snap.Timer.PhaseLabel,
                FontFamily = DesignTokens.MonoFont,
                FontSize = 9.5,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = BrushFromHex(timerAccentHex),
                VerticalAlignment = VerticalAlignment.Center,
            };
            refs.TimerPhaseBadge = phaseBadge;
            titleRow.Children.Add(phaseBadge);
        }
        header.Children.Add(titleRow);
        if (!snap.IsEditMode && cols >= 2)
        {
            var presetRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Right };
            var isPomo = snap.Timer.Mode == PomodoroMode.Pomodoro;
            var pomoChip = new Button
            {
                Content = "Pomo",
                FontSize = 9.5,
                Padding = new Thickness(5, 1, 5, 1),
                CornerRadius = new CornerRadius(6),
                Background = BrushFromHex(isPomo ? timerAccentHex : DesignTokens.TextPrimary, (byte)(isPomo ? 46 : 18)),
                Foreground = BrushFromHex(isPomo ? timerAccentHex : DesignTokens.TextSecondary),
                BorderThickness = new Thickness(0),
            };
            pomoChip.Click += (_, _) => _controller.StartPomodoroFocus();
            presetRow.Children.Add(pomoChip);

            foreach (var mins in new[] { 15, 25, 45 })
            {
                var active = !isPomo && (int)snap.Timer.Duration.TotalMinutes == mins;
                var chip = new Button
                {
                    Content = $"{mins}m",
                    FontSize = 9.5,
                    Padding = new Thickness(5, 1, 5, 1),
                    CornerRadius = new CornerRadius(6),
                    Background = BrushFromHex(active ? accentHex : DesignTokens.TextPrimary, (byte)(active ? 46 : 18)),
                    Foreground = BrushFromHex(active ? accentHex : DesignTokens.TextSecondary),
                    BorderThickness = new Thickness(0),
                };
                var m = mins;
                chip.Click += (_, _) => _controller.SetTimerPreset(TimeSpan.FromMinutes(m));
                presetRow.Children.Add(chip);
            }
            header.Children.Add(presetRow);
        }
        root.Children.Add(header);

        // 1x1: compact countdown + bar + icon buttons (fits cleanly down to colWidth 128)
        if (compactRow && narrow)
        {
            var body = new Grid();
            body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var val = DesignTokens.ApplyTabular(new TextBlock
            {
                Text = snap.Timer.Formatted,
                FontFamily = DesignTokens.DisplayFont,
                Foreground = BrushFromHex(DesignTokens.TextPrimary),
                FontSize = compactCol ? 20 : 24,
                FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                CharacterSpacing = -25,
            });
            refs.TimerValue = val;
            body.Children.Add(val);

            var (bar, barRefs) = MakeProgressBarWithRefs(frac, accentHex);
            refs.TimerBar = barRefs;
            bar.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetRow(bar, 1);
            body.Children.Add(bar);

            var btns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            var (toggle, toggleIcon, toggleLabel) = MakeIconOrLabeledButton(snap.Timer.Running ? "\uE769" : "\uE768", null, () => _controller.ToggleTimer(), DesignTokens.TextPrimary, compact: true);
            refs.TimerToggleBtn = toggle;
            refs.TimerToggleIcon = toggleIcon;
            refs.TimerToggleLabel = toggleLabel;
            var (reset, _, _) = MakeIconOrLabeledButton("\uE72C", null, () => _controller.ResetTimer(), compact: true);
            btns.Children.Add(toggle);
            btns.Children.Add(reset);
            Grid.SetRow(btns, 2);
            body.Children.Add(btns);

            Grid.SetRow(body, 1);
            root.Children.Add(body);
            return root;
        }

        // Wide single row (2x1+)
        if (compactRow)
        {
            var split = new Grid { ColumnSpacing = 12 };
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 4 };
            var val = DesignTokens.ApplyTabular(new TextBlock
            {
                Text = snap.Timer.Formatted,
                FontFamily = DesignTokens.DisplayFont,
                Foreground = BrushFromHex(DesignTokens.TextPrimary),
                FontSize = cols >= 3 ? 30 : 26,
                FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                CharacterSpacing = -25,
            });
            refs.TimerValue = val;
            left.Children.Add(val);
            var (bar, barRefs) = MakeProgressBarWithRefs(frac, accentHex);
            refs.TimerBar = barRefs;
            left.Children.Add(bar);
            split.Children.Add(left);

            var btns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            var (toggle, toggleIcon, toggleLabel) = MakeIconOrLabeledButton(
                snap.Timer.Running ? "\uE769" : "\uE768",
                cols >= 3 ? (snap.Timer.Running ? "Pause" : "Start") : null,
                () => _controller.ToggleTimer(),
                DesignTokens.TextPrimary,
                compact: cols < 3);
            refs.TimerToggleBtn = toggle;
            refs.TimerToggleIcon = toggleIcon;
            refs.TimerToggleLabel = toggleLabel;
            var (reset, _, _) = MakeIconOrLabeledButton("\uE72C", cols >= 3 ? "Reset" : null, () => _controller.ResetTimer(), compact: cols < 3);
            btns.Children.Add(toggle);
            btns.Children.Add(reset);
            Grid.SetColumn(btns, 1);
            split.Children.Add(btns);

            Grid.SetRow(split, 1);
            root.Children.Add(split);
            return root;
        }

        // 1x2 tall column: centered ring gauge + status + icon controls
        if (narrow)
        {
            var body = new Grid();
            body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var ringSize = compactCol ? 72.0 : 84.0;
            var (ring, ringRefs) = MakeRingGaugeWithRefs(frac, accentHex, ringSize, 5.5, snap.Timer.Formatted, compactCol ? 16 : 19);
            refs.TimerRing = ringRefs;
            refs.TimerShowSecondsRingText = true;
            ring.HorizontalAlignment = HorizontalAlignment.Center;
            ring.VerticalAlignment = VerticalAlignment.Center;
            body.Children.Add(ring);

            var status = new TextBlock
            {
                Text = FormatTimerStatus(snap.Timer),
                Foreground = BrushFromHex(DesignTokens.TextSecondary),
                FontSize = 10.5,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 8),
            };
            refs.TimerStatusText = status;
            Grid.SetRow(status, 1);
            body.Children.Add(status);

            var btns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center };
            var (toggle, toggleIcon, toggleLabel) = MakeIconOrLabeledButton(snap.Timer.Running ? "\uE769" : "\uE768", null, () => _controller.ToggleTimer(), DesignTokens.TextPrimary, compact: false);
            refs.TimerToggleBtn = toggle;
            refs.TimerToggleIcon = toggleIcon;
            refs.TimerToggleLabel = toggleLabel;
            var (reset, _, _) = MakeIconOrLabeledButton("\uE72C", null, () => _controller.ResetTimer(), compact: false);
            btns.Children.Add(toggle);
            btns.Children.Add(reset);
            Grid.SetRow(btns, 2);
            body.Children.Add(btns);

            Grid.SetRow(body, 1);
            root.Children.Add(body);
            return root;
        }

        // 2x2 / 3x2 / 4x2: hero ring + large countdown + full-width labeled controls
        var hero = new Grid();
        hero.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        hero.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var topRow = new Grid { ColumnSpacing = 14, VerticalAlignment = VerticalAlignment.Center };
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var (heroRing, heroRingRefs) = MakeRingGaugeWithRefs(frac, accentHex, 82, 6, null, 18, centerGlyph: "\uE916");
        refs.TimerRing = heroRingRefs;
        refs.TimerShowSecondsRingText = false;
        topRow.Children.Add(heroRing);

        var meta = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
        var heroVal = DesignTokens.ApplyTabular(new TextBlock
        {
            Text = snap.Timer.Formatted,
            FontFamily = DesignTokens.DisplayFont,
            Foreground = BrushFromHex(DesignTokens.TextPrimary),
            FontSize = cols >= 3 ? 38 : 32,
            FontWeight = Microsoft.UI.Text.FontWeights.Bold,
            CharacterSpacing = -30,
        });
        refs.TimerValue = heroVal;
        meta.Children.Add(heroVal);

        var heroStatus = new TextBlock
        {
            Text = FormatTimerStatus(snap.Timer),
            Foreground = BrushFromHex(DesignTokens.TextSecondary),
            FontSize = 11.5,
        };
        refs.TimerStatusText = heroStatus;
        meta.Children.Add(heroStatus);
        Grid.SetColumn(meta, 1);
        topRow.Children.Add(meta);
        hero.Children.Add(topRow);

        var actionGrid = new Grid { ColumnSpacing = 6 };
        var showSkip = snap.Timer.Mode == PomodoroMode.Pomodoro;
        actionGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        if (showSkip) actionGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        actionGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var (heroToggle, heroToggleIcon, heroToggleLabel) = MakeIconOrLabeledButton(
            snap.Timer.Running ? "\uE769" : "\uE768",
            snap.Timer.Running ? "Pause" : "Start",
            () => _controller.ToggleTimer(),
            DesignTokens.TextPrimary,
            compact: false,
            stretch: true);
        refs.TimerToggleBtn = heroToggle;
        refs.TimerToggleIcon = heroToggleIcon;
        refs.TimerToggleLabel = heroToggleLabel;
        actionGrid.Children.Add(heroToggle);

        var resetCol = 1;
        if (showSkip)
        {
            var (skipBtn, _, _) = MakeIconOrLabeledButton("\uE893", null, () => _controller.SkipPomodoroPhase(), compact: false);
            ToolTipService.SetToolTip(skipBtn, "Next Pomodoro phase");
            Grid.SetColumn(skipBtn, 1);
            actionGrid.Children.Add(skipBtn);
            resetCol = 2;
        }

        var (heroReset, _, _) = MakeIconOrLabeledButton("\uE72C", showSkip ? "Stop" : "Reset", () =>
        {
            if (showSkip) _controller.StopTimer();
            else _controller.ResetTimer();
        }, compact: false, stretch: true);
        Grid.SetColumn(heroReset, resetCol);
        actionGrid.Children.Add(heroReset);

        Grid.SetRow(actionGrid, 1);
        hero.Children.Add(actionGrid);

        Grid.SetRow(hero, 1);
        root.Children.Add(hero);
        return root;
    }

    private static string FormatTimerStatus(PomodoroSnapshot timer) => timer.StatusText;

    private UIElement BuildNowPlayingTile(IslandViewSnapshot snap, BentoGridPlacement placement, double colWidth, double rowHeight, uint accentHex, BentoLiveRefs refs)
    {
        var cols = placement.Cols;
        var rows = placement.Rows;
        var narrow = cols == 1;
        var compactRow = rows == 1;
        var compactCol = colWidth < 148.0;
        var np = snap.NowPlaying;
        var hasProgress = np is not null && np.DurationSeconds is > 1.0;
        var dur = np?.DurationSeconds ?? 0;
        var elapsed = np?.CurrentElapsed(DateTimeOffset.Now) ?? 0;
        var frac = dur > 1.0 ? (float)Math.Clamp(elapsed / dur, 0.0, 1.0) : 0f;

        Border MakeArtBox(double size, double corner)
        {
            var box = new Border
            {
                Width = size,
                Height = size,
                CornerRadius = new CornerRadius(corner),
                Background = BrushFromHex(DesignTokens.TextPrimary, DesignTokens.FillPillAlpha),
                BorderBrush = BrushFromHex(DesignTokens.TextPrimary, DesignTokens.HairlineAlpha),
                BorderThickness = new Thickness(1),
            };
            var artImg = GetCachedArtwork(np);
            if (artImg is not null)
            {
                box.Child = new Image { Source = artImg, Stretch = Stretch.UniformToFill };
            }
            else
            {
                box.Child = new FontIcon { Glyph = "\uEC4F", FontSize = size >= 70 ? 22 : 12, Foreground = BrushFromHex(DesignTokens.TextMuted) };
            }
            return box;
        }

        Grid? MakeSeekRow(bool showTimes)
        {
            if (!hasProgress) return null;
            var host = new Grid { RowSpacing = 3 };
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            if (showTimes) host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var (seekBar, seekRefs) = MakeProgressBarWithRefs(frac, accentHex);
            var hitArea = new Grid { Height = 12, Background = BrushFromHex(0x000000, 0) };
            seekBar.VerticalAlignment = VerticalAlignment.Center;
            hitArea.Children.Add(seekBar);
            TextBlock? elTb = null;
            var scrubbing = false;
            var pendingSeek = elapsed;

            void ApplyScrubPosition(PointerRoutedEventArgs e)
            {
                if (hitArea.ActualWidth <= 1 || dur <= 1.0) return;
                var ratio = Math.Clamp(e.GetCurrentPoint(hitArea).Position.X / hitArea.ActualWidth, 0.0, 1.0);
                pendingSeek = ratio * dur;
                seekRefs.Update((float)ratio, accentHex);
                if (elTb is not null) elTb.Text = FormatTime(pendingSeek);
            }

            hitArea.PointerPressed += (_, e) =>
            {
                if (dur <= 1.0 || hitArea.ActualWidth <= 1) return;
                scrubbing = true;
                refs.NowPlayingScrubbing = true;
                hitArea.CapturePointer(e.Pointer);
                ApplyScrubPosition(e);
                e.Handled = true;
            };
            hitArea.PointerMoved += (_, e) =>
            {
                if (!scrubbing) return;
                ApplyScrubPosition(e);
                e.Handled = true;
            };
            void EndScrub(PointerRoutedEventArgs e)
            {
                if (!scrubbing) return;
                scrubbing = false;
                refs.NowPlayingScrubbing = false;
                ApplyScrubPosition(e);
                try { hitArea.ReleasePointerCapture(e.Pointer); } catch { }
                _ = _controller.SeekMediaAsync(pendingSeek);
                e.Handled = true;
            }
            hitArea.PointerReleased += (_, e) => EndScrub(e);
            hitArea.PointerCaptureLost += (_, e) => EndScrub(e);

            refs.NowPlayingBar = seekRefs;
            host.Children.Add(hitArea);

            if (showTimes)
            {
                var times = new Grid();
                elTb = DesignTokens.ApplyTabular(new TextBlock
                {
                    Text = FormatTime(elapsed),
                    FontFamily = DesignTokens.MonoFont,
                    FontSize = 9.5,
                    Foreground = BrushFromHex(DesignTokens.TextMuted),
                });
                refs.NowPlayingElapsedText = elTb;
                times.Children.Add(elTb);
                times.Children.Add(DesignTokens.ApplyTabular(new TextBlock
                {
                    Text = FormatTime(dur),
                    FontFamily = DesignTokens.MonoFont,
                    FontSize = 9.5,
                    Foreground = BrushFromHex(DesignTokens.TextMuted),
                    HorizontalAlignment = HorizontalAlignment.Right,
                }));
                Grid.SetRow(times, 1);
                host.Children.Add(times);
            }
            return host;
        }

        Button MakeSeekStepButton(string stepLabel, double deltaSeconds)
        {
            var btn = new Button
            {
                Content = DesignTokens.ApplyTabular(new TextBlock
                {
                    Text = stepLabel,
                    FontFamily = DesignTokens.MonoFont,
                    FontSize = 9.5,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    Foreground = BrushFromHex(DesignTokens.TextSecondary),
                }),
                Padding = new Thickness(5, 3, 5, 3),
                MinWidth = 0,
                MinHeight = 0,
                CornerRadius = new CornerRadius(7),
                Background = BrushFromHex(DesignTokens.TextPrimary, DesignTokens.FillPillAlpha),
                BorderBrush = BrushFromHex(DesignTokens.TextPrimary, DesignTokens.HairlineAlpha),
                BorderThickness = new Thickness(1),
            };
            ToolTipService.SetToolTip(btn, deltaSeconds < 0 ? "Back 10 seconds" : "Forward 10 seconds");
            btn.Click += (_, _) =>
            {
                var curDur = np?.DurationSeconds ?? 0;
                var curPos = np?.CurrentElapsed(DateTimeOffset.Now) ?? 0;
                var target = Math.Max(0, curPos + deltaSeconds);
                if (curDur > 1.0) target = Math.Min(target, curDur);
                _ = _controller.SeekMediaAsync(target);
            };
            return btn;
        }

        StackPanel MakeControls(bool compactBtns, bool centered, double playSize = 30, bool showSkip10 = false)
        {
            var sp = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = compactBtns ? 4 : 7,
                HorizontalAlignment = centered ? HorizontalAlignment.Center : HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
            };
            if (showSkip10 && hasProgress) sp.Children.Add(MakeSeekStepButton("-10s", -10));
            sp.Children.Add(MakeGlyphButton("\uE892", () => _ = _controller.PrevMediaAsync(), compact: compactBtns));
            var playBtn = MakeGlyphButton(
                np?.IsPlaying == true ? "\uE769" : "\uE768",
                () => _ = _controller.ToggleMediaPlayPauseAsync(),
                DesignTokens.TextPrimary,
                compact: compactBtns);
            playBtn.Width = playSize;
            playBtn.Height = playSize;
            playBtn.Padding = new Thickness(0);
            playBtn.CornerRadius = new CornerRadius(playSize / 2.0);
            refs.NowPlayingPlayIcon = playBtn.Content as FontIcon;
            sp.Children.Add(playBtn);
            sp.Children.Add(MakeGlyphButton("\uE893", () => _ = _controller.NextMediaAsync(), compact: compactBtns));
            if (showSkip10 && hasProgress) sp.Children.Add(MakeSeekStepButton("+10s", 10));
            return sp;
        }

        var appBadge = cols >= 2 ? FormatMediaAppName(np?.AppName) : null;
        var reduceMotion = snap.Settings.ReduceMotion ?? !Platform.NativeWin32.AnimationsEnabled();

        Grid MakeHeader(bool showFloatBtn)
        {
            var header = new Grid { ColumnSpacing = 6, Margin = EditHeaderMargin(snap, compactRow ? 3 : 5) };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.Children.Add(MakeTileTitle("NOW PLAYING"));
            if (!string.IsNullOrEmpty(appBadge) && !snap.IsEditMode)
            {
                var appTb = new TextBlock
                {
                    Text = appBadge,
                    Foreground = BrushFromHex(DesignTokens.TextMuted),
                    FontFamily = DesignTokens.MonoFont,
                    FontSize = 9.5,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                };
                Grid.SetColumn(appTb, 1);
                header.Children.Add(appTb);
            }
            if (showFloatBtn && !snap.IsEditMode)
            {
                var floatBtn = new Button
                {
                    Content = new FontIcon { Glyph = "\uEE49", FontSize = 10, Foreground = BrushFromHex(DesignTokens.TextSecondary) },
                    Background = BrushFromHex(0x000000, 0),
                    BorderThickness = new Thickness(0),
                    Padding = new Thickness(3),
                    HorizontalAlignment = HorizontalAlignment.Right,
                };
                ToolTipService.SetToolTip(floatBtn, "Float mini player");
                floatBtn.Click += (_, _) => _controller.RequestToggleFloatingPlayer();
                Grid.SetColumn(floatBtn, 2);
                header.Children.Add(floatBtn);
            }
            return header;
        }

        // 3x2 / 4x2: large artwork split on left, typography + seek + controls on right
        if (rows >= 2 && cols >= 3)
        {
            var artSize = Math.Min(164.0, (rowHeight * 2) - 48.0);
            var split = new Grid { ColumnSpacing = 16 };
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var art = MakeArtBox(artSize, 14);
            art.VerticalAlignment = VerticalAlignment.Center;
            split.Children.Add(art);

            var right = new Grid();
            right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            right.Children.Add(MakeHeader(showFloatBtn: true));

            var meta = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 3 };
            meta.Children.Add(MakeMarqueeText(
                np?.Title ?? "Nothing playing",
                17,
                Microsoft.UI.Text.FontWeights.Bold,
                DesignTokens.TextPrimary,
                reduceMotion));
            meta.Children.Add(new TextBlock
            {
                Text = np?.Artist ?? "Windows Media",
                Foreground = BrushFromHex(DesignTokens.TextSecondary),
                FontSize = 13,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            if (!string.IsNullOrWhiteSpace(np?.Album))
            {
                meta.Children.Add(new TextBlock
                {
                    Text = np.Album,
                    Foreground = BrushFromHex(DesignTokens.TextMuted),
                    FontSize = 11.5,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                });
            }
            Grid.SetRow(meta, 1);
            right.Children.Add(meta);

            if (MakeSeekRow(showTimes: true) is { } seek)
            {
                seek.Margin = new Thickness(0, 0, 0, 8);
                Grid.SetRow(seek, 2);
                right.Children.Add(seek);
            }

            var ctrls = MakeControls(compactBtns: false, centered: false, playSize: 36, showSkip10: true);
            Grid.SetRow(ctrls, 3);
            right.Children.Add(ctrls);

            Grid.SetColumn(right, 1);
            split.Children.Add(right);
            return split;
        }

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.Children.Add(MakeHeader(showFloatBtn: !compactCol || !narrow));

        // 1x1: compact art + title/artist + controls (zero overflow inside 100px!)
        if (compactRow && narrow)
        {
            var body = new Grid();
            body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var row = new Grid { ColumnSpacing = 8, VerticalAlignment = VerticalAlignment.Center };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.Children.Add(MakeArtBox(30, 8));
            var meta = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 0 };
            meta.Children.Add(MakeMarqueeText(
                np?.Title ?? "Nothing playing",
                11.5,
                Microsoft.UI.Text.FontWeights.SemiBold,
                DesignTokens.TextPrimary,
                reduceMotion));
            meta.Children.Add(new TextBlock
            {
                Text = np?.Artist ?? "Windows Media",
                Foreground = BrushFromHex(DesignTokens.TextMuted),
                FontSize = 10,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            Grid.SetColumn(meta, 1);
            row.Children.Add(meta);
            body.Children.Add(row);

            var ctrls = MakeControls(compactBtns: true, centered: true, playSize: 26);
            Grid.SetRow(ctrls, 1);
            body.Children.Add(ctrls);

            Grid.SetRow(body, 1);
            root.Children.Add(body);
            return root;
        }

        // 2x1 / 3x1 / 4x1 wide row
        if (compactRow)
        {
            var row = new Grid { ColumnSpacing = 10, VerticalAlignment = VerticalAlignment.Center };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            row.Children.Add(MakeArtBox(54, 10));
            var meta = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
            meta.Children.Add(MakeMarqueeText(
                np?.Title ?? "Nothing playing",
                13,
                Microsoft.UI.Text.FontWeights.SemiBold,
                DesignTokens.TextPrimary,
                reduceMotion));
            meta.Children.Add(new TextBlock
            {
                Text = np?.Artist ?? "Windows Media",
                Foreground = BrushFromHex(DesignTokens.TextSecondary),
                FontSize = 11,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            if (MakeSeekRow(showTimes: cols >= 3) is { } seek)
            {
                seek.Margin = new Thickness(0, 3, 0, 0);
                meta.Children.Add(seek);
            }
            Grid.SetColumn(meta, 1);
            row.Children.Add(meta);

            var ctrls = MakeControls(compactBtns: cols == 2, centered: false, playSize: 32);
            Grid.SetColumn(ctrls, 2);
            row.Children.Add(ctrls);

            Grid.SetRow(row, 1);
            root.Children.Add(row);
            return root;
        }

        // 1x2 tall column
        if (narrow)
        {
            var body = new Grid();
            body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var art = MakeArtBox(compactCol ? 68 : 78, 12);
            art.HorizontalAlignment = HorizontalAlignment.Center;
            art.VerticalAlignment = VerticalAlignment.Center;
            body.Children.Add(art);

            var meta = new StackPanel { Spacing = 1, Margin = new Thickness(0, 4, 0, 4) };
            meta.Children.Add(MakeMarqueeText(
                np?.Title ?? "Nothing playing",
                12,
                Microsoft.UI.Text.FontWeights.SemiBold,
                DesignTokens.TextPrimary,
                reduceMotion));
            meta.Children.Add(new TextBlock
            {
                Text = np?.Artist ?? "Windows Media",
                Foreground = BrushFromHex(DesignTokens.TextMuted),
                FontSize = 10.5,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            Grid.SetRow(meta, 1);
            body.Children.Add(meta);

            if (MakeSeekRow(showTimes: true) is { } seek)
            {
                seek.Margin = new Thickness(0, 0, 0, 6);
                Grid.SetRow(seek, 2);
                body.Children.Add(seek);
            }

            var ctrls = MakeControls(compactBtns: true, centered: true, playSize: 28);
            Grid.SetRow(ctrls, 3);
            body.Children.Add(ctrls);

            Grid.SetRow(body, 1);
            root.Children.Add(body);
            return root;
        }

        // 2x2 square hero
        var heroBody = new Grid();
        heroBody.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        heroBody.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        heroBody.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var heroTop = new Grid { ColumnSpacing = 12, VerticalAlignment = VerticalAlignment.Center };
        heroTop.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        heroTop.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        heroTop.Children.Add(MakeArtBox(compactCol ? 72 : 84, 12));

        var heroMeta = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
        heroMeta.Children.Add(MakeMarqueeText(
            np?.Title ?? "Nothing playing",
            14.5,
            Microsoft.UI.Text.FontWeights.Bold,
            DesignTokens.TextPrimary,
            reduceMotion));
        heroMeta.Children.Add(new TextBlock
        {
            Text = np?.Artist ?? "Windows Media",
            Foreground = BrushFromHex(DesignTokens.TextSecondary),
            FontSize = 12,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        if (!string.IsNullOrWhiteSpace(np?.Album))
        {
            heroMeta.Children.Add(new TextBlock
            {
                Text = np.Album,
                Foreground = BrushFromHex(DesignTokens.TextMuted),
                FontSize = 10.5,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
        }
        Grid.SetColumn(heroMeta, 1);
        heroTop.Children.Add(heroMeta);
        heroBody.Children.Add(heroTop);

        if (MakeSeekRow(showTimes: true) is { } heroSeek)
        {
            heroSeek.Margin = new Thickness(0, 0, 0, 8);
            Grid.SetRow(heroSeek, 1);
            heroBody.Children.Add(heroSeek);
        }

        var heroCtrls = MakeControls(compactBtns: false, centered: true, playSize: 34, showSkip10: !compactCol);
        Grid.SetRow(heroCtrls, 2);
        heroBody.Children.Add(heroCtrls);

        Grid.SetRow(heroBody, 1);
        root.Children.Add(heroBody);
        return root;
    }

    private UIElement BuildSystemTile(IslandViewSnapshot snap, BentoGridPlacement placement, double colWidth, uint accentHex, BentoLiveRefs refs)
    {
        var cols = placement.Cols;
        var rows = placement.Rows;
        var narrow = cols == 1;
        var compactRow = rows == 1;
        var compactCol = colWidth < 148.0;

        var cpuPct = (int)Math.Round(snap.CpuPercent);
        var ramPct = (int)Math.Round(snap.RamPercent);
        var cpuHex = cpuPct >= 90 ? DesignTokens.StateCritical : cpuPct >= 75 ? DesignTokens.StateWarning : accentHex;
        var ramHex = ramPct >= 90 ? DesignTokens.StateCritical : ramPct >= 80 ? DesignTokens.StateWarning : DesignTokens.ProviderAntigravity;

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var header = new Grid { Margin = EditHeaderMargin(snap, compactRow ? 3 : 6) };
        header.Children.Add(MakeTileTitle("SYSTEM"));
        if (!snap.IsEditMode && snap.StayAwake && cols >= 2)
        {
            header.Children.Add(new TextBlock
            {
                Text = "Screen awake",
                Foreground = BrushFromHex(accentHex),
                FontSize = 10,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Right,
            });
        }
        root.Children.Add(header);

        FrameworkElement MakeActionCluster(bool labeled, bool verticalStack, bool expandedLabels)
        {
            var awakeLabel = expandedLabels ? "Stay Awake" : "Awake";
            refs.SystemAwakeOffLabel = awakeLabel;
            var (awake, awakeIcon, awakeLbl) = MakeIconOrLabeledButton(
                "\uE7F4",
                labeled ? (snap.StayAwake ? "Awake On" : awakeLabel) : null,
                () => _controller.ToggleStayAwake(),
                tintHex: snap.StayAwake ? accentHex : null,
                compact: !labeled || compactCol,
                stretch: labeled || verticalStack);
            refs.SystemAwakeBtn = awake;
            refs.SystemAwakeIcon = awakeIcon;
            refs.SystemAwakeLabel = awakeLbl;

            var (focus, _, _) = MakeIconOrLabeledButton(
                "\uE916",
                labeled ? (snap.Timer.Running ? snap.Timer.PhaseLabel : (expandedLabels ? "Focus 25m" : "Focus")) : null,
                () =>
                {
                    if (snap.Timer.Running) _controller.StopTimer();
                    else _controller.StartPomodoroFocus();
                },
                tintHex: snap.Timer.Running ? accentHex : null,
                compact: !labeled || compactCol,
                stretch: labeled || verticalStack);

            var (voice, _, _) = MakeIconOrLabeledButton(
                "\uE720",
                labeled ? (snap.TranscribeRecording ? "Listening" : "Voice") : null,
                () => _ = _controller.ToggleTranscribeAsync(),
                tintHex: snap.TranscribeRecording ? DesignTokens.StateCritical : null,
                compact: !labeled || compactCol,
                stretch: labeled || verticalStack);

            if (verticalStack)
            {
                var st = new StackPanel { Spacing = 4 };
                st.Children.Add(awake);
                st.Children.Add(focus);
                st.Children.Add(voice);
                return st;
            }

            var grid = new Grid { ColumnSpacing = compactCol ? 4 : 6 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = labeled ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = labeled ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = labeled ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
            grid.Children.Add(awake);
            Grid.SetColumn(focus, 1);
            grid.Children.Add(focus);
            Grid.SetColumn(voice, 2);
            grid.Children.Add(voice);
            return grid;
        }

        // 1x1: compact CPU + RAM mini bars + 3 icon buttons (fits inside colWidth 128!)
        if (compactRow && narrow)
        {
            var body = new Grid();
            body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var bars = new StackPanel { Spacing = 4 };
            var (cpuRow, cpuValTb, cpuBarRefs) = MakeCompactMetricRow("CPU", $"{cpuPct}%", (float)(snap.CpuPercent / 100.0), cpuHex);
            refs.SystemCpuValue = cpuValTb;
            refs.SystemCpuBar = cpuBarRefs;
            bars.Children.Add(cpuRow);

            var (ramRow, ramValTb, ramBarRefs) = MakeCompactMetricRow("RAM", $"{ramPct}%", (float)(snap.RamPercent / 100.0), ramHex);
            refs.SystemRamValue = ramValTb;
            refs.SystemRamBar = ramBarRefs;
            bars.Children.Add(ramRow);
            body.Children.Add(bars);

            var actions = MakeActionCluster(labeled: false, verticalStack: false, expandedLabels: false);
            Grid.SetRow(actions, 2);
            body.Children.Add(actions);

            Grid.SetRow(body, 1);
            root.Children.Add(body);
            return root;
        }

        // 1x2 tall column: CPU + RAM ring rows + 3 stacked full-width labeled buttons
        if (narrow)
        {
            var body = new Grid();
            body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var cards = new StackPanel { Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
            var (cpuCard, cpuRingRefs, cpuVal) = MakeMetricRingCard("CPU", $"{cpuPct}%", (float)(snap.CpuPercent / 100.0), cpuHex, compact: true);
            refs.SystemCpuRing = cpuRingRefs;
            refs.SystemCpuValue = cpuVal;
            cards.Children.Add(cpuCard);

            var (ramCard, ramRingRefs, ramVal) = MakeMetricRingCard("RAM", $"{ramPct}%", (float)(snap.RamPercent / 100.0), ramHex, compact: true);
            refs.SystemRamRing = ramRingRefs;
            refs.SystemRamValue = ramVal;
            cards.Children.Add(ramCard);
            body.Children.Add(cards);

            var actions = MakeActionCluster(labeled: true, verticalStack: true, expandedLabels: false);
            Grid.SetRow(actions, 1);
            body.Children.Add(actions);

            Grid.SetRow(body, 1);
            root.Children.Add(body);
            return root;
        }

        // 2x1 / 3x1 / 4x1 and 2x2 / 3x2 / 4x2: side-by-side CPU & RAM cards + sparkline/network (2x2+) + labeled action row
        var wideBody = new Grid();
        wideBody.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        if (!compactRow) wideBody.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        wideBody.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var metrics = new Grid { ColumnSpacing = 8 };
        metrics.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        metrics.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var (cCard, cRing, cVal) = MakeMetricRingCard("CPU", $"{cpuPct}%", (float)(snap.CpuPercent / 100.0), cpuHex, compact: compactRow);
        refs.SystemCpuRing = cRing;
        refs.SystemCpuValue = cVal;
        metrics.Children.Add(cCard);

        var (rCard, rRing, rVal) = MakeMetricRingCard("RAM", $"{ramPct}%", (float)(snap.RamPercent / 100.0), ramHex, compact: compactRow);
        refs.SystemRamRing = rRing;
        refs.SystemRamValue = rVal;
        Grid.SetColumn(rCard, 1);
        metrics.Children.Add(rCard);

        wideBody.Children.Add(metrics);

        var actionRowIndex = 1;
        if (!compactRow)
        {
            var telemetryStrip = new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = BrushFromHex(DesignTokens.TextPrimary, 10),
                BorderBrush = BrushFromHex(DesignTokens.TextPrimary, 16),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 5, 10, 5),
                Margin = new Thickness(0, 8, 0, 0),
            };
            var stripGrid = new Grid { ColumnSpacing = 10 };
            stripGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            stripGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            const double sparkW = 86;
            const double sparkH = 20;
            var sparkCanvas = new Canvas { Width = sparkW, Height = sparkH, VerticalAlignment = VerticalAlignment.Center };
            var sparkLine = new Polyline
            {
                Stroke = BrushFromHex(cpuHex),
                StrokeThickness = 1.6,
                StrokeLineJoin = PenLineJoin.Round,
            };
            UpdateSparklinePoints(sparkLine, snap.CpuHistory, sparkW, sparkH);
            sparkCanvas.Children.Add(sparkLine);
            refs.SystemCpuSparkline = sparkLine;
            refs.SystemSparklineWidth = sparkW;
            refs.SystemSparklineHeight = sparkH;
            stripGrid.Children.Add(sparkCanvas);

            var netTb = DesignTokens.ApplyTabular(new TextBlock
            {
                Text = $"↓ {NativeWin32.FormatBytesPerSec(snap.NetRxBytesPerSec)}  ↑ {NativeWin32.FormatBytesPerSec(snap.NetTxBytesPerSec)}",
                FontFamily = DesignTokens.MonoFont,
                FontSize = 10.5,
                Foreground = BrushFromHex(DesignTokens.TextSecondary),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            refs.SystemNetText = netTb;
            Grid.SetColumn(netTb, 1);
            stripGrid.Children.Add(netTb);

            telemetryStrip.Child = stripGrid;
            Grid.SetRow(telemetryStrip, 1);
            wideBody.Children.Add(telemetryStrip);
            actionRowIndex = 2;
        }

        var wideActions = MakeActionCluster(labeled: true, verticalStack: false, expandedLabels: cols >= 3);
        wideActions.Margin = new Thickness(0, compactRow ? 6 : 8, 0, 0);
        Grid.SetRow(wideActions, actionRowIndex);
        wideBody.Children.Add(wideActions);

        Grid.SetRow(wideBody, 1);
        root.Children.Add(wideBody);
        return root;
    }

    private static void UpdateSparklinePoints(Polyline line, IReadOnlyList<double> samples, double width, double height)
    {
        var pts = new PointCollection();
        if (samples.Count == 0)
        {
            pts.Add(new Point(0, height - 2));
            pts.Add(new Point(width, height - 2));
            line.Points = pts;
            return;
        }
        if (samples.Count == 1)
        {
            var y = height - 2 - (Math.Clamp(samples[0], 0, 100) / 100.0 * (height - 4));
            pts.Add(new Point(0, y));
            pts.Add(new Point(width, y));
            line.Points = pts;
            return;
        }
        var step = width / (samples.Count - 1);
        for (var i = 0; i < samples.Count; i++)
        {
            var frac = Math.Clamp(samples[i], 0, 100) / 100.0;
            var y = (height - 2) - (frac * (height - 4));
            pts.Add(new Point(i * step, y));
        }
        line.Points = pts;
    }

    private static (StackPanel Row, TextBlock ValueTb, ProgressBarRefs Bar) MakeCompactMetricRow(string label, string value, float frac, uint colorHex)
    {
        var sp = new StackPanel { Spacing = 2 };
        var top = new Grid();
        top.Children.Add(new TextBlock { Text = label, FontSize = 9.5, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = BrushFromHex(DesignTokens.TextSecondary) });
        var valTb = DesignTokens.ApplyTabular(new TextBlock { Text = value, FontSize = 10, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = BrushFromHex(DesignTokens.TextPrimary), HorizontalAlignment = HorizontalAlignment.Right });
        top.Children.Add(valTb);
        sp.Children.Add(top);
        var (bar, barRefs) = MakeProgressBarWithRefs(frac, colorHex);
        sp.Children.Add(bar);
        return (sp, valTb, barRefs);
    }

    private static (Border Card, RingGaugeRefs Ring, TextBlock ValueTb) MakeMetricRingCard(string label, string value, float frac, uint colorHex, bool compact)
    {
        var diameter = compact ? 26.0 : 38.0;
        var (ring, ringRefs) = MakeRingGaugeWithRefs(frac, colorHex, diameter, compact ? 2.8 : 3.5, null, 9);

        var row = new Grid { ColumnSpacing = 8, VerticalAlignment = VerticalAlignment.Center };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.Children.Add(ring);

        var meta = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 0 };
        meta.Children.Add(new TextBlock { Text = label, FontSize = compact ? 10 : 11, Foreground = BrushFromHex(DesignTokens.TextSecondary) });
        var valTb = DesignTokens.ApplyTabular(new TextBlock
        {
            Text = value,
            FontFamily = DesignTokens.DisplayFont,
            FontSize = compact ? 13 : 18,
            FontWeight = Microsoft.UI.Text.FontWeights.Bold,
            Foreground = BrushFromHex(DesignTokens.TextPrimary),
        });
        meta.Children.Add(valTb);
        Grid.SetColumn(meta, 1);
        row.Children.Add(meta);

        var card = new Border
        {
            CornerRadius = new CornerRadius(10),
            Background = BrushFromHex(DesignTokens.TextPrimary, 12),
            BorderBrush = BrushFromHex(DesignTokens.TextPrimary, 16),
            BorderThickness = new Thickness(1),
            Padding = compact ? new Thickness(8, 4, 8, 4) : new Thickness(10, 8, 10, 8),
            Child = row,
        };
        return (card, ringRefs, valTb);
    }

    private static UIElement BuildBatteryTile(IslandViewSnapshot snap, BentoGridPlacement placement, double colWidth, uint accentHex, BentoLiveRefs refs)
    {
        var cols = placement.Cols;
        var rows = placement.Rows;
        var narrow = cols == 1;
        var compactRow = rows == 1;
        var compactCol = colWidth < 148.0;
        var battHex = snap.Battery.Percent <= 20 && !snap.Battery.Charging ? DesignTokens.StateCritical : accentHex;
        var frac = snap.Battery.Percent / 100f;

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var header = new Grid { Margin = EditHeaderMargin(snap, compactRow ? 3 : 6) };
        header.Children.Add(MakeTileTitle("BATTERY"));
        if (!snap.IsEditMode && cols >= 2)
        {
            header.Children.Add(new TextBlock
            {
                Text = snap.Battery.Charging ? "AC Power" : "Battery",
                Foreground = BrushFromHex(DesignTokens.TextMuted),
                FontFamily = DesignTokens.MonoFont,
                FontSize = 10,
                HorizontalAlignment = HorizontalAlignment.Right,
            });
        }
        root.Children.Add(header);

        // 1x1: compact
        if (compactRow && narrow)
        {
            var body = new Grid();
            body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var pct = DesignTokens.ApplyTabular(new TextBlock
            {
                Text = $"{snap.Battery.Percent}%",
                FontFamily = DesignTokens.DisplayFont,
                Foreground = BrushFromHex(DesignTokens.TextPrimary),
                FontSize = compactCol ? 22 : 26,
                FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                CharacterSpacing = -25,
                VerticalAlignment = VerticalAlignment.Center,
            });
            refs.BatteryPercentText = pct;
            body.Children.Add(pct);

            var (bar, barRefs) = MakeProgressBarWithRefs(frac, battHex);
            refs.BatteryBar = barRefs;
            bar.Margin = new Thickness(0, 0, 0, 5);
            Grid.SetRow(bar, 1);
            body.Children.Add(bar);

            var status = new TextBlock
            {
                Text = snap.Battery.StatusText,
                Foreground = BrushFromHex(DesignTokens.TextMuted),
                FontSize = 10,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            refs.BatteryStatusText = status;
            Grid.SetRow(status, 2);
            body.Children.Add(status);

            Grid.SetRow(body, 1);
            root.Children.Add(body);
            return root;
        }

        // 2x1, 3x1, 4x1: horizontal split
        if (compactRow)
        {
            var split = new Grid { ColumnSpacing = 12, VerticalAlignment = VerticalAlignment.Center };
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var pct = DesignTokens.ApplyTabular(new TextBlock
            {
                Text = $"{snap.Battery.Percent}%",
                FontFamily = DesignTokens.DisplayFont,
                Foreground = BrushFromHex(DesignTokens.TextPrimary),
                FontSize = 30,
                FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                CharacterSpacing = -25,
                VerticalAlignment = VerticalAlignment.Center,
            });
            refs.BatteryPercentText = pct;
            split.Children.Add(pct);

            var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 5 };
            var (bar, barRefs) = MakeProgressBarWithRefs(frac, battHex);
            refs.BatteryBar = barRefs;
            right.Children.Add(bar);
            var status = new TextBlock
            {
                Text = snap.Battery.StatusText,
                Foreground = BrushFromHex(DesignTokens.TextSecondary),
                FontSize = 11,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            refs.BatteryStatusText = status;
            right.Children.Add(status);
            Grid.SetColumn(right, 1);
            split.Children.Add(right);

            Grid.SetRow(split, 1);
            root.Children.Add(split);
            return root;
        }

        // 1x2: centered ring gauge
        if (narrow)
        {
            var body = new Grid();
            body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var (ring, ringRefs) = MakeRingGaugeWithRefs(frac, battHex, compactCol ? 72 : 82, 6, $"{snap.Battery.Percent}%", 17);
            refs.BatteryRing = ringRefs;
            refs.BatteryRingText = true;
            ring.HorizontalAlignment = HorizontalAlignment.Center;
            ring.VerticalAlignment = VerticalAlignment.Center;
            body.Children.Add(ring);

            var status = new TextBlock
            {
                Text = snap.Battery.StatusText,
                Foreground = BrushFromHex(DesignTokens.TextSecondary),
                FontSize = 10.5,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            refs.BatteryStatusText = status;
            Grid.SetRow(status, 1);
            body.Children.Add(status);

            Grid.SetRow(body, 1);
            root.Children.Add(body);
            return root;
        }

        // 2x2 / 3x2 / 4x2: hero ring + large % + bottom progress bar
        var large = new Grid();
        large.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        large.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var top = new Grid { ColumnSpacing = 14, VerticalAlignment = VerticalAlignment.Center };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var (heroRing, heroRingRefs) = MakeRingGaugeWithRefs(frac, battHex, 80, 6, null, 20, centerGlyph: snap.Battery.Charging ? "\uE945" : "\uE83F");
        refs.BatteryRing = heroRingRefs;
        refs.BatteryRingText = false;
        top.Children.Add(heroRing);

        var meta = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
        var heroPct = DesignTokens.ApplyTabular(new TextBlock
        {
            Text = $"{snap.Battery.Percent}%",
            FontFamily = DesignTokens.DisplayFont,
            Foreground = BrushFromHex(DesignTokens.TextPrimary),
            FontSize = 36,
            FontWeight = Microsoft.UI.Text.FontWeights.Bold,
            CharacterSpacing = -30,
        });
        refs.BatteryPercentText = heroPct;
        meta.Children.Add(heroPct);
        var heroStatus = new TextBlock
        {
            Text = snap.Battery.StatusText,
            Foreground = BrushFromHex(DesignTokens.TextSecondary),
            FontSize = 11.5,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        refs.BatteryStatusText = heroStatus;
        meta.Children.Add(heroStatus);
        Grid.SetColumn(meta, 1);
        top.Children.Add(meta);
        large.Children.Add(top);

        var (heroBar, heroBarRefs) = MakeProgressBarWithRefs(frac, battHex);
        refs.BatteryBar = heroBarRefs;
        Grid.SetRow(heroBar, 1);
        large.Children.Add(heroBar);

        Grid.SetRow(large, 1);
        root.Children.Add(large);
        return root;
    }

    private UIElement BuildClipboardTile(IslandViewSnapshot snap, BentoGridPlacement placement, uint accentHex)
    {
        var cols = placement.Cols;
        var compactRow = placement.Rows == 1;
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var header = new Grid { Margin = EditHeaderMargin(snap, compactRow ? 3 : 5) };
        header.Children.Add(MakeTileTitle("CLIPBOARD"));
        if (!snap.IsEditMode && snap.ClipboardItems.Count > 0)
        {
            var rightHeader = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
            };
            if (cols >= 2 && snap.ClipboardItems.Any(c => !c.IsPinned))
            {
                var clrBtn = new Button
                {
                    Content = new TextBlock
                    {
                        Text = "Clear",
                        FontSize = 10,
                        Foreground = BrushFromHex(DesignTokens.TextMuted),
                    },
                    Padding = new Thickness(4, 1, 4, 1),
                    MinWidth = 0,
                    MinHeight = 0,
                    Background = BrushFromHex(0x000000, 0),
                    BorderThickness = new Thickness(0),
                };
                ToolTipService.SetToolTip(clrBtn, "Clear unpinned history");
                clrBtn.Click += (_, _) => _controller.ClearUnpinnedClipboard();
                rightHeader.Children.Add(clrBtn);
            }
            rightHeader.Children.Add(new TextBlock
            {
                Text = snap.ClipboardItems.Count.ToString(),
                Foreground = BrushFromHex(DesignTokens.TextMuted),
                FontFamily = DesignTokens.MonoFont,
                FontSize = 10,
                VerticalAlignment = VerticalAlignment.Center,
            });
            header.Children.Add(rightHeader);
        }
        root.Children.Add(header);

        if (snap.ClipboardItems.Count == 0)
        {
            var empty = new TextBlock
            {
                Text = "Copy text to save",
                Foreground = BrushFromHex(DesignTokens.TextMuted),
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetRow(empty, 1);
            root.Children.Add(empty);
            return root;
        }

        var limit = compactRow ? (cols >= 3 ? 6 : 2) : (cols >= 3 ? 16 : 10);
        var shown = snap.ClipboardItems.Take(limit).ToList();

        Button MakeClipBtn(ClipboardEntry entry)
        {
            var row = new Grid { ColumnSpacing = 5 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            if (entry.IsPinned)
            {
                var pinIcon = new FontIcon
                {
                    Glyph = "\uE718",
                    FontSize = 9,
                    Foreground = BrushFromHex(accentHex),
                    VerticalAlignment = VerticalAlignment.Center,
                };
                row.Children.Add(pinIcon);
            }

            var previewTb = new TextBlock
            {
                Text = entry.Preview,
                FontSize = 10.5,
                Foreground = BrushFromHex(DesignTokens.TextPrimary),
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(previewTb, 1);
            row.Children.Add(previewTb);

            var copiedTag = new TextBlock
            {
                Text = "Copied",
                FontSize = 9.5,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = BrushFromHex(accentHex),
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed,
            };
            Grid.SetColumn(copiedTag, 2);
            row.Children.Add(copiedTag);

            var btn = new Button
            {
                Content = row,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(7, 3, 7, 3),
                Background = BrushFromHex(DesignTokens.TextPrimary, (byte)(entry.IsPinned ? 24 : 16)),
                BorderBrush = BrushFromHex(entry.IsPinned ? accentHex : DesignTokens.TextPrimary, (byte)(entry.IsPinned ? 90 : 18)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
            };
            btn.Click += (_, _) =>
            {
                _controller.CopyClipboardEntry(entry.Id);
                copiedTag.Visibility = Visibility.Visible;
                var timer = _dispatcher.CreateTimer();
                timer.Interval = TimeSpan.FromMilliseconds(1050);
                timer.IsRepeating = false;
                timer.Tick += (_, _) => copiedTag.Visibility = Visibility.Collapsed;
                timer.Start();
            };

            var menu = new MenuFlyout();
            var mPin = new MenuFlyoutItem { Text = entry.IsPinned ? "Unpin" : "Pin" };
            mPin.Click += (_, _) => _controller.ToggleClipboardPin(entry.Id);
            var mBeam = new MenuFlyoutItem { Text = "Beam to devices" };
            mBeam.Click += (_, _) => _controller.BeamClipboardEntry(entry.Id);
            var mRem = new MenuFlyoutItem { Text = "Delete" };
            mRem.Click += (_, _) => _controller.RemoveClipboardEntry(entry.Id);
            var mClear = new MenuFlyoutItem { Text = "Clear unpinned" };
            mClear.Click += (_, _) => _controller.ClearUnpinnedClipboard();

            menu.Items.Add(mPin);
            menu.Items.Add(mBeam);
            menu.Items.Add(mRem);
            menu.Items.Add(new MenuFlyoutSeparator());
            menu.Items.Add(mClear);
            btn.ContextFlyout = menu;
            return btn;
        }

        UIElement body;
        if (cols >= 3 && shown.Count > 2)
        {
            var grid = new Grid { ColumnSpacing = 8, RowSpacing = 4 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var numRows = (int)Math.Ceiling(shown.Count / 2.0);
            for (var r = 0; r < numRows; r++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (var i = 0; i < shown.Count; i++)
            {
                var btn = MakeClipBtn(shown[i]);
                Grid.SetColumn(btn, i % 2);
                Grid.SetRow(btn, i / 2);
                grid.Children.Add(btn);
            }
            body = grid;
        }
        else
        {
            var panel = new StackPanel { Spacing = compactRow ? 3 : 4 };
            foreach (var item in shown) panel.Children.Add(MakeClipBtn(item));
            body = panel;
        }

        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = body,
        };
        Grid.SetRow(scroll, 1);
        root.Children.Add(scroll);
        return root;
    }

    private static string? FormatMediaAppName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var s = raw.Trim();
        var bang = s.IndexOf('!');
        if (bang >= 0 && bang + 1 < s.Length)
        {
            var tail = s[(bang + 1)..];
            if (!string.Equals(tail, "App", StringComparison.OrdinalIgnoreCase)) s = tail;
            else s = s[..bang];
        }
        if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) s = s[..^4];
        var dot = s.LastIndexOf('.');
        if (dot >= 0 && dot + 1 < s.Length) s = s[(dot + 1)..];
        var under = s.IndexOf('_');
        if (under > 0) s = s[..under];
        return string.IsNullOrWhiteSpace(s) ? null : s;
    }

    private static UIElement MakeMarqueeText(
        string text,
        double fontSize,
        Windows.UI.Text.FontWeight fontWeight,
        uint fgHex,
        bool reduceMotion)
    {
        if (reduceMotion)
        {
            var staticTb = new TextBlock
            {
                Text = text,
                Foreground = BrushFromHex(fgHex),
                FontSize = fontSize,
                FontWeight = fontWeight,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            ToolTipService.SetToolTip(staticTb, text);
            return staticTb;
        }

        var xform = new TranslateTransform();
        var tb = new TextBlock
        {
            Text = text,
            Foreground = BrushFromHex(fgHex),
            FontSize = fontSize,
            FontWeight = fontWeight,
            TextWrapping = TextWrapping.NoWrap,
            RenderTransform = xform,
        };

        var host = new Grid
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        var canvas = new Canvas { HorizontalAlignment = HorizontalAlignment.Left };
        canvas.Children.Add(tb);
        host.Children.Add(canvas);
        ToolTipService.SetToolTip(host, text);

        Storyboard? sb = null;
        void UpdateClipAndScroll()
        {
            var w = host.ActualWidth;
            tb.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var tw = tb.DesiredSize.Width;
            var th = Math.Max(tb.DesiredSize.Height, fontSize * 1.35);
            if (Math.Abs(host.Height - th) > 0.5) host.Height = th;
            canvas.Height = th;
            canvas.Width = Math.Max(w, tw);
            if (w > 1)
            {
                host.Clip = new RectangleGeometry { Rect = new Rect(0, 0, w, th) };
            }

            sb?.Stop();
            sb = null;
            xform.X = 0;

            var overflow = tw - w;
            if (w > 1 && overflow > 6.0)
            {
                var secs = Math.Max(2.0, overflow / 28.0);
                var anim = new DoubleAnimation
                {
                    From = 0,
                    To = -overflow,
                    Duration = new Duration(TimeSpan.FromSeconds(secs)),
                    BeginTime = TimeSpan.FromSeconds(1.2),
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever,
                };
                Storyboard.SetTarget(anim, tb);
                Storyboard.SetTargetProperty(anim, "(UIElement.RenderTransform).(TranslateTransform.X)");
                sb = new Storyboard();
                sb.Children.Add(anim);
                try { sb.Begin(); } catch { }
            }
        }

        host.Loaded += (_, _) => UpdateClipAndScroll();
        host.SizeChanged += (_, _) => UpdateClipAndScroll();
        host.Unloaded += (_, _) =>
        {
            sb?.Stop();
            sb = null;
        };
        return host;
    }

    private static UIElement BuildLabelTile(string title, string detail)
    {
        var p = new StackPanel { Spacing = 4 };
        p.Children.Add(MakeTileTitle(title.ToUpperInvariant()));
        p.Children.Add(new TextBlock { Text = detail, Foreground = BrushFromHex(DesignTokens.TextSecondary), FontSize = 12 });
        return p;
    }

    private static (Grid Root, RingGaugeRefs Refs) MakeRingGaugeWithRefs(
        float fraction,
        uint strokeHex,
        double diameter,
        double strokeWidth,
        string? text,
        double fontSize,
        string? centerGlyph = null)
    {
        var host = new Grid { Width = diameter, Height = diameter };
        host.Children.Add(new Ellipse
        {
            Width = diameter,
            Height = diameter,
            Stroke = BrushFromHex(DesignTokens.TextPrimary, DesignTokens.FillTrackAlpha),
            StrokeThickness = strokeWidth,
        });

        var fullRing = new Ellipse
        {
            Width = diameter,
            Height = diameter,
            Stroke = BrushFromHex(strokeHex),
            StrokeThickness = strokeWidth,
            Visibility = Visibility.Collapsed,
        };
        host.Children.Add(fullRing);

        var arcPath = new XamlPath
        {
            Width = diameter,
            Height = diameter,
            Stroke = BrushFromHex(strokeHex),
            StrokeThickness = strokeWidth,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Visibility = Visibility.Collapsed,
        };
        host.Children.Add(arcPath);

        TextBlock? labelTb = null;
        if (!string.IsNullOrEmpty(centerGlyph))
        {
            host.Children.Add(new FontIcon
            {
                Glyph = centerGlyph,
                FontSize = fontSize,
                Foreground = BrushFromHex(strokeHex),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            });
        }
        else if (text is not null)
        {
            labelTb = DesignTokens.ApplyTabular(new TextBlock
            {
                Text = text,
                FontFamily = DesignTokens.DisplayFont,
                FontSize = fontSize,
                FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                Foreground = BrushFromHex(DesignTokens.TextPrimary),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            });
            host.Children.Add(labelTb);
        }

        var refs = new RingGaugeRefs(arcPath, fullRing, labelTb, diameter, strokeWidth);
        refs.Update(fraction, strokeHex, text);
        return (host, refs);
    }

    private static PathGeometry BuildArcGeometry(double diameter, double strokeWidth, float fraction)
    {
        var c = diameter / 2.0;
        var r = Math.Max(2.0, (diameter - strokeWidth) / 2.0);
        const double startAngle = -Math.PI / 2.0;
        var endAngle = startAngle + (2.0 * Math.PI * Math.Clamp(fraction, 0.001f, 0.995f));
        var startPt = new Point(c + (r * Math.Cos(startAngle)), c + (r * Math.Sin(startAngle)));
        var endPt = new Point(c + (r * Math.Cos(endAngle)), c + (r * Math.Sin(endAngle)));

        var fig = new PathFigure { StartPoint = startPt, IsClosed = false, IsFilled = false };
        fig.Segments.Add(new ArcSegment
        {
            Point = endPt,
            Size = new Size(r, r),
            SweepDirection = SweepDirection.Clockwise,
            IsLargeArc = fraction > 0.5f,
        });
        var geom = new PathGeometry();
        geom.Figures.Add(fig);
        return geom;
    }

    private static (Button Button, FontIcon Icon, TextBlock? Label) MakeIconOrLabeledButton(
        string glyph,
        string? label,
        Action onClick,
        uint? tintHex = null,
        bool compact = false,
        bool stretch = false)
    {
        var fgHex = tintHex is not null ? DesignTokens.NotchBg : DesignTokens.TextPrimary;
        var icon = new FontIcon { Glyph = glyph, FontSize = compact ? 10 : 11, Foreground = BrushFromHex(fgHex) };
        TextBlock? textBlock = null;
        object content;
        if (!string.IsNullOrEmpty(label))
        {
            var sp = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 4,
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            sp.Children.Add(icon);
            textBlock = new TextBlock
            {
                Text = label,
                FontSize = compact ? 10 : 11,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = BrushFromHex(fgHex),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            sp.Children.Add(textBlock);
            content = sp;
        }
        else
        {
            content = icon;
        }

        var btn = new Button
        {
            Content = content,
            HorizontalAlignment = stretch ? HorizontalAlignment.Stretch : HorizontalAlignment.Left,
            Padding = string.IsNullOrEmpty(label)
                ? (compact ? new Thickness(6, 4, 6, 4) : new Thickness(8, 5, 8, 5))
                : (compact ? new Thickness(6, 4, 6, 4) : new Thickness(9, 5, 9, 5)),
            CornerRadius = new CornerRadius(8),
            Background = tintHex is uint h ? BrushFromHex(h) : BrushFromHex(DesignTokens.TextPrimary, DesignTokens.FillPillAlpha),
            BorderBrush = tintHex is not null ? null : BrushFromHex(DesignTokens.TextPrimary, DesignTokens.HairlineAlpha),
            BorderThickness = new Thickness(tintHex is not null ? 0 : 1),
        };
        btn.Click += (_, _) => onClick();
        return (btn, icon, textBlock);
    }

    private static string FormatTime(double seconds)
    {
        var ts = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return $"{(int)ts.TotalMinutes}:{ts.Seconds:D2}";
    }
}
