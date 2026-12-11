using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using RetroPlanner.Ai;
using RetroPlanner.Data;
using RetroPlanner.Data.Ai;
using RetroPlanner.Data.Forecasts;
using RetroPlanner.Data.Import;
using RetroPlanner.Tests.Data;

namespace RetroPlanner.Tests.Ai;

public sealed class AiTests : IDisposable
{
    private const string Key = "sk-test-SECRET-1234567890";
    private const string OrgName = "Confidential Widgets Ltd";
    private readonly TestDatabase _t = new();
    private readonly Org _org;

    public AiTests()
    {
        _org = _t.Orgs.Create(OrgName);
        _t.Import(_org, ImportKind.Sku, TestDatabase.Table(
            ["SKU", "Description", "UOM", "Lead time", "On hand"],
            ["A-100", "Snow shovel", "each", 15, 40],
            ["B-200", "Garden hose", "each", 7, 10]));
        var rows = new List<object?[]> { new object?[] { "Date", "SKU", "Qty" } };
        for (int m = 0; m < 24; m++)
        {
            var date = new DateOnly(2024, 12, 10).AddMonths(m).ToString("yyyy-MM-dd");
            rows.Add([date, "A-100", 20 + (m % 12 < 3 ? 30 : 0)]);
            rows.Add([date, "B-200", 15 + (m % 4)]);
        }

        _t.Import(_org, ImportKind.Sales, TestDatabase.Table([.. rows]));
        new ForecastService(_t.Db).Run(_org, 6, TestDatabase.Today);
        var notes = new NoteRepository(_t.Db);
        notes.Set(_org.Id, "A-100", NoteRepository.SkuLevel, "Supplier is in Buffalo, NY. Lead time 15 days.");
        notes.Set(_org.Id, "A-100", "2026-11", "Stock-out for 5 days");
        notes.Set(_org.Id, "A-100", "2026-12", "Delivery expected 10-Dec-2026");
    }

    private AiPayload Payload(params string[] skus) => AiPayload.Build(_t.Db, _org, skus, TestDatabase.Today);

    private static AiConnection Connection(FakeAiServer server, AiFormat format = AiFormat.OpenAiCompatible, string path = "/v1/chat/completions") =>
        new(1, "Test AI", format, server.Url(path), "test-model", AllowLocalHttp: true, TimeoutSeconds: 180);

    private static string Advice(params string[] skus) => new JsonObject
    {
        ["summary"] = "Winter risk for shovels.",
        ["items"] = new JsonArray(skus.Select(s => (JsonNode)new JsonObject
        {
            ["sku"] = s,
            ["advice"] = "Order early.",
            ["suggested_order"] = 30,
            ["extra_safety_stock"] = 10,
            ["reasons"] = new JsonArray("Delivery is due in a snowy month."),
            ["notes_used"] = new JsonArray("Delivery expected 10-Dec-2026"),
            ["assumptions"] = new JsonArray("General knowledge: December snow is common in Buffalo."),
        }).ToArray()),
    }.ToJsonString();

    private static string OpenAiReply(string content) => new JsonObject
    {
        ["model"] = "test-model-0612",
        ["choices"] = new JsonArray(new JsonObject
        {
            ["finish_reason"] = "stop",
            ["message"] = new JsonObject { ["role"] = "assistant", ["content"] = content },
        }),
    }.ToJsonString();

    private static string AnthropicReply(string text, string stop = "end_turn") => new JsonObject
    {
        ["model"] = "claude-test",
        ["stop_reason"] = stop,
        ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }),
    }.ToJsonString();

    // ------------------------------------------------------------------ payload

    [Fact]
    public void The_payload_carries_codes_descriptions_figures_and_notes_but_never_the_organisation_name()
    {
        var p = Payload("A-100");

        Assert.DoesNotContain(OrgName, p.Preview);
        Assert.Contains("\"sku\": \"A-100\"", p.User);
        Assert.Contains("Snow shovel", p.User);
        Assert.Contains("Supplier is in Buffalo, NY", p.User);
        Assert.Contains("Stock-out for 5 days", p.User);
        Assert.Contains("Delivery expected 10-Dec-2026", p.User);
        Assert.Contains("\"safety_stock\"", p.User);
        Assert.Contains("\"recent_sales\"", p.User);
        Assert.DoesNotContain("B-200", p.User);

        // The month note after the last sales month goes under other_month_notes.
        var items = JsonNode.Parse(p.User[p.User.IndexOf('[')..])!.AsArray();
        var item = items[0]!;
        Assert.Equal(12, item["recent_sales"]!.AsArray().Count);
        Assert.Equal("2026-12", item["other_month_notes"]![0]!["month"]!.GetValue<string>());
        Assert.Contains("General knowledge:", p.System);
    }

    [Fact]
    public void The_plan_is_sent_and_exported_in_whole_units_and_forecasts_as_one_decimal_averages()
    {
        string user = Payload("A-100").User;
        var item = JsonNode.Parse(user[user.IndexOf('[')..])!.AsArray()[0]!;
        var plan = item["plan"]!;
        foreach (string key in new[] { "safety_stock", "reorder_point", "order_up_to_level", "suggested_order_now", "days_of_cover" })
        {
            if (plan[key] is { } n)
            {
                double v = n.GetValue<double>();
                Assert.True(v == Math.Floor(v), $"{key} should be whole but was {v}");
            }
        }

        foreach (var m in item["forecast"]!["months"]!.AsArray())
        {
            double f = m!["forecast"]!.GetValue<double>();
            Assert.Equal(Math.Round(f, 1), f);
        }

        var rows = new RetroPlanner.Data.Export.ExportBuilder(_t.Db).Build(_org)
            .Single(s => s.Name == RetroPlanner.Data.Export.ExportBuilder.ReorderSheet).Rows;
        Assert.NotEmpty(rows);
        foreach (var row in rows)
        {
            foreach (string col in new[] { "Safety stock", "Lead-time demand", "Reorder point", "Order-up-to level", "Days of cover", "Suggested order" })
            {
                if (row[col] is double v)
                {
                    Assert.True(v == Math.Floor(v), $"{col} should be whole but was {v}");
                }
            }
        }

        Assert.True(rows[0].ContainsKey("Order before rounding (working figure)"));
    }

    [Fact]
    public void The_organisation_note_is_sent_once_before_the_items_and_left_out_when_blank()
    {
        Assert.DoesNotContain("Organisation note", Payload("A-100").User);

        _t.Orgs.SetNote(_org.Id, "Warehouse in Chicago, IL. We ship to stores across the US north-east.");
        var payload = Payload("A-100", "B-200");

        Assert.StartsWith("Organisation note (written by the planner; applies to every item):\nWarehouse in Chicago, IL.", payload.User);
        Assert.Equal(1, payload.User.Split("Warehouse in Chicago").Length - 1);
        Assert.Contains("organisation note", payload.System);
        Assert.DoesNotContain(OrgName, payload.Preview);

        var notes = new RetroPlanner.Data.Export.ExportBuilder(_t.Db).Build(_org)
            .Single(s => s.Name == RetroPlanner.Data.Export.ExportBuilder.NotesSheet).Rows;
        Assert.Equal("Organisation note", notes[0]["Month"]);
        Assert.Null(notes[0]["SKU"]);
        Assert.StartsWith("Warehouse in Chicago", (string)notes[0]["Note"]!);
        Assert.Equal("A-100", notes[1]["SKU"]);
    }

    [Fact]
    public void More_than_the_cap_or_no_forecast_is_refused()
    {
        var many = Enumerable.Range(0, AiPayload.MaxSkus + 1).Select(i => $"X{i}").ToArray();
        Assert.Contains("at most", Assert.Throws<RetroPlannerException>(() => Payload(many)).Message);
        Assert.Contains("no forecast", Assert.Throws<RetroPlannerException>(() => Payload("NOPE")).Message);
    }

    // ------------------------------------------------------------------ parser

    [Fact]
    public void A_fenced_reply_is_read_and_unknown_or_negative_entries_are_set_aside()
    {
        string reply = "Here you go:\n```json\n" + """
            {"summary":"ok","items":[
              {"sku":"a-100","advice":"Order more.\nSoon.","suggested_order":"25.5","extra_safety_stock":-4,"reasons":"Snow","notes_used":[],"assumptions":[]},
              {"sku":"ZZZ","advice":"?"}
            ]}
            """ + "\n```";
        var answer = AiAnswerParser.TryParse(reply, ["A-100", "B-200"], out string? failure);

        Assert.Null(failure);
        var a = Assert.Single(answer!.Skus);
        Assert.Equal("A-100", a.SkuCode);
        Assert.Equal("Order more. Soon.", a.Advice);
        Assert.Equal(26, a.SuggestedOrder); // nobody buys half a unit: rounded up (ADR 002)
        Assert.Null(a.ExtraSafetyStock);
        Assert.Equal(["Snow"], a.Reasons);
        Assert.Contains(answer.Problems, p => p.Contains("ZZZ"));
        Assert.Contains(answer.Problems, p => p.Contains("negative"));
        Assert.Contains(answer.Problems, p => p.Contains("no advice for B-200"));
    }

    [Theory]
    [InlineData("I cannot help with that.")]
    [InlineData("{\"summary\":\"x\"}")]
    [InlineData("{\"items\":[{\"sku\":\"OTHER\"}]}")]
    public void A_reply_with_no_usable_advice_is_not_read(string reply) =>
        Assert.Null(AiAnswerParser.TryParse(reply, ["A-100"], out _));

    // ------------------------------------------------------------------ client

    [Fact]
    public async Task OpenAi_compatible_request_sends_bearer_key_system_and_user_messages_and_reports_each_stage()
    {
        using var server = new FakeAiServer(new FakeReply(200, OpenAiReply(Advice("A-100"))));
        var stages = new List<AiStage>();
        var result = await new AiClient().AskAsync(Connection(server), Key, Payload("A-100"), new SyncProgress<AiStage>(stages.Add), default);

        var req = Assert.Single(server.Received);
        Assert.Equal("POST", req.Method);
        Assert.Equal($"Bearer {Key}", req.Headers["Authorization"]);
        var body = JsonNode.Parse(req.Body)!;
        Assert.Equal("test-model", body["model"]!.GetValue<string>());
        Assert.Equal("system", body["messages"]![0]!["role"]!.GetValue<string>());
        Assert.Contains("A-100", body["messages"]![1]!["content"]!.GetValue<string>());
        Assert.Null(body["temperature"]);

        Assert.Equal([AiStage.Sending, AiStage.Connected, AiStage.Awaiting, AiStage.Processing], stages);
        Assert.Equal("test-model-0612", result.Model);
        Assert.Equal(30, result.Answer.Skus[0].SuggestedOrder);
        Assert.False(result.Repaired);
    }

    [Fact]
    public async Task Anthropic_request_sends_its_headers_max_tokens_and_no_sampling_settings()
    {
        using var server = new FakeAiServer(new FakeReply(200, AnthropicReply(Advice("A-100", "B-200"))));
        var result = await new AiClient().AskAsync(Connection(server, AiFormat.AnthropicMessages, "/v1/messages"), Key, Payload("A-100", "B-200"), null, default);

        var req = Assert.Single(server.Received);
        Assert.Equal(Key, req.Headers["x-api-key"]);
        Assert.Equal(AiClient.AnthropicVersion, req.Headers["anthropic-version"]);
        Assert.False(req.Headers.ContainsKey("Authorization"));
        var body = JsonNode.Parse(req.Body)!;
        Assert.Equal(16000, body["max_tokens"]!.GetValue<int>());
        Assert.Contains("supply-chain planning assistant", body["system"]!.GetValue<string>());
        Assert.Equal("user", body["messages"]![0]!["role"]!.GetValue<string>());
        Assert.Null(body["temperature"]);
        Assert.Equal(2, result.Answer.Skus.Count);
    }

    [Fact]
    public async Task An_anthropic_connection_can_send_its_own_api_version()
    {
        using var server = new FakeAiServer(new FakeReply(200, AnthropicReply(Advice("A-100"))));
        var connection = Connection(server, AiFormat.AnthropicMessages, "/v1/messages") with { ApiVersion = " 2023-06-01 " };
        await new AiClient().AskAsync(connection, Key, Payload("A-100"), null, default);

        Assert.Equal("2023-06-01", Assert.Single(server.Received).Headers["anthropic-version"]);
        Assert.Equal(AiConnection.DefaultAnthropicVersion, (connection with { ApiVersion = "" }).EffectiveApiVersion);
    }

    [Theory]
    [InlineData(AiFormat.AnthropicMessages, "2026-10-21", null)]
    [InlineData(AiFormat.AnthropicMessages, "", null)]
    [InlineData(AiFormat.AnthropicMessages, "latest", "must be a date")]
    [InlineData(AiFormat.AnthropicMessages, "2026-13-01", "must be a date")]
    [InlineData(AiFormat.AnthropicMessages, "2026-10-21\r\nX-Evil: 1", "must be a date")]
    [InlineData(AiFormat.OpenAiCompatible, "2024-10-21", "only for the Anthropic")]
    public void The_api_version_must_be_a_date_and_only_for_anthropic(AiFormat format, string version, string? expected)
    {
        var conn = new AiConnection(0, "AI", format, "https://example.com/v1/messages", "m", false, 180, version);
        var problems = conn.Problems().ToList();
        if (expected is null)
        {
            Assert.Empty(problems);
        }
        else
        {
            Assert.Contains(problems, p => p.Contains(expected));
        }
    }

    [Fact]
    public void A_version_4_database_keeps_its_connections_and_gets_a_blank_api_version()
    {
        string path = Path.Combine(_t.Folder, "v4.db");
        using (var c = new SqliteConnection($"Data Source={path}"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = Schema.V1 + Schema.V2 + Schema.V3 + Schema.V4 + "PRAGMA user_version = 4;" +
                "INSERT INTO ai_connection (name, format, endpoint, model, created_at) " +
                "VALUES ('Old', 'anthropic', 'https://api.anthropic.com/v1/messages', 'm', '2026-12-01T00:00:00Z');";
            cmd.ExecuteNonQuery();
        }

        SqliteConnection.ClearAllPools();
        var store = new AiStore(Database.Open(path));
        var old = Assert.Single(store.Connections());
        Assert.Equal(string.Empty, old.ApiVersion);
        Assert.Equal("2023-06-01", store.Save(old with { ApiVersion = "2023-06-01" }).ApiVersion);
        Assert.Equal("2023-06-01", Assert.Single(store.Connections()).ApiVersion);
    }

    [Fact]
    public async Task A_rejected_key_is_named_and_the_key_is_removed_from_the_message()
    {
        using var server = new FakeAiServer(new FakeReply(401, "{\"error\":{\"message\":\"Incorrect API key provided: " + Key + "\"}}"));
        var ex = await Assert.ThrowsAsync<AiException>(() => new AiClient().AskAsync(Connection(server), Key, Payload("A-100"), null, default));

        Assert.Equal(AiErrorKind.BadKey, ex.Kind);
        Assert.DoesNotContain(Key, ex.Message);
        Assert.Contains("[key removed]", ex.Message);
    }

    [Fact]
    public async Task A_rate_limit_is_retried_within_the_time_limit()
    {
        using var server = new FakeAiServer(
            new FakeReply(429, """{"error":{"message":"slow down"}}""", RetryAfter: "0"),
            new FakeReply(200, OpenAiReply(Advice("A-100"))));
        var client = new AiClient { LimitForTests = TimeSpan.FromSeconds(20) };
        var result = await client.AskAsync(Connection(server), Key, Payload("A-100"), null, default);

        Assert.Equal(2, server.Received.Count);
        Assert.Single(result.Answer.Skus);
    }

    [Fact]
    public async Task An_unreadable_reply_is_repaired_once_by_asking_again()
    {
        using var server = new FakeAiServer(
            new FakeReply(200, OpenAiReply("Sure! The shovel looks fine.")),
            new FakeReply(200, OpenAiReply(Advice("A-100"))));
        var result = await new AiClient().AskAsync(Connection(server), Key, Payload("A-100"), null, default);

        Assert.True(result.Repaired);
        var second = JsonNode.Parse(server.Received[1].Body)!["messages"]!.AsArray();
        Assert.Equal("assistant", second[2]!["role"]!.GetValue<string>());
        Assert.Contains("could not be read", second[3]!["content"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_reply_that_trickles_in_is_stopped_by_the_time_limit()
    {
        using var server = new FakeAiServer(new FakeReply(200, OpenAiReply(Advice("A-100")), TrickleDelay: TimeSpan.FromMilliseconds(50)));
        var client = new AiClient { LimitForTests = TimeSpan.FromSeconds(2) };
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var ex = await Assert.ThrowsAsync<AiException>(() => client.AskAsync(Connection(server), Key, Payload("A-100"), null, default));

        Assert.Equal(AiErrorKind.TimedOut, ex.Kind);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), $"Took {clock.Elapsed.TotalSeconds:0.0} s");
    }

    [Fact]
    public async Task A_refusal_is_named()
    {
        using var server = new FakeAiServer(new FakeReply(200, AnthropicReply("", "refusal")));
        var ex = await Assert.ThrowsAsync<AiException>(() =>
            new AiClient().AskAsync(Connection(server, AiFormat.AnthropicMessages, "/v1/messages"), Key, Payload("A-100"), null, default));
        Assert.Equal(AiErrorKind.Refused, ex.Kind);
    }

    [Fact]
    public async Task Cancelling_stops_the_request()
    {
        using var server = new FakeAiServer(new FakeReply(200, OpenAiReply(Advice("A-100")), TrickleDelay: TimeSpan.FromMilliseconds(50)));
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        var ex = await Assert.ThrowsAsync<AiException>(() => new AiClient().AskAsync(Connection(server), Key, Payload("A-100"), null, cancel.Token));
        Assert.Equal(AiErrorKind.Cancelled, ex.Kind);
    }

    [Fact]
    public async Task Nothing_listening_on_this_computer_is_named()
    {
        var conn = new AiConnection(1, "Local", AiFormat.OpenAiCompatible, "http://127.0.0.1:9/v1/chat/completions", "llama", true, 180);
        var ex = await Assert.ThrowsAsync<AiException>(() => new AiClient().AskAsync(conn, null, Payload("A-100"), null, default));
        Assert.Equal(AiErrorKind.CannotConnect, ex.Kind);
    }

    [Fact]
    public void Azure_endpoints_use_the_api_key_header()
    {
        var conn = new AiConnection(1, "Azure", AiFormat.OpenAiCompatible,
            "https://myres.openai.azure.com/openai/deployments/gpt/chat/completions?api-version=2024-10-21", "gpt", false, 180);
        using var request = AiClient.BuildRequest(conn, Key, "s", [("user", "u")]);
        Assert.Equal(Key, request.Headers.GetValues("api-key").Single());
        Assert.Null(request.Headers.Authorization);
    }

    [Theory]
    [InlineData("http://api.example.com/v1/chat/completions", true, "must use https")]
    [InlineData("http://localhost:11434/v1/chat/completions", false, "Tick")]
    [InlineData("not a url", false, "full web address")]
    public void Unsafe_or_wrong_endpoints_are_refused(string endpoint, bool allowHttp, string expected)
    {
        var conn = new AiConnection(0, "X", AiFormat.OpenAiCompatible, endpoint, "m", allowHttp, 180);
        Assert.Contains(conn.Problems(), p => p.Contains(expected));
    }

    // ------------------------------------------------------------------ store

    [Fact]
    public void Connections_and_insights_are_stored_and_the_latest_advice_per_sku_is_found()
    {
        var store = new AiStore(_t.Db);
        var saved = store.Save(new AiConnection(0, " Work AI ", AiFormat.AnthropicMessages, "https://api.anthropic.com/v1/messages", "claude-opus-5-5", false, 240));
        Assert.Equal("Work AI", Assert.Single(store.Connections()).Name);
        Assert.Contains("already", Assert.Throws<RetroPlannerException>(() => store.Save(saved with { Id = 0, Name = "work ai" })).Message);

        var answer = AiAnswerParser.TryParse(Advice("A-100"), ["A-100"], out _)!;
        long first = store.SaveInsight(new AiInsight(0, _org.Id, null, "Work AI", "m1", DateTime.UtcNow, 3.2, "payload", "reply", answer.Summary, answer.Skus));
        long second = store.SaveInsight(new AiInsight(0, _org.Id, null, "Work AI", "m2", DateTime.UtcNow, 1.0, "payload", "reply", "later",
            [answer.Skus[0] with { Advice = "Newer advice", SuggestedOrder = null }]));

        Assert.Equal([second, first], store.Insights(_org.Id).Select(i => i.Id));
        var loaded = store.GetInsight(first);
        Assert.Equal(["General knowledge: December snow is common in Buffalo."], loaded.Skus[0].Assumptions);
        var latest = store.LatestBySku(_org.Id)["A-100"];
        Assert.Equal("Newer advice", latest.Insight.Advice);
        Assert.Null(latest.Insight.SuggestedOrder);
    }

    [Fact]
    public void Keys_live_in_the_key_store_not_the_database()
    {
        var keys = new MemoryKeyStore();
        var saved = new AiStore(_t.Db).Save(new AiConnection(0, "Work AI", AiFormat.OpenAiCompatible, "https://api.openai.com/v1/chat/completions", "m", false, 180));
        keys.Set(saved.Id, Key);
        Assert.Equal(Key, keys.Get(saved.Id));

        foreach (string file in Directory.GetFiles(Path.GetDirectoryName(_t.Db.Path)!))
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, System.Text.Encoding.Latin1);
            Assert.DoesNotContain(Key, reader.ReadToEnd());
        }

        keys.Delete(saved.Id);
        Assert.Null(keys.Get(saved.Id));
    }

    public void Dispose() => _t.Dispose();

    /// <summary>Reports on the calling thread, so the order of stages is exact.</summary>
    private sealed class SyncProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
