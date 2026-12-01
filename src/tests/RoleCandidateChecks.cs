using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

internal static class RoleCandidateChecks
{
    private static async Task Main(string[] args)
    {
        var root = args.Single();
        var catalog = ModelCatalogFile.Load(root);
        var profile = catalog.Active;
        Assert(!profile.Settings.UsesIce(false) && profile.Settings.ContextTurns == 3, "fresh default is locked custom / three turns");
        var plain = new PrivateModelSettings { RolePrompt = "测试角色" };
        var legacyFolder = Path.Combine(root, "legacy");
        Directory.CreateDirectory(legacyFolder);
        plain.ApiKey = "test-only-key";
        ModelSettingsFile.Save(Path.Combine(legacyFolder, ModelCatalogFile.LegacyFileName), plain);
        var migrated = ModelCatalogFile.Load(legacyFolder).Active;
        Assert(!migrated.Settings.UsesIce(false) && migrated.Settings.RolePrompt == "测试角色", "legacy encrypted file migration");

        profile.Settings.RoleMode = "ice";
        profile.Settings.RolePrompt = "旧自定义保留";
        ModelCatalogFile.Save(root, catalog);
        Assert(Compose(profile, false).SystemText.Contains("旧自定义保留") && !Compose(profile, false).SystemText.Contains("冰上Ivy"), "ice cannot bypass gate with pre-existing selection");
        catalog = ModelCatalogFile.Load(root);
        profile = catalog.Active;
        Assert(profile.Settings.RoleMode == "custom" && profile.Settings.RolePrompt == "旧自定义保留", "locked selection migrates without losing custom data");
        Assert(!IceAccess.Unlock(root, "ivy-plus") && !IceAccess.Unlock(root, "i vy") && !IceAccess.IsUnlocked(root), "invalid invitations do not unlock");
        Assert(IceAccess.Unlock(root, "  iVy  ") && IceAccess.IsUnlocked(root) && IceAccess.Unlock(legacyFolder, " 冰上 "),
            "both exact invitation codes and mixed case work");
        profile.Settings.RoleMode = "ice";
        var ice = Compose(profile);
        Assert(ice.SystemText.Contains(RolePrompt.Get(profile.Settings, 0, true).Text) &&
            ice.SystemText.Contains(RolePrompt.IceCore(true)), "built-in skill and exact core reach system prompt");
        profile.Settings.RolePrompt = "";
        var docFile = Path.Combine(root, "虚构资料.md");
        var text = "虚构 SKILL\r\n两行内容\n";
        File.WriteAllText(docFile, text, new UTF8Encoding(true));
        RolePrompt.SetCustom(profile.Settings, 0, PrivateRoleDocument.ReadMarkdown(docFile));
        File.Move(docFile, Path.Combine(root, "已移动.md"));
        File.WriteAllBytes(docFile, new byte[] { 0xFF, 0xFE, 0xAB });
        try
        {
            RolePrompt.SetCustom(profile.Settings, 0, PrivateRoleDocument.ReadMarkdown(docFile));
            throw new InvalidOperationException("Invalid UTF-8 accepted");
        }
        catch (DecoderFallbackException) { }
        Assert(Compose(profile).SystemText.Contains(text), "failed import leaves prior text unchanged");
        Assert(Compose(profile).SystemText.IndexOf("冰上Ivy", StringComparison.Ordinal) < 0 &&
            RolePrompt.Get(profile.Settings, 1, true) == null && RolePrompt.Get(profile.Settings, 2, true) == null, "no ice fallback");
        ModelCatalogFile.Save(root, catalog);
        var stableId = profile.Id;
        catalog = ModelCatalogFile.Load(root);
        profile = catalog.Active;
        Assert(profile.Id == stableId && RolePrompt.Get(profile.Settings, 0, true).Text == text && IceAccess.IsUnlocked(root), "UTF-8 and unlock survive reopen");
        profile.Settings.RoleMode = "ice";
        Assert(Compose(profile).SystemText == ice.SystemText, "restore unmodified ice");
        profile.Settings.RoleMode = "custom";
        Assert(Compose(profile).SystemText.Contains(text), "switch back restores custom");

        var copy = profile.CopyAs("虚构副本", false);
        catalog.Put(copy);
        copy.Name = "虚构改名";
        copy.Settings.ApiKey = "test-only-key";
        catalog.Select(copy.Id);
        ModelCatalogFile.Save(root, catalog);
        catalog = ModelCatalogFile.Load(root);
        copy = catalog.Active;
        profile = catalog.Default;
        Assert(copy.Id != profile.Id && RolePrompt.Get(copy.Settings, 0, true).Text == text &&
            RolePrompt.ScopeFor(copy, true) != RolePrompt.ScopeFor(profile, true) && IceAccess.IsUnlocked(root), "copy rename select preserves isolated data and unlock");
        RolePrompt.SetCustom(copy.Settings, 0, null);
        Assert(Compose(copy).SystemText == "" && !copy.Settings.UsesIce(true), "empty custom stays custom");
        Assert(RolePrompt.Get(profile.Settings, 0, true).Text == text, "clear copied document does not touch source");
        catalog.Remove(copy.Id);
        ModelCatalogFile.Save(root, catalog);
        Assert(ModelCatalogFile.Load(root).Profiles.All(p => p.Id != copy.Id), "deleted profile removed after reopen");

        using var store = new PrivateStore(Path.Combine(root, "context-test"));
        var custom = Compose(profile);
        store.State.ModelTurns = new[] {
            new PrivateModelTurn { User = "旧版历史", Assistant = "归档" },
            new PrivateModelTurn { User = "冰上旧聊天", Assistant = "冰上答复", ContextKey = ice.Scope },
            new PrivateModelTurn { User = "自定义旧聊天", Assistant = "自定义答复", ContextKey = custom.Scope }
        };
        var handler = new FakeModel();
        profile.Settings.ApiKey = "test-only-key";
        PrivateModelProfile active = profile;
        ModelContextReport report = null;
        var model = new ConfiguredPrivateReply(() => active, store, _ => { }, handler.MakeHandler,
            () => IceAccess.IsUnlocked(root), value => report = value);
        var incoming = new PrivateEvent { Body = "虚构来信", LocalId = "qa-1" };
        var inFlight = model.GenerateAsync(incoming, CancellationToken.None);
        var json = await handler.Next.Task;
        profile.Settings.RoleMode = "ice";
        handler.Allow.TrySetResult(true);
        var answer = await inFlight;
        Assert(answer.ModelContextKey == custom.Scope && RequestContains(json, text) &&
            RequestContains(json, "自定义旧聊天") && !RequestContains(json, "冰上旧聊天"), "in-flight request retains scoped snapshot");
        await model.GenerateAsync(incoming, CancellationToken.None);
        Assert(RequestContains(handler.LastBody, "冰上旧聊天") && !RequestContains(handler.LastBody, text), "new request uses newly saved mode");
        active = profile.CopyAs("另一模型", true);
        active.Settings.Model = "test-other-model";
        await model.GenerateAsync(incoming, CancellationToken.None);
        using (var switched = JsonDocument.Parse(handler.LastBody))
            Assert(switched.RootElement.GetProperty("model").GetString() == "test-other-model" &&
                !RequestContains(handler.LastBody, "冰上旧聊天"), "profile changes apply together on the next request");
        active = profile;

        profile.Settings.RoleMode = "custom";
        store.NewModelContext(custom.Scope);
        Assert(store.ModelContext(store.CurrentContextKey(custom.Scope)).Length == 0 && store.ModelContext(custom.Scope).Length == 1,
            "new dialogue retains previous turns");
        var pending = new PrivateEvent { ContextKey = custom.Scope, ContextLimit = -1, Phase = PrivatePhase.Uncertain };
        store.State.Events = new[] { pending };
        store.ClearModelContext(custom.Scope);
        Assert(store.ModelContext(custom.Scope).Length == 0 && store.ModelContext(ice.Scope).Length == 1 &&
            store.ModelContext(null).Length == 1 && pending.ContextLimit == 0 &&
            RolePrompt.Get(ModelCatalogFile.Load(root).Default.Settings, 0, true).Text == text && IceAccess.IsUnlocked(root),
            "clear is scoped, retains role docs, and late confirmations cannot restore cleared history");
        RolePrompt.SetCustom(profile.Settings, 0, null);
        await model.GenerateAsync(incoming, CancellationToken.None);
        using var request = JsonDocument.Parse(handler.LastBody);
        var messages = request.RootElement.GetProperty("messages");
        Assert(messages.GetArrayLength() == 1 && messages[0].GetProperty("content").GetString() == incoming.Body, "empty mode makes ordinary request");
        var current = store.CurrentContextKey(custom.Scope);
        store.State.ModelTurns = Enumerable.Range(0, 55).Select(i => new PrivateModelTurn {
            User = "User " + i, Assistant = "Assistant " + i, ContextKey = current
        }).ToArray();
        foreach (var (selection, expected) in new[] { (3, 3), (10, 10), (50, 50), (-1, 55) })
        {
            profile.Settings.ContextTurns = selection;
            await model.GenerateAsync(incoming, CancellationToken.None);
            using var wire = JsonDocument.Parse(handler.LastBody);
            var turns = wire.RootElement.GetProperty("messages").EnumerateArray().ToArray();
            Assert(turns.Length == expected * 2 + 1 && report.SentTurns == expected &&
                turns.Take(turns.Length - 1).Select((turn, i) => turn.GetProperty("role").GetString() == (i % 2 == 0 ? "user" : "assistant")).All(ok => ok),
                "complete wire turns for " + selection);
        }
        profile.Settings.OutputTokens = 120;
        profile.Settings.ContextWindowTokens = 840;
        await model.GenerateAsync(incoming, CancellationToken.None);
        Assert(report.BudgetOmitted > 0 && report.SentTurns > 0 && RequestContains(handler.LastBody, incoming.Body) &&
            !RequestContains(handler.LastBody, "User 0") && store.ModelContext(current).Length == 55, "model budget drops oldest complete pairs, preserves current and local history");
        profile.Settings.ContextWindowTokens = 0;
        profile.Settings.ContextTurns = 3;

        var fixture = "# 生日\n虚构角色生日为一月二日。\n\n# 饮食偏好\n最喜欢石榴。\n\n# 挚友\n好友叫纸鸢。\n\n# 无关资料\n\n" + new string('闲', 1500);
        RolePrompt.SetCustom(profile.Settings, 1, PrivateRoleDocument.FromText("虚构.md", fixture));
        RolePrompt.SetCustom(profile.Settings, 2, PrivateRoleDocument.FromText("补充.md", "# 昵称\n外号小墨。"));
        profile.Settings.RolePrompt = "核心身份：书店店员。";
        RolePrompt.SetCustom(profile.Settings, 0, PrivateRoleDocument.FromText("规则.md", "规则：友善。"));
        store.State.ModelTurns = new[] { new PrivateModelTurn { User = "你的出生日期", Assistant = "可以聊生辰", ContextKey = current } };
        var lengths = new System.Collections.Generic.List<(int Selected, int Full)>();
        foreach (var (question, expected) in new[] {
            ("你的生辰是哪天", "一月二日"), ("你偏好什么食物", "石榴"), ("你的好朋友是谁", "纸鸢"), ("那具体呢？", "一月二日"), ("怎么称呼你", "小墨")
        })
        {
            incoming.Body = question;
            await model.GenerateAsync(incoming, CancellationToken.None);
            Assert(RequestContains(handler.LastBody, expected) && RequestContains(handler.LastBody, "书店店员") &&
                RequestContains(handler.LastBody, "友善") && !RequestContains(handler.LastBody, "冰上Ivy") &&
                !RequestContains(handler.LastBody, new string('闲', 20)), "scoped retrieval / " + question);
            var selected = TextLength(handler.LastBody);
            profile.Settings.FullMemory = true;
            await model.GenerateAsync(incoming, CancellationToken.None);
            lengths.Add((selected, TextLength(handler.LastBody)));
            profile.Settings.FullMemory = false;
        }
        incoming.Body = "量子电路怎样计算";
        await model.GenerateAsync(incoming, CancellationToken.None);
        Assert(!RequestContains(handler.LastBody, "记忆资料说明"), "unrelated question retrieves no memory");
        RolePrompt.SetCustom(profile.Settings, 1, null);
        incoming.Body = "你的生辰是哪天";
        await model.GenerateAsync(incoming, CancellationToken.None);
        Assert(!RequestContains(handler.LastBody, "一月二日"), "clearing invalidates prior search result");
        Assert(lengths.All(pair => pair.Selected < pair.Full), "on-demand request text is smaller");
        Console.WriteLine($"TOTAL five synthetic requests: on-demand={lengths.Sum(pair => pair.Selected)} chars; full={lengths.Sum(pair => pair.Full)} chars");
        profile.Settings.RoleMode = "ice";
        await model.GenerateAsync(incoming, CancellationToken.None);
        const string rhythm = "合计约 25 个汉字以内";
        Assert(RequestContains(handler.LastBody, "冰上Ivy") && RequestContains(handler.LastBody, rhythm) &&
            RequestContains(handler.LastBody, "以表达完整为准"), "unlocked ice wire prompt includes short-reply guidance and exceptions");
        File.Delete(Path.Combine(root, IceAccess.FileName)); // temporary fixture simulates wiping local unlock data
        await model.GenerateAsync(incoming, CancellationToken.None);
        Assert(!IceAccess.IsUnlocked(root) && !RequestContains(handler.LastBody, "冰上Ivy") &&
            !RequestContains(handler.LastBody, rhythm), "locked/custom wire cannot inherit the ice guidance");
        Console.WriteLine("Role candidate checks passed using fake model and synthetic data.");
    }

    private static RolePrompt Compose(PrivateModelProfile p, bool unlocked = true) =>
        RolePrompt.For(p, unlocked, "测试", Array.Empty<PrivateModelTurn>(), 16000);

    private static int TextLength(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.GetProperty("messages").EnumerateArray().Sum(message => message.GetProperty("content").GetString().Length);
    }

    private static bool RequestContains(string json, string text)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.GetProperty("messages").EnumerateArray()
            .Any(message => message.GetProperty("content").GetString().Contains(text));
    }

    private static void Assert(bool ok, string label)
    {
        if (!ok) throw new InvalidOperationException(label);
        Console.WriteLine("PASS " + label);
    }

    private sealed class FakeModel
    {
        internal readonly TaskCompletionSource<string> Next = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource<bool> Allow = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        internal string LastBody;

        internal HttpMessageHandler MakeHandler() => new MockHandler(this);

        private sealed class MockHandler : HttpMessageHandler
        {
            private readonly FakeModel model;

            internal MockHandler(FakeModel model) { this.model = model; }

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            {
                model.LastBody = await request.Content.ReadAsStringAsync(token);
                model.Next.TrySetResult(model.LastBody);
                await model.Allow.Task.WaitAsync(token);
                return new HttpResponseMessage(HttpStatusCode.OK) {
                    Content = new StringContent("{\"choices\":[{\"finish_reason\":\"stop\",\"message\":{\"role\":\"assistant\",\"content\":\"测试回答\"}}]}", Encoding.UTF8, "application/json")
                };
            }
        }
    }
}
