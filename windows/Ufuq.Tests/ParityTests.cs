using System.Text;
using System.Text.Json;
using Ufuq.Core.Agents;
using Ufuq.Core.Clipboard;
using Ufuq.Core.GitHub;
using Ufuq.Core.HUD;
using Ufuq.Core.Meetings;
using Ufuq.Core.Notch;
using Ufuq.Core.Prayer;
using Ufuq.Core.Settings;
using Ufuq.Core.Sync;
using Ufuq.Core.Tray;
using Ufuq.Core.Update;
using Ufuq.Core.Usage;
using Xunit;

namespace Ufuq.Tests;

public sealed class SyncParityTests
{
    private static readonly byte[] GoldenKey = Convert.FromHexString("000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f");
    private static readonly byte[] GoldenNonce = Convert.FromHexString("a0a1a2a3a4a5a6a7a8a9aaab");
    private static readonly byte[] GoldenSealed = Convert.FromHexString("a0a1a2a3a4a5a6a7a8a9aaab937e095c65b87bd10145ecbd680daefe11c22a67f7c5886e3a61175eaec0816c3e087a453091");

    [Fact]
    public void SealMatchesSwiftAndAndroidGoldenVector()
    {
        var plain = Encoding.UTF8.GetBytes("ufuq sync known answer");
        var sealedBox = SyncSealer.Seal(GoldenKey, plain, GoldenNonce);
        Assert.Equal(GoldenSealed, sealedBox);

        var opened = SyncSealer.Open(GoldenKey, GoldenSealed);
        Assert.Equal(plain, opened);

        var tampered = (byte[])GoldenSealed.Clone();
        tampered[^1] ^= 0xFF;
        Assert.Null(SyncSealer.Open(GoldenKey, tampered));

        var wrongKey = new byte[32];
        Assert.Null(SyncSealer.Open(wrongKey, GoldenSealed));
    }

    [Fact]
    public void PairingPayloadRoundTripsLinkAndJson()
    {
        var rawJson = """{"deviceId":"6f1d2c3a-0b4e-4f5a-9c7d-1a2b3c4d5e6f","host":"Mac-mini.local","key":"AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8","name":"Mac mini","port":49152,"v":1}""";
        Assert.True(PairingPayload.TryParse(rawJson, out var parsed));
        Assert.NotNull(parsed);
        Assert.Equal(rawJson, parsed!.ToJson());

        var link = parsed.ToLink();
        Assert.StartsWith("ufuq://pair#", link);
        Assert.True(PairingPayload.TryParse(link, out var fromLink));
        Assert.Equal(parsed, fromLink);

        Assert.False(PairingPayload.TryParse("""{"deviceId":"x","host":"h","key":"bad","port":1,"v":2}""", out _));
    }

    [Fact]
    public void HttpRequestParserEnforcesLimitsAndMethods()
    {
        var okHead = Encoding.ASCII.GetBytes("GET /v1/events?since=4 HTTP/1.1\r\nHost: localhost\r\nX-Ufuq-Auth: abc");
        var (req, err) = HttpRequestParser.ParseHead(okHead, out var cl);
        Assert.Equal(0, err);
        Assert.Equal(0, cl);
        Assert.Equal("/v1/events", req!.Path);
        Assert.Equal("4", req.Query["since"]);

        var putHead = Encoding.ASCII.GetBytes("PUT /v1/beam HTTP/1.1\r\nHost: localhost");
        Assert.Equal(405, HttpRequestParser.ParseHead(putHead, out _).ErrorStatus);

        var teHead = Encoding.ASCII.GetBytes("POST /v1/beam HTTP/1.1\r\nTransfer-Encoding: chunked");
        Assert.Equal(413, HttpRequestParser.ParseHead(teHead, out _).ErrorStatus);

        var bigHead = new byte[SyncProtocol.MaxRequestHeadBytes + 10];
        Assert.Equal(431, HttpRequestParser.ParseHead(bigHead, out _).ErrorStatus);
    }

    [Fact]
    public async Task SyncRouterAuthenticatesAndHandlesRoutes()
    {
        var now = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
        var log = new SyncEventLog();
        var beamStore = new SyncBeamStore();
        string? seenClient = null;
        string? lastCommand = null;

        var router = new SyncRouter(
            GoldenKey,
            log,
            beamStore,
            () => Task.FromResult(new SyncSnapshot
            {
                GeneratedAt = now,
                Readings = [],
                Agents = [],
            }),
            onCommand: cmd =>
            {
                lastCommand = cmd.Kind;
                return Task.FromResult(new SyncCommandAck { GeneratedAt = now, Ok = true, Message = "ok" });
            },
            onClientAuthenticated: c => seenClient = c,
            clock: () => now);

        // Missing auth -> 401
        var unauth = await router.HandleAsync(new SyncHttpRequest("GET", "/v1/snapshot", new Dictionary<string, string>(), new Dictionary<string, string>(), []));
        Assert.Equal(401, unauth.StatusCode);

        string MakeAuth(DateTimeOffset ts)
        {
            var tokenBytes = SyncSealer.Seal(GoldenKey, Encoding.UTF8.GetBytes($"ufuq-sync-auth:{ts.ToUnixTimeSeconds()}"));
            return SyncProtocol.Base64UrlEncode(tokenBytes);
        }

        var token = MakeAuth(now);
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["X-Ufuq-Auth"] = token,
            ["X-Ufuq-Client"] = "Pixel 9",
        };
        var ok = await router.HandleAsync(new SyncHttpRequest("GET", "/v1/snapshot", new Dictionary<string, string>(), headers, []));
        Assert.Equal(200, ok.StatusCode);
        Assert.Equal("Pixel 9", seenClient);

        var snapJson = Encoding.UTF8.GetString(SyncSealer.Open(GoldenKey, ok.Body)!);
        Assert.Contains("\"version\":1", snapJson);

        // Replay of same auth token -> 401
        var replay = await router.HandleAsync(new SyncHttpRequest("GET", "/v1/snapshot", new Dictionary<string, string>(), headers, []));
        Assert.Equal(401, replay.StatusCode);

        // Command endpoint
        var cmdHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["X-Ufuq-Auth"] = MakeAuth(now) };
        var sealedCmd = SyncSealer.Seal(GoldenKey, JsonSerializer.SerializeToUtf8Bytes(new SyncCommand { CreatedAt = now, Kind = "toggleMute" }, SyncProtocol.JsonOptions));
        var cmdResp = await router.HandleAsync(new SyncHttpRequest("POST", "/v1/command", new Dictionary<string, string>(), cmdHeaders, sealedCmd));
        Assert.Equal(200, cmdResp.StatusCode);
        Assert.Equal("toggleMute", lastCommand);
    }
}

public sealed class AgentAndGitHubTests
{
    [Fact]
    public void AgentStateMachineAndStoreTrackLifecycle()
    {
        var tmp = Path.Combine(Path.GetTempPath(), $"ufuq-agents-{Guid.NewGuid():N}");
        try
        {
            var store = new AgentStateStore(tmp);
            var t0 = DateTimeOffset.UtcNow;
            store.ProcessHookJson("""{"session_id":"s1","hook_event_name":"SessionStart","cwd":"C:\\dev\\ufuq"}""", t0);
            Assert.Empty(store.LoadActive(t0)); // Idle hidden

            store.ProcessHookJson("""{"session_id":"s1","hook_event_name":"UserPromptSubmit","session_title":"Fix MSI"}""", t0.AddSeconds(1));
            var active = store.LoadActive(t0.AddSeconds(2));
            Assert.Single(active);
            Assert.Equal(AgentSessionState.Running, active[0].State);
            Assert.Equal("Fix MSI", active[0].Title);

            store.ProcessHookJson("""{"session_id":"s1","hook_event_name":"PermissionRequest"}""", t0.AddSeconds(5));
            Assert.Equal(AgentSessionState.Waiting, store.LoadActive(t0.AddSeconds(6))[0].State);

            store.ProcessHookJson("""{"session_id":"s1","hook_event_name":"SessionEnd"}""", t0.AddSeconds(10));
            Assert.Empty(store.LoadActive(t0.AddSeconds(11)));
        }
        finally
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true);
        }
    }

    [Fact]
    public void GitHubBuildGroupingAndRemoteParsingWork()
    {
        Assert.Equal("hystericmoon/ufuq", GitHubBuildGrouping.ParseOwnerRepoFromRemote("git@github.com:hystericmoon/ufuq.git"));
        Assert.Equal("hystericmoon/ufuq", GitHubBuildGrouping.ParseOwnerRepoFromRemote("https://github.com/hystericmoon/ufuq.git"));

        var now = DateTimeOffset.UtcNow;
        var runs = new[]
        {
            new GitHubRun { Id = 1, Name = "Windows", HeadSha = "abc", HeadBranch = "main", Event = "push", Status = "completed", Conclusion = "failure", UpdatedAt = now, Actor = new("hosni") },
            new GitHubRun { Id = 2, Name = "Mac", HeadSha = "abc", HeadBranch = "main", Event = "push", Status = "completed", Conclusion = "success", UpdatedAt = now, Actor = new("hosni") },
            new GitHubRun { Id = 3, Name = "Cancelled", HeadSha = "def", HeadBranch = "feat", Event = "pull_request", Status = "completed", Conclusion = "cancelled", UpdatedAt = now },
        };
        var builds = GitHubBuildGrouping.Group("hystericmoon/ufuq", runs, "hosni", now);
        Assert.Single(builds);
        Assert.Equal(GitHubBuildState.Failed, builds[0].State);
        Assert.True(builds[0].IsMine);
    }
}

public sealed class MeetingsTrayHudBentoTests
{
    [Fact]
    public void IcsParserExtractsMeetingAndJoinUrl()
    {
        var now = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
        var ics = """
            BEGIN:VCALENDAR
            BEGIN:VEVENT
            UID:m-1
            SUMMARY:Design Review
            DTSTART:20261201T100300Z
            DTEND:20261201T103000Z
            LOCATION:https://meet.google.com/abc-defg-hij
            END:VEVENT
            END:VCALENDAR
            """;
        var events = IcsCalendarParser.Parse(ics, now.AddHours(-1), now.AddHours(2));
        Assert.Single(events);
        Assert.Equal(MeetingProvider.GoogleMeet, events[0].Provider);
        Assert.True(events[0].CanJoin(now));
    }

    [Fact]
    public void HudTrackerSuppressesBaselineAndEmitsOnDelta()
    {
        var tracker = new HudStateTracker();
        var t = DateTimeOffset.UtcNow;
        Assert.Null(tracker.Process(new HudSample(HudKind.Volume, 0.50, false, t)));
        Assert.Null(tracker.Process(new HudSample(HudKind.Volume, 0.501, false, t.AddMilliseconds(100))));
        var reading = tracker.Process(new HudSample(HudKind.Volume, 0.62, false, t.AddMilliseconds(200)));
        Assert.NotNull(reading);
        Assert.Equal("62%", reading!.Label);

        var muted = tracker.Process(new HudSample(HudKind.Volume, 0.62, true, t.AddMilliseconds(300)));
        Assert.Equal("Muted", muted!.Label);
    }

    [Fact]
    public void ShakeDetectorAndBentoEditOpsWork()
    {
        var shake = new ShakeDetector();
        var t = DateTimeOffset.UtcNow;
        Assert.False(shake.Update(100, t));
        Assert.False(shake.Update(140, t.AddMilliseconds(50)));
        Assert.False(shake.Update(100, t.AddMilliseconds(100))); // rev 1
        Assert.False(shake.Update(140, t.AddMilliseconds(150))); // rev 2
        Assert.True(shake.Update(100, t.AddMilliseconds(200)));  // rev 3

        var prefs = new BentoWidgetPreferences();
        var cycled = prefs.CycleSpan(BentoWidgetId.Timer);
        Assert.Equal(new BentoWidgetSpan(2, 1), cycled.SpanOf(BentoWidgetId.Timer));

        var hidden = cycled.ToggleHidden(BentoWidgetId.Timer);
        Assert.Contains(BentoWidgetId.Timer, hidden.Hidden);
        Assert.Empty(hidden.ShowAll().Hidden);
    }

    [Fact]
    public void BentoDefaultsIncludeAllElevenWidgetsAndNormalizeLegacyOrders()
    {
        Assert.Equal(11, BentoWidgetIdExtensions.DefaultOrder.Count);
        Assert.Contains(BentoWidgetId.Meetings, BentoWidgetIdExtensions.DefaultOrder);
        Assert.Contains(BentoWidgetId.Transcribe, BentoWidgetIdExtensions.DefaultOrder);

        // Simulate legacy v0.9.x saved order that lacked Meetings & Transcribe
        var legacy = new BentoWidgetPreferences
        {
            Order =
            [
                BentoWidgetId.Prayer,
                BentoWidgetId.Ai,
                BentoWidgetId.Timer,
                BentoWidgetId.NowPlaying,
            ],
            Spans = new Dictionary<BentoWidgetId, BentoWidgetSpan>
            {
                [BentoWidgetId.Timer] = new(2, 1),
            },
        };

        var normalized = legacy.Normalize();
        Assert.Equal(11, normalized.Order.Count);
        Assert.Equal(BentoWidgetId.Timer, normalized.Order[2]);
        Assert.Contains(BentoWidgetId.Meetings, normalized.Order);
        Assert.Contains(BentoWidgetId.Transcribe, normalized.Order);
        Assert.Equal(new BentoWidgetSpan(2, 1), normalized.SpanOf(BentoWidgetId.Timer));

        var reordered = normalized.MoveInOrder(BentoWidgetId.Meetings, -1);
        var prevIdx = normalized.Order.IndexOf(BentoWidgetId.Meetings);
        Assert.Equal(prevIdx - 1, reordered.Order.IndexOf(BentoWidgetId.Meetings));
    }

    [Fact]
    public void BentoCornerDragAndMultiSizeScreenScalingWorkAcrossDisplaySizes()
    {
        // Corner drag snapping (1x1 -> 2x1 -> 3x2 -> clamped 4x2)
        var s1 = BentoLayout.SpanFromCornerDrag(BentoLayout.SmallWidth, BentoLayout.RowHeight, 10, 0);
        Assert.Equal(new BentoWidgetSpan(1, 1), s1);

        var s2 = BentoLayout.SpanFromCornerDrag(BentoLayout.SmallWidth, BentoLayout.RowHeight, BentoLayout.SmallWidth + BentoLayout.Gap, 0);
        Assert.Equal(new BentoWidgetSpan(2, 1), s2);

        var s32 = BentoLayout.SpanFromCornerDrag(
            BentoLayout.SmallWidth,
            BentoLayout.RowHeight,
            2 * (BentoLayout.SmallWidth + BentoLayout.Gap),
            BentoLayout.RowHeight + BentoLayout.Gap);
        Assert.Equal(new BentoWidgetSpan(3, 2), s32);

        var sMax = BentoLayout.SpanFromCornerDrag(BentoLayout.SmallWidth, BentoLayout.RowHeight, 2000, 2000);
        Assert.Equal(new BentoWidgetSpan(4, 2), sMax);

        // Multi-resolution & DPI DIP constraints (width & height adapt smoothly down to clamped bounds)
        var col853 = BentoLayout.EffectiveColumnWidth(6, 825, customizing: true);
        var row480 = BentoLayout.EffectiveRowHeight(NotchGeometry.CollapsedHeight, 440, customizing: true, trayRow: true);
        Assert.InRange(col853, BentoLayout.MinSmallWidth, BentoLayout.SmallWidth);
        Assert.InRange(row480, BentoLayout.MinRowHeight, BentoLayout.RowHeight);

        var col960 = BentoLayout.EffectiveColumnWidth(6, 932);
        var row540 = BentoLayout.EffectiveRowHeight(NotchGeometry.CollapsedHeight, 524);
        Assert.InRange(col960, BentoLayout.MinSmallWidth, BentoLayout.SmallWidth);
        Assert.Equal(BentoLayout.RowHeight, row540);

        var col1280 = BentoLayout.EffectiveColumnWidth(6, 1252);
        var row720 = BentoLayout.EffectiveRowHeight(NotchGeometry.CollapsedHeight, 704);
        Assert.Equal(BentoLayout.SmallWidth, col1280);
        Assert.Equal(BentoLayout.RowHeight, row720);

        var col1920 = BentoLayout.EffectiveColumnWidth(6, 1892);
        var row1080 = BentoLayout.EffectiveRowHeight(NotchGeometry.CollapsedHeight, 1064, customizing: true, trayRow: true);
        Assert.Equal(BentoLayout.SmallWidth, col1920);
        Assert.Equal(BentoLayout.RowHeight, row1080);
    }

    [Fact]
    public void ClipboardHistoryKeepsThirtyItemsAndPreservesPinnedEntries()
    {
        var history = new ClipboardHistory();
        var t0 = DateTimeOffset.UtcNow;

        Assert.False(history.Record("   \n ", t0));
        Assert.True(history.Record("keep-me\n  multiline", t0));
        var keepId = history.Items[0].Id;
        Assert.Equal("keep-me multiline", history.Items[0].Preview);
        Assert.True(history.TogglePin(keepId));

        for (var i = 0; i < 40; i++)
        {
            Assert.True(history.Record($"item-{i}", t0.AddSeconds(i + 1)));
        }

        Assert.Equal(30, history.Items.Count);
        Assert.Equal(keepId, history.Items[0].Id);
        Assert.True(history.Items[0].IsPinned);

        // Re-copying an existing item bumps timestamp without losing pin
        Assert.True(history.Record("keep-me\n  multiline", t0.AddMinutes(5)));
        Assert.True(history.Items[0].IsPinned);

        var cleared = history.ClearUnpinned();
        Assert.Equal(29, cleared);
        Assert.Single(history.Items);
        Assert.True(history.Remove(keepId));
        Assert.Empty(history.Items);
    }

    [Fact]
    public void PrayerPresetsTimeZonesAndSettingsClampingWork()
    {
        Assert.True(Cities.All.Count >= 18);
        foreach (var city in Cities.All)
        {
            Assert.NotNull(city.TimeZone);
        }
        Assert.NotNull(Cities.ByName("Istanbul"));
        Assert.NotNull(Cities.ByName("London"));
        Assert.NotNull(Cities.ByName("New York"));
        Assert.NotNull(Cities.ByName("Semarang"));

        var tmp = Path.Combine(Path.GetTempPath(), $"ufuq-prayer-{Guid.NewGuid():N}.json");
        try
        {
            var store = new SettingsStore(tmp);
            store.Save(new DesktopSettings
            {
                CityName = "Cairo",
                Method = CalcMethod.Custom,
                Asr = AsrMethod.Hanafi,
                CustomFajrAngle = 40.0,
                CustomIshaAngle = 2.0,
                PrayerPreAdhanMinutes = 999,
                PrayerOffsets = new PrayerOffsets(Fajr: 99, Isha: -99),
            });
            var loaded = store.Load();
            Assert.Equal("Cairo", loaded.CityName);
            Assert.Equal(CalcMethod.Custom, loaded.Method);
            Assert.Equal(AsrMethod.Hanafi, loaded.Asr);
            Assert.Equal(25.0, loaded.CustomFajrAngle);
            Assert.Equal(10.0, loaded.CustomIshaAngle);
            Assert.Equal(60, loaded.PrayerPreAdhanMinutes);
            Assert.Equal(30, loaded.PrayerOffsets.Fajr);
            Assert.Equal(-30, loaded.PrayerOffsets.Isha);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }

    [Fact]
    public void GitHubReleasesPicksSignedMsiAndRespectsPreReleaseFlag()
    {
        var json = """
            [
              {
                "tag_name": "v0.9.0-beta.1",
                "prerelease": true,
                "draft": false,
                "body": "beta",
                "assets": [
                  { "name": "Ufuq-0.9.0-beta.1.msi", "browser_download_url": "https://example/beta.msi", "size": 100 },
                  { "name": "Ufuq-0.9.0-beta.1.msi.sig", "browser_download_url": "https://example/beta.msi.sig", "size": 64 }
                ]
              },
              {
                "tag_name": "v0.8.5",
                "prerelease": false,
                "draft": false,
                "body": "stable",
                "assets": [
                  { "name": "Ufuq-0.8.5.msi", "browser_download_url": "https://example/085.msi", "size": 100, "digest": "sha256:abcd" },
                  { "name": "Ufuq-0.8.5.msi.sig", "browser_download_url": "https://example/085.msi.sig", "size": 64 }
                ]
              }
            ]
            """;
        var releases = GitHubReleases.ParseList(json)!;
        var stable = GitHubReleases.Pick(releases, "0.8.0", includePreReleases: false);
        Assert.NotNull(stable);
        Assert.Equal("v0.8.5", stable!.Release.TagName);
        Assert.Equal("abcd", stable.Installer.Sha256);

        var beta = GitHubReleases.Pick(releases, "0.8.0", includePreReleases: true);
        Assert.NotNull(beta);
        Assert.Equal("v0.9.0-beta.1", beta!.Release.TagName);

        Assert.Null(GitHubReleases.Pick(releases, "0.9.0", includePreReleases: true));
    }

    [Fact]
    public void PomodoroEngineCyclesThroughFocusShortAndLongBreaks()
    {
        var cfg = new PomodoroConfig(FocusMinutes: 25, ShortBreakMinutes: 5, LongBreakMinutes: 15, CyclesBeforeLong: 2);
        var engine = new PomodoroEngine();
        var t0 = new DateTimeOffset(2026, 12, 13, 10, 0, 0, TimeSpan.Zero);

        engine.StartFocus(cfg, t0);
        Assert.True(engine.Snapshot.Running);
        Assert.Equal(PomodoroMode.Pomodoro, engine.Snapshot.Mode);
        Assert.Equal(PomodoroPhase.Focus, engine.Snapshot.Phase);
        Assert.Equal("Focus #1", engine.Snapshot.PhaseLabel);

        // Mid-session tick does not complete
        Assert.Null(engine.Tick(cfg, t0.AddMinutes(10)));
        Assert.Equal("15:00", engine.Snapshot.Formatted);

        // Finish Focus #1 -> advances to ShortBreak
        var c1 = engine.Tick(cfg, t0.AddMinutes(25));
        Assert.NotNull(c1);
        Assert.Equal(PomodoroPhase.Focus, c1!.CompletedPhase);
        Assert.Equal(1, c1.CompletedCycles);
        Assert.Equal(PomodoroPhase.ShortBreak, c1.NextPhase);
        Assert.Equal(TimeSpan.FromMinutes(5), c1.NextDuration);
        Assert.False(engine.Snapshot.Running);

        // Skip ShortBreak -> Focus #2
        var s1 = engine.SkipPhase(cfg, t0.AddMinutes(26));
        Assert.Equal(PomodoroPhase.Focus, s1.NextPhase);
        Assert.Equal("Focus #2", engine.Snapshot.PhaseLabel);

        // Finish Focus #2 (2nd cycle == CyclesBeforeLong) -> LongBreak
        engine.Toggle(t0.AddMinutes(26));
        var c2 = engine.Tick(cfg, t0.AddMinutes(51));
        Assert.NotNull(c2);
        Assert.Equal(2, c2!.CompletedCycles);
        Assert.Equal(PomodoroPhase.LongBreak, c2.NextPhase);
        Assert.Equal(TimeSpan.FromMinutes(15), c2.NextDuration);

        // Countdown preset switches mode cleanly
        engine.SetCountdown(TimeSpan.FromMinutes(15));
        Assert.Equal(PomodoroMode.Countdown, engine.Snapshot.Mode);
        Assert.Equal("15:00", engine.Snapshot.Formatted);

        // Stop returns to idle Focus #1
        engine.Stop(cfg);
        Assert.Equal(PomodoroMode.Pomodoro, engine.Snapshot.Mode);
        Assert.Equal(0, engine.Snapshot.CompletedCycles);
        Assert.False(engine.Snapshot.Running);
    }

    [Fact]
    public void BrightnessHudCustomLocationAndActivitySourcesWork()
    {
        // Brightness HUD baseline + delta
        var tracker = new HudStateTracker();
        var t = DateTimeOffset.UtcNow;
        Assert.Null(tracker.Process(new HudSample(HudKind.Brightness, 0.40, false, t)));
        var bright = tracker.Process(new HudSample(HudKind.Brightness, 0.75, false, t.AddMilliseconds(200)));
        Assert.NotNull(bright);
        Assert.Equal("75%", bright!.Label);
        Assert.Equal("\uE706", bright.Symbol);

        // Custom prayer location + Pomodoro settings persistence & clamping
        var tmp = Path.Combine(Path.GetTempPath(), $"ufuq-custom-{Guid.NewGuid():N}.json");
        try
        {
            var store = new SettingsStore(tmp);
            store.Save(new DesktopSettings
            {
                UseCustomLocation = true,
                CustomLocationName = "Bandung Lab",
                CustomLatitude = -6.91,
                CustomLongitude = 107.61,
                CustomElevation = 760,
                CustomTimeZoneId = "Asia/Jakarta",
                PomodoroFocusMinutes = 120,
                PomodoroShortBreakMinutes = 0,
                BrightnessHudEnabled = true,
                DownloadsMonitorEnabled = false,
                BluetoothMonitorEnabled = true,
                FeedbackSoundsEnabled = true,
            });
            var loaded = store.Load();
            Assert.True(loaded.UseCustomLocation);
            Assert.Equal("Bandung Lab", loaded.Location.Name);
            Assert.Equal(-6.91, loaded.Location.Latitude, 2);
            Assert.Equal(90, loaded.PomodoroFocusMinutes);
            Assert.Equal(1, loaded.PomodoroShortBreakMinutes);
            Assert.False(loaded.DownloadsMonitorEnabled);
            Assert.True(loaded.FeedbackSoundsEnabled);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }

        // Downloads & AudioAccessory activities rotate cleanly in right wing
        var arbiter = new ActivityArbiter();
        var wings = arbiter.Layout(
        [
            new LiveActivity("p", "prayer", ActivitySource.Prayer, "Subuh 04:35", "Subuh"),
            new LiveActivity("dl", "downloads", ActivitySource.Downloads, "↓ setup.msi", "Downloading"),
            new LiveActivity("bt", "audio", ActivitySource.AudioAccessory, "AirPods 88%", "AirPods"),
        ], t);
        Assert.Equal("Subuh 04:35", wings.Left?.Text);
        Assert.NotNull(wings.RightWingShown);
    }

    [Fact]
    public void TrayFileFormatSimplePdfBuilderAndPinnedFoldersWork()
    {
        Assert.Equal("512 B", TrayFileFormat.FormatSize(512));
        Assert.Equal("2.0 KB", TrayFileFormat.FormatSize(2048));
        Assert.Equal("1.5 MB", TrayFileFormat.FormatSize((long)(1.5 * 1024 * 1024)));
        Assert.True(TrayFileFormat.IsImage("photo.HEIC"));
        Assert.True(TrayFileFormat.IsImage("shot.png"));
        Assert.True(TrayFileFormat.IsVideo("clip.mp4"));
        Assert.True(TrayFileFormat.IsAudio("memo.m4a"));
        Assert.True(TrayFileFormat.IsPdf("doc.PDF"));
        Assert.Equal("report-v2.pdf", TrayFileFormat.SanitizeFileName("  report-v2.pdf  "));
        Assert.Null(TrayFileFormat.SanitizeFileName("../evil.txt"));
        Assert.Null(TrayFileFormat.SanitizeFileName("bad/name.txt"));
        Assert.Null(TrayFileFormat.SanitizeFileName("   "));

        // Multi-page PDF 1.4 generation
        using var ms = new MemoryStream();
        var dummyJpeg = new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 };
        SimplePdfBuilder.CombineJpegsToPdf(
        [
            new PdfImagePage(dummyJpeg, 800, 600),
            new PdfImagePage(dummyJpeg, 1200, 1600),
        ], ms);
        var pdfText = Encoding.ASCII.GetString(ms.ToArray());
        Assert.StartsWith("%PDF-1.4\n", pdfText);
        Assert.Contains("/Count 2", pdfText);
        Assert.Contains("/Filter /DCTDecode", pdfText);
        Assert.Contains("xref\n", pdfText);
        Assert.EndsWith("%%EOF\n", pdfText);

        // Pinned folders round-trip in TrayStore
        var tmp = Path.Combine(Path.GetTempPath(), $"ufuq-tray-{Guid.NewGuid():N}.json");
        try
        {
            var store = new TrayStore(tmp);
            store.Save(new TrayDocument { PinnedFolders = [@"C:\Users\hosni\Downloads", @"C:\Projects"] });
            var loaded = store.Load();
            Assert.Equal(2, loaded.PinnedFolders.Count);
            Assert.Contains(@"C:\Projects", loaded.PinnedFolders);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }

    [Fact]
    public void AutoDndTrackerAndClaudeLiveLimitsWork()
    {
        var now = new DateTimeOffset(2026, 12, 13, 14, 0, 0, TimeSpan.Zero);
        var videoMeeting = new MeetingEvent("m1", "Standup", now.AddMinutes(-2), now.AddMinutes(28), "https://meet.google.com/abc-defg-hij", MeetingProvider.GoogleMeet);
        var plainMeeting = new MeetingEvent("m2", "Lunch", now.AddMinutes(-2), now.AddMinutes(28), null, null);

        var tracker = new AutoDndTracker();
        // Disabled -> no transition
        Assert.Equal(AutoDndTransitionKind.None, tracker.Update(enabled: false, videoMeeting).Kind);
        // Plain meeting with requireVideoLink -> ignored
        Assert.Equal(AutoDndTransitionKind.None, tracker.Update(enabled: true, plainMeeting, requireVideoLink: true).Kind);
        // Video meeting starts -> Enable
        var en = tracker.Update(enabled: true, videoMeeting);
        Assert.Equal(AutoDndTransitionKind.Enable, en.Kind);
        Assert.True(tracker.IsManagedActive);
        // Continuing same meeting -> None
        Assert.Equal(AutoDndTransitionKind.None, tracker.Update(enabled: true, videoMeeting).Kind);
        // Meeting ends -> Disable
        Assert.Equal(AutoDndTransitionKind.Disable, tracker.Update(enabled: true, null).Kind);
        Assert.False(tracker.IsManagedActive);
        // Still no meeting -> None
        Assert.Equal(AutoDndTransitionKind.None, tracker.Update(enabled: true, null).Kind);

        // Claude OAuth credentials extraction
        Assert.Equal("tok-abc", ClaudeLiveLimits.ExtractTokenFromCredentialsJson("""{"claudeAiOauth":{"accessToken":"tok-abc"}}"""));
        Assert.Equal("tok-2", ClaudeLiveLimits.ExtractTokenFromCredentialsJson("""{"accessToken":"tok-2"}"""));
        Assert.Equal("tok-3", ClaudeLiveLimits.ExtractTokenFromCredentialsJson("""{"oauth_token":"tok-3"}"""));
        Assert.Null(ClaudeLiveLimits.ExtractTokenFromCredentialsJson("{}"));

        // Claude OAuth usage JSON parsing
        var usageJson = """
            {
              "five_hour": { "utilization": 42.5, "resets_at": "2026-12-13T17:00:00Z" },
              "seven_day": { "utilization": 18.0, "resets_at": "2026-12-18T00:00:00Z" }
            }
            """;
        var samples = ClaudeLiveLimits.ParseUsageResponseJson(usageJson, now);
        Assert.Equal(2, samples.Count);
        Assert.Equal(0.425, samples[0].Fraction, 3);
        Assert.Equal("5-hour", samples[0].Window);
        Assert.False(samples[0].IsTokenCount);
        Assert.Equal(TimeSpan.FromHours(3), samples[0].ResetsIn);
        Assert.Equal(0.18, samples[1].Fraction, 3);
        Assert.Equal("Week", samples[1].Window);

        // Settings persistence for Phase 4 flags
        var tmp = Path.Combine(Path.GetTempPath(), $"ufuq-p4-{Guid.NewGuid():N}.json");
        try
        {
            var store = new SettingsStore(tmp);
            store.Save(new DesktopSettings
            {
                ShowOnAllDisplays = true,
                AutoDndEnabled = true,
                ClaudeLiveLimitsEnabled = true,
            });
            var loaded = store.Load();
            Assert.True(loaded.ShowOnAllDisplays);
            Assert.True(loaded.AutoDndEnabled);
            Assert.True(loaded.ClaudeLiveLimitsEnabled);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }
}
