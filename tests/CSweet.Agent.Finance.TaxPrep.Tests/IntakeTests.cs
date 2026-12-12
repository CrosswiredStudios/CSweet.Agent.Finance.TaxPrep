using CSweet.Agent.SDK;
using CSweet.Agent.Testing;
using System.Text.Json;

namespace CSweet.Agent.Finance.TaxPrep.Tests;

[Trait("Category", "AgentHarness")]
public partial class IntakeTests
{
    readonly Guid self = Guid.NewGuid(), ceo = Guid.NewGuid(), officer = Guid.NewGuid();
    Guid chat = Guid.NewGuid();
    readonly AgentTestRuntime platform = new();
    readonly Dictionary<string, string> deliveries = [], documents = [];
    Guid user;
    bool direct = true, authorized = true, isPrivate = true;
    int bankReads;
    AgentTestHost Host() => new(new TaxPreparer(), platform, new(self.ToString(), "Elena", null, "Tax", null, [], null, null, null));
    CommunicationChat Chat() => new(chat, "DM", null, direct, isPrivate, false, false, DateTimeOffset.UtcNow,
        [new(self, "Elena", "Agent", "Employee"), new(user, "Owner", user == officer ? "Agent" : "Human", "Employee")], null, null, 0);
    public IntakeTests()
    {
        user = ceo;
        _ = new OperatingStateFixture(platform);
        platform.RegisterCapability<JsonElement, CommunicationHub>(CommunicationCapabilities.ChatRead, (_, _) =>
            Task.FromResult(new CommunicationHub(self, self, false, true, [Chat(), AgentChat()])));
        platform.RegisterCapability<JsonElement, CommunicationAction>(CommunicationCapabilities.ChatCreate, (_, _) =>
            Task.FromResult(new CommunicationAction(true, null, "", AgentChat())));
        platform.RegisterCapability<JsonElement, object>(PlatformCapabilities.FinanceProfileRead, (r, _) =>
        {
            if (r.TryGetProperty("bankActivity", out var activity))
            {
                bankReads++;
                return Task.FromResult<object>(new
                {
                    status = "Connected",
                    revision = chat,
                    since = new DateTimeOffset(2025, 12, 1, 0, 0, 0, TimeSpan.Zero),
                    syncedAt = new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.Zero),
                    accounts = new[] { new { key = "a", currency = "USD" } },
                    entries = new[]{
                        new{account="a", posted="2025-12-08T12:00:00Z",amount=999.99m},
                        new{account="a", posted="2026-01-01T12:00:00Z",amount=888m}}
                });
            }
            Assert.True(r.GetProperty("financeContacts").GetBoolean());
            return Task.FromResult<object>(new { executiveIds = authorized ? new[] { ceo } : Array.Empty<Guid>(), officerId = officer, reviewerId = self });
        });
        platform.RegisterCapability<CreateArtifactDocument, ArtifactDocument>(PlatformCapabilities.ArtifactCreate, (r, _) =>
        {
            Assert.Equal(ceo, r.StewardOrganizationUserId);
            Assert.Equal(chat, r.OriginConversationId);
            documents.TryAdd(r.IdempotencyKey, r.Content);
            return Task.FromResult(new ArtifactDocument(chat, r.Title, "Report", "Draft", null, null, null, chat, null, []));
        });
        platform.RegisterCapability<JsonElement, CommunicationMessage>(CommunicationCapabilities.MessageSend, (r, _) =>
        {
            var body = r.GetProperty("content").GetString()!;
            deliveries.TryAdd(r.GetProperty("idempotencyKey").GetString()!, body);
            return Task.FromResult(new CommunicationMessage(Guid.NewGuid(), 1, chat, self, "Elena", "Agent", body, DateTimeOffset.UtcNow) { ChatTurnId = Guid.NewGuid() });
        });
    }
    readonly Guid collaboration = Guid.NewGuid();
    CommunicationChat AgentChat() => new(collaboration, "Agents", null, true, true, false, false, DateTimeOffset.UtcNow,
        [new(self, "Elena", "Agent", "Employee"), new(officer, "Priya", "Agent", "Employee")], null, null, 0);

    async Task<string> Say(string text, Guid? id = null, CommunicationAttachment[]? attachments = null,
        Guid? messageId = null, string? sender = null)
    {
        var turn = id ?? Guid.NewGuid();
        var before = platform.Progress.Count;
        var firstCall = platform.Calls.Count;
        var result = await Host().DeliverEventAsync(CommunicationEvents.MessageReceived, new
        {
            providerProfileId = Guid.Empty,
            conversationId = chat.ToString(),
            userId = user.ToString(),
            message = "Old context. Wages 800000",
            currentMessageContent = text,
            messageId = messageId ?? turn,
            attachments = attachments ?? [],
            turnId = turn,
            attempt = 0,
            context = new Dictionary<string, string> { [CommunicationMessageContextKeys.SenderOrganizationUserId] = sender ?? user.ToString() }
        }, turn);
        Assert.True(result.Succeeded, result.Error);
        var response = Assert.Single(platform.Progress.Skip(before)
            .Select(x => x.Deserialize<AgentTurnStreamEvent>(JsonSerializerOptions.Web)!), x => x.IsFinal);
        Assert.True(response.IsFinal);
        Assert.Null(response.Error);
        Assert.Equal(chat.ToString(), response.ConversationId);
        Assert.Equal(turn, response.TurnId);
        Assert.All(platform.Calls.Skip(firstCall).Where(call => call.Capability == PlatformCapabilities.AgentOperatingStateWrite && call.Succeeded),
            call => Assert.True(call.Arguments.GetProperty("payload").GetRawText().Length <= 128000));
        return response.Delta;
    }
    [Fact]
    public async Task PersonalCaseResumesWithoutCompanyOrOtherTaxpayerData()
    {
        Assert.Contains("2025", await Say("Help prepare my 2025 personal taxes"));
        await Say("states PA");
        await Say("filing single");
        await Say("wages 60000");
        Assert.Contains("60,000", await Say("status"));
        user = Guid.NewGuid();
        Assert.DoesNotContain("60,000", await Say("status"));
        Assert.DoesNotContain("60,000", await Say("business 2025"));
        user = ceo;
        await Say("bank");
        await Say("document");
        Assert.Empty(documents);
        Assert.Equal(0, bankReads);
    }

    [Fact]
    public async Task BusinessDraftAndBankEvidenceSurviveReplayAndLossOfAccess()
    {
        await Say("business 2025");
        await Say("entity c corp");
        await Say("receipts 100000");
        await Say("expenses 25000");
        var id = Guid.NewGuid();
        await Say("document", id);
        await Say("document", id);
        string body = Assert.Single(documents.Values);
        Assert.Contains("75,000", body);
        Assert.Contains("999.99", body);
        Assert.DoesNotContain("888.00", body);
        Assert.Contains("partial", body.ToLowerInvariant());
        var reads = bankReads;
        authorized = false;
        await Say("document");
        Assert.Equal(reads, bankReads);
        Assert.Single(documents);
    }

    [Fact]
    public async Task GroupAndIdentifiersDoNotEnterMemory()
    {
        direct = false;
        await Say("personal 2025");
        direct = true;
        Assert.DoesNotContain("2025 case", await Say("status"));
        await Say("personal 2025");
        Assert.DoesNotContain("123-45-6789", await Say("SSN 123-45-6789"));
        Assert.DoesNotContain("123-45-6789", await Say("status"));
    }
}
