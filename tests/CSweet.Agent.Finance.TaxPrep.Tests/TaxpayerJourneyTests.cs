using System.Text.Json;
using CSweet.Agent.SDK;

namespace CSweet.Agent.Finance.TaxPrep.Tests;

public partial class IntakeTests
{
    IEnumerable<AgentTestCall> Calls(string capability) => platform.Calls.Where(c => c.Capability == capability);
    IEnumerable<AgentTestCall> Saved => Calls(PlatformCapabilities.AgentOperatingStateWrite).Where(x => x.Succeeded);
    JsonElement Checkpoint => Saved.Last().Arguments.GetProperty("payload");
    JsonElement Case(string name) => Checkpoint.GetProperty("cases").GetProperty(name);

    async Task Enter(params string[] commands)
    {
        foreach (var command in commands)
        {
            int count = Saved.Count();
            var answer = await Say(command);
            Assert.True(Saved.Count() == count + 1, $"Expected one durable answer for '{command}', got '{answer}'.");
        }
    }

    [Fact]
    public async Task WagesToReviewedPersonalWorksheetSurvivesCorrectionsAndRestarts()
    {
        await Enter("personal 2026", "states PA", "filing single", "wages 60000", "interest 0", "profit 0",
            "other 0", "adjustments 0", "itemized 20000", "extra 0", "credits 0", "review none", "state PA resident", "state PA base 60000");
        var incomplete = await Say("draft");
        Assert.Contains("Estimate withheld", incomplete);
        Assert.DoesNotContain("overpayment", incomplete);
        await Enter("paid 6000", "state PA tax 1842", "state PA paid 1850", "records checked");
        Assert.True(Case("personal-2026").GetProperty("recordsChecked").GetBoolean());
        var first = await Say("draft");
        Assert.Contains("including SE 4,555.00", first);
        Assert.Contains("overpayment 1,445.00", first);
        Assert.Contains("overpayment 8.00", first);
        Assert.Contains("No return has been signed", first);
        var correction = Guid.NewGuid();
        await Say("paid 4500", correction);
        int count = Saved.Count();
        await Say("paid 4500", correction);
        Assert.Equal(count, Saved.Count());
        var active = Case("personal-2026");
        Assert.Equal(4500, active.GetProperty("amounts").GetProperty("paid").GetDecimal());
        Assert.False(active.GetProperty("recordsChecked").GetBoolean());
        var corrected = await Say("draft");
        Assert.Contains("balance due 55.00", corrected);
        Assert.DoesNotContain("1,445.00", corrected);
        await Say("document");
        await Say("ask cfo");
        Assert.Empty(Calls(PlatformCapabilities.ArtifactCreate));
        Assert.Empty(Calls(PlatformCapabilities.FinanceProfileRead));
        Assert.Empty(Calls(CommunicationCapabilities.MessageSend));
    }

    [Theory]
    [InlineData("wages -1")]
    [InlineData("wages 123.456")]
    [InlineData("wages 1.5e4")]
    [InlineData("wages 1,00,000")]
    [InlineData("wages 123456789")]
    [InlineData("SSN 000-12-3456")]
    [InlineData("routing 000100002")]
    [InlineData("2001 personal 2026")]
    public async Task RejectedInputsLeaveExistingW2FiguresUntouched(string command)
    {
        await Enter("personal 2026", "wages 54321.12");
        var before = Saved.Count();
        var reply = await Say(command);
        Assert.Equal(before, Saved.Count());
        Assert.DoesNotContain(command, reply);
        Assert.Contains("54,321.12", await Say("status"));
    }

    [Fact]
    public async Task PrivateRecordsRequireTheSameHumanAndConversationOnEveryTurn()
    {
        await Enter("personal 2026", "wages 54321.12");
        var original = chat;
        int reads = Calls(PlatformCapabilities.AgentOperatingStateRead).Count();
        Assert.Contains("private direct", await Say("status", sender: Guid.NewGuid().ToString()));
        direct = false;
        Assert.Contains("private direct", await Say("status"));
        Assert.Equal(reads, Calls(PlatformCapabilities.AgentOperatingStateRead).Count());
        direct = true;
        chat = Guid.NewGuid();
        Assert.DoesNotContain("54,321", await Say("status"));
        await Enter("personal 2026", "wages 27000");
        chat = original;
        Assert.Contains("54,321", await Say("status"));
        await Enter("forget this case");
        Assert.False(Checkpoint.GetProperty("cases").TryGetProperty("personal-2026", out _));
        chat = Guid.NewGuid();
        await Enter("personal 2026");
        Assert.DoesNotContain("54,321", await Say("status"));
    }

    [Theory]
    [InlineData("sole proprietor", "Schedule C")]
    [InlineData("s corp", "1120-S")]
    [InlineData("partnership", "1065")]
    [InlineData("c corp", "1120")]
    public async Task FullBusinessIntakeKeepsOwnerPaymentsAndCompanyDocumentsSeparate(string kind, string form)
    {
        await Enter("personal 2026", "wages 86753.09", "paid 9753.09");
        await Enter("business 2026", "states TX", "entity " + kind, "receipts 135000", "returns 3000",
            "cogs 25000", "expenses 40000", "depreciation 7000", "other 2000", "review assets",
            "state TX nexus", "state TX activity general", "state TX revenue 135000", "state TX base 75000");
        if (kind == "c corp") await Enter("additions 1000", "reductions 3000", "credits 100", "paid 12000");
        var turn = Guid.NewGuid();
        await Say("document", turn);
        int reads = bankReads;
        Assert.Contains("recorded", await Say("document", turn));
        Assert.Equal(reads, bankReads);
        Assert.Contains(turn, Checkpoint.GetProperty("processed").EnumerateArray().Select(x => x.GetGuid()));
        var report = Assert.Single(documents.Values);
        Assert.Contains("Federal " + form, report);
        Assert.Contains("ordinary result 62,000.00", report);
        Assert.DoesNotContain("86,753.09", report);
        Assert.DoesNotContain("9,753.09", report);
        if (kind == "c corp") Assert.Contains("balance due 500.00", report);
        else Assert.DoesNotContain("Schedule J regular tax", report);
        Assert.Contains("would mix", await Say("entity " + (kind == "c corp" ? "partnership" : "c corp")));
        authorized = false;
        Assert.Contains("current CEO", await Say("document"));
        Assert.Single(Calls(PlatformCapabilities.ArtifactCreate));
        Assert.DoesNotContain("62,000.00", await Say("personal 2026"));
        Assert.Contains("86,753.09", await Say("status"));
    }
}
