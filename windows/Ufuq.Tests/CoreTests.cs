using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;
using Ufuq.Core.Notch;
using Ufuq.Core.Prayer;
using Ufuq.Core.Settings;
using Ufuq.Core.Sync;
using Ufuq.Core.Update;
using Ufuq.Core.Usage;
using Xunit;

namespace Ufuq.Tests;

public sealed class PrayerTests
{
    [Fact]
    public void KemenagPresetMatchesOfficialScheduleWithinOneMinute()
    {
        var calc = new PrayerCalculator();
        var baseDir = AppContext.BaseDirectory;
        var files = new[]
        {
            Path.Combine(baseDir, "Fixtures", "kemenag_reference.tsv"),
            Path.Combine(baseDir, "Fixtures", "kemenag_official.tsv"),
        };

        var worst = 0.0;
        var count = 0;
        foreach (var file in files)
        {
            foreach (var rawLine in File.ReadAllLines(file))
            {
                if (string.IsNullOrWhiteSpace(rawLine) || rawLine.StartsWith('#')) continue;
                var f = rawLine.Split('\t');
                var lat = double.Parse(f[1], CultureInfo.InvariantCulture);
                var lon = double.Parse(f[2], CultureInfo.InvariantCulture);
                var tzId = f[3];
                var zone = TimeZoneInfo.FindSystemTimeZoneById(tzId);
                var date = DateOnly.Parse(f[4], CultureInfo.InvariantCulture);
                var elevation = f.Length > 11 && int.TryParse(f[11], out var el) ? el : 0;

                var schedule = calc.Schedule(date, lat, lon, tzId, new CalculationSettings(), elevation);
                var ours = new[]
                {
                    schedule.Fajr, schedule.Sunrise, schedule.Dhuhr,
                    schedule.Asr, schedule.Maghrib, schedule.Isha,
                };

                for (var i = 0; i < 6; i++)
                {
                    var official = TimeOnly.Parse(f[5 + i], CultureInfo.InvariantCulture);
                    var local = TimeOnly.FromDateTime(TimeZoneInfo.ConvertTime(ours[i], zone).DateTime);
                    var diffMin = Math.Abs((local.ToTimeSpan() - official.ToTimeSpan()).TotalMinutes);
                    worst = Math.Max(worst, diffMin);
                    count++;
                }
            }
        }

        Assert.True(count > 0);
        Assert.True(worst <= 1.0, $"Max difference was {worst} minutes");
    }

    [Fact]
    public void FridayDhuhrDisplaysAsJumuah()
    {
        var calc = new PrayerCalculator();
        var friday = new DateOnly(2026, 11, 27); // Friday
        var s = calc.Schedule(friday, PrayerLocation.Jakarta.Latitude, PrayerLocation.Jakarta.Longitude, "Asia/Jakarta");
        var morning = s.Fajr.AddHours(1);
        var next = PrayerSnapshots.NextPrayer(morning, [s]);
        Assert.Equal(Prayer.Jumuah, next.Prayer);
        Assert.Equal("Jumat", next.DisplayName);
    }
}

public sealed class UsageParserTests
{
    private static byte[] MakeMetadataBlob(int f1, int f2, int f3, int f5)
    {
        static byte[] Varint(int v)
        {
            using var ms = new MemoryStream();
            var uv = (uint)v;
            while (true)
            {
                if ((uv & ~0x7Fu) == 0) { ms.WriteByte((byte)uv); return ms.ToArray(); }
                ms.WriteByte((byte)((uv & 0x7F) | 0x80));
                uv >>= 7;
            }
        }
        static byte[] FieldVarint(int f, int v) => [.. Varint((f << 3) | 0), .. Varint(v)];
        static byte[] FieldBytes(int f, byte[] p) => [.. Varint((f << 3) | 2), .. Varint(p.Length), .. p];
        var inner = new byte[] { }
            .Concat(FieldVarint(1, f1))
            .Concat(FieldVarint(2, f2))
            .Concat(FieldVarint(3, f3))
            .Concat(FieldVarint(5, f5))
            .ToArray();
        return FieldBytes(1, FieldBytes(4, inner));
    }

    [Fact]
    public void AntigravityDecodesProtobufAndWalSqlite()
    {
        var blob = MakeMetadataBlob(1500, 500, 200, 100);
        Assert.Equal(2300L, AntigravityParser.DecodeGenMetadataTokens(blob));
        Assert.Equal(0L, AntigravityParser.DecodeGenMetadataTokens([0xFF, 0xFF, 0x00]));

        var tmp = Path.Combine(Path.GetTempPath(), $"ufuq-ag-{Guid.NewGuid():N}");
        var convDir = Path.Combine(tmp, "conversations");
        Directory.CreateDirectory(convDir);
        try
        {
            using (var conn = new SqliteConnection($"Data Source={Path.Combine(tmp, "conversation_summaries.db")}"))
            {
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    PRAGMA journal_mode=WAL;
                    CREATE TABLE conversation_summaries (conversation_id TEXT, status TEXT, last_modified_time TEXT, killed INTEGER);
                    INSERT INTO conversation_summaries VALUES ('c1', 'CASCADE_RUN_STATUS_RUNNING', '2026-11-29 10:00:00.123456+00:00', 0);
                    INSERT INTO conversation_summaries VALUES ('c2', 'CASCADE_RUN_STATUS_IDLE', '2026-11-26 10:00:00+00:00', 0);
                    INSERT INTO conversation_summaries VALUES ('c3', 'CASCADE_RUN_STATUS_RUNNING', '2026-11-29 11:00:00+00:00', 1);
                    """;
                cmd.ExecuteNonQuery();
            }
            using (var conn = new SqliteConnection($"Data Source={Path.Combine(convDir, "c1.db")}"))
            {
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "CREATE TABLE gen_metadata (data BLOB); INSERT INTO gen_metadata VALUES ($blob);";
                cmd.Parameters.AddWithValue("$blob", blob);
                cmd.ExecuteNonQuery();
            }
            using (var conn = new SqliteConnection($"Data Source={Path.Combine(convDir, "c2.db")}"))
            {
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "CREATE TABLE gen_metadata (data BLOB); INSERT INTO gen_metadata VALUES ($blob);";
                cmd.Parameters.AddWithValue("$blob", MakeMetadataBlob(4000, 0, 0, 0));
                cmd.ExecuteNonQuery();
            }

            var now = DateTimeOffset.Parse("2026-11-29T12:00:00Z", CultureInfo.InvariantCulture);
            var report = AntigravityParser.Parse(tmp, now: now);
            Assert.NotNull(report);
            Assert.Equal(2300L, report.Tokens);
            Assert.Equal(6300L, report.WeeklyTokens);
            Assert.Equal(1, report.ActiveCount);
            Assert.Equal(1, report.RecentCount);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(tmp, recursive: true);
        }
    }

    [Fact]
    public void ClaudeAndCodexParsersDeduplicateAndExtractRateLimits()
    {
        var claudeBytes = Encoding.UTF8.GetBytes("""
            {"type":"assistant","timestamp":"2026-11-26T10:20:00Z","requestId":"r1","message":{"id":"m1","usage":{"input_tokens":1000,"output_tokens":200}}}
            {"type":"assistant","timestamp":"2026-11-26T10:21:00Z","requestId":"r1","message":{"id":"m1","usage":{"input_tokens":1000,"output_tokens":500}}}
            """);
        var report = ClaudeLogParser.ParseBytes([claudeBytes]);
        Assert.NotNull(report);
        Assert.Equal(1, report.DuplicatesDropped);
        var now = DateTimeOffset.Parse("2026-11-26T12:00:00Z", CultureInfo.InvariantCulture);
        Assert.Equal(1500L, report.CurrentBlock(now)?.Tokens.Total);

        var codexBytes = Encoding.UTF8.GetBytes("""
            {"timestamp":"2026-11-26T11:50:00Z","type":"event_msg","payload":{"type":"token_count","rate_limits":{"primary":{"used_percent":42.0,"window_minutes":300,"resets_in_seconds":900}}}}
            """);
        var codex = CodexParser.ParseBytes([codexBytes], now);
        Assert.NotNull(codex);
        Assert.Single(codex.Readings);
        Assert.Equal(0.42, codex.Readings[0].Snapshot.Fraction, 6);
    }
}

public sealed class NotchAndBentoTests
{
    [Fact]
    public void HoverOpensAndLeavesOnlyHoverOpened()
    {
        var m = new NotchStateMachine();
        m.MouseEntered(hoverEnabled: false);
        Assert.Equal(NotchStateKind.Collapsed, m.Kind);

        m.MouseEntered(hoverEnabled: true);
        Assert.Equal(NotchStateKind.Expanded, m.Kind);
        Assert.Equal(ExpandOrigin.Hover, m.Origin);

        m.MouseExited();
        Assert.Equal(NotchStateKind.Collapsed, m.Kind);

        m.Open(ExpandOrigin.Click);
        m.MouseExited();
        Assert.Equal(NotchStateKind.Expanded, m.Kind);
    }

    [Fact]
    public void BentoPlannerPacksPrimaryAndSmallWidgetsCleanly()
    {
        var plan = BentoGridPlanner.Pack([
            (BentoWidgetId.Prayer, new BentoWidgetSpan(2, 2)),
            (BentoWidgetId.Ai, new BentoWidgetSpan(2, 2)),
            (BentoWidgetId.Timer, new BentoWidgetSpan(1, 1)),
            (BentoWidgetId.NowPlaying, new BentoWidgetSpan(1, 1)),
            (BentoWidgetId.System, new BentoWidgetSpan(1, 1)),
        ]);
        Assert.Equal(6, plan.TotalColumns);
        Assert.Equal(0, plan.Placements[0].Col);
        Assert.Equal(2, plan.Placements[1].Col);
        Assert.Equal((4, 0), (plan.Placements[2].Col, plan.Placements[2].Row));
        Assert.Equal((4, 1), (plan.Placements[3].Col, plan.Placements[3].Row));
        Assert.Equal((5, 0), (plan.Placements[4].Col, plan.Placements[4].Row));
    }

    [Fact]
    public void SettingsRoundTripAndEd25519VerificationWork()
    {
        var tmp = Path.Combine(Path.GetTempPath(), $"ufuq-cfg-{Guid.NewGuid():N}.json");
        try
        {
            var store = new SettingsStore(tmp);
            var s = new DesktopSettings
            {
                CityName = "Bandung",
                HoverToOpen = false,
                GlassAmount = 0.8,
                Accent = UfuqAccent.Indigo,
                ShapeStyle = UfuqShapeStyle.Soft,
            };
            store.Save(s);
            var loaded = store.Load();
            Assert.Equal("Bandung", loaded.CityName);
            Assert.False(loaded.HoverToOpen);
            Assert.Equal(UfuqAccent.Indigo, loaded.Accent);
            Assert.Equal(UfuqShapeStyle.Soft, loaded.ShapeStyle);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }

        var gen = new Ed25519KeyPairGenerator();
        gen.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        var kp = gen.GenerateKeyPair();
        var priv = (Ed25519PrivateKeyParameters)kp.Private;
        var pub = (Ed25519PublicKeyParameters)kp.Public;
        var payload = "hello-ufuq"u8.ToArray();
        var signer = new Ed25519Signer();
        signer.Init(true, priv);
        signer.BlockUpdate(payload, 0, payload.Length);
        var sig = signer.GenerateSignature();
        var pubB64 = Convert.ToBase64String(pub.GetEncoded());
        Assert.True(Ed25519Verifier.VerifyRawPublicKey(pubB64, payload, sig));
        Assert.False(Ed25519Verifier.VerifyRawPublicKey(pubB64, "tampered"u8.ToArray(), sig));
        var sigB64Bytes = System.Text.Encoding.UTF8.GetBytes(Convert.ToBase64String(sig) + "\r\n");
        Assert.True(Ed25519Verifier.VerifyRawPublicKey(pubB64, payload, sigB64Bytes));
        Assert.False(Ed25519Verifier.VerifyRawPublicKey(pubB64, "tampered"u8.ToArray(), sigB64Bytes));
        Assert.False(Ed25519Verifier.VerifyRawPublicKey(pubB64, payload, "not-a-valid-sig"u8.ToArray()));
    }
}

public sealed class SyncPeerTests
{
    private sealed class MockTransport(Func<byte[], Task<SyncHttpResponse>> handler) : ISyncPeerTransport
    {
        public Task<SyncHttpResponse> SendAsync(string host, int port, byte[] requestBytes, int readTimeoutMs, CancellationToken ct = default) =>
            handler(requestBytes);
    }

    [Fact]
    public void PeerStoreRoundTripAndRemoveWork()
    {
        var tmp = Path.Combine(Path.GetTempPath(), $"ufuq-peers-{Guid.NewGuid():N}.json");
        try
        {
            var store = new SyncPeerStore(tmp);
            Assert.Empty(store.LoadPeers());
            var key = SyncProtocol.Base64UrlEncode(Enumerable.Range(0, 32).Select(i => (byte)i).ToArray());
            var p1 = new PairingPayload { DeviceId = "mac-1", Host = "mac.local", Port = 50001, Key = key, Name = "Mac mini" };
            var p2 = new PairingPayload { DeviceId = "win-2", Host = "pc2.local", Port = 50002, Key = key, Name = "Studio PC" };
            store.Upsert(p1);
            store.Upsert(p2);
            Assert.Equal(["mac-1", "win-2"], store.LoadPeers().Select(p => p.DeviceId).ToArray());
            store.Remove("mac-1");
            Assert.Single(store.LoadPeers());
            Assert.Equal("win-2", store.LoadPeers()[0].DeviceId);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }

    [Fact]
    public async Task PeerClientSnapshotAndMutualRegistrationRoundTrip()
    {
        var keyBytes = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();
        var keyB64 = SyncProtocol.Base64UrlEncode(keyBytes);
        var now = DateTimeOffset.UtcNow;
        PairingPayload? registered = null;

        var router = new SyncRouter(
            keyBytes,
            new SyncEventLog(),
            new SyncBeamStore(),
            () => Task.FromResult(new SyncSnapshot
            {
                GeneratedAt = now,
                Readings =
                [
                    new SyncUsageReading
                    {
                        AccountId = "claude-mac",
                        AccountName = "Claude Mac",
                        CapturedAt = now,
                        Fraction = 0.55,
                        IsEstimated = false,
                        Kind = "session5h",
                        Provider = "claude",
                    }
                ],
                Agents = [],
            }),
            clock: () => now,
            onPeerReceived: payload =>
            {
                registered = payload;
                return Task.FromResult(new SyncPeerAck
                {
                    Accepted = true,
                    DeviceId = "mac-1",
                    GeneratedAt = now,
                    Name = "Mac mini",
                });
            });

        var transport = new MockTransport(async wire =>
        {
            var sep = wire.AsSpan().IndexOf("\r\n\r\n"u8);
            Assert.True(sep > 0);
            var (req, err) = HttpRequestParser.ParseHead(wire.AsSpan(0, sep), out var contentLen);
            Assert.Equal(0, err);
            Assert.NotNull(req);
            var body = contentLen > 0 ? wire[(sep + 4)..(sep + 4 + contentLen)] : [];
            return await router.HandleAsync(req! with { Body = body });
        });

        var remote = new PairingPayload { DeviceId = "mac-1", Host = "mac.local", Port = 50001, Key = keyB64, Name = "Mac mini" };
        var mine = new PairingPayload { DeviceId = "win-1", Host = "192.168.1.99", Port = 50002, Key = keyB64, Name = "Windows PC" };
        var client = new SyncPeerClient(remote, clientName: "Windows PC", transport: transport, clock: () => now);

        var snap = await client.GetSnapshotAsync();
        Assert.True(snap.IsAvailable);
        Assert.Single(snap.Value!.Readings);
        Assert.Equal("Claude Mac", snap.Value.Readings[0].AccountName);

        var ack = await client.RegisterPeerAsync(mine);
        Assert.True(ack.IsAvailable);
        Assert.True(ack.Value!.Accepted);
        Assert.Equal("win-1", registered?.DeviceId);
    }
}
