using CSweet.Agent.SDK;
using CSweet.WorkManagement.Contracts;

namespace CSweet.Agent.Finance.TaxPrep.Tests;

public partial class IntakeTests
{
    [Theory]
    [InlineData(2025, "4,565.00", "1,435.00")]
    [InlineData(2026, "4,555.00", "1,445.00")]
    public async Task AnnualOrdinaryIncomeAndItemizationUseSpecificYear(int year, string tax, string overpayment)
    {
        foreach (var line in new[]{$"personal {year}","states PA","filing single","wages 60000","interest 0",
                "profit 0","other 0","adjustments 0","itemized 20000","extra 0","credits 0","paid 6000","review education"})
            await Say(line);
        var report = await Say("savings");
        Assert.Contains($"including SE {tax}", report);
        Assert.Contains($"overpayment {overpayment}", report);
        Assert.Contains("8863", report);
        Assert.Contains("Using itemized", report);
        await Say("review investments");
        Assert.Contains("Estimate withheld", await Say("draft"));
        await Say("personal 2024");
        Assert.Contains("Estimate withheld", await Say("draft"));
    }

    [Fact]
    public async Task ScheduleSeAndCcorporationUseSeparateCasesAndDoNotInferMissingPayments()
    {
        foreach (var line in new[]{"personal 2025","filing single","profit 10000","sswages 0","wages 0","interest 0",
            "other 0","adjustments 0","itemized 0","extra 0","credits 0","paid 0","review none"}) await Say(line);
        Assert.Contains("Schedule SE 1,412.", await Say("estimate"));
        foreach (var line in new[]{"business 2025","entity c corp","receipts 100000","returns 5000","cogs 20000",
            "expenses 25000","other 1000","depreciation 1000","additions 100","reductions 100","credits 500"}) await Say(line);
        Assert.DoesNotContain("Estimated balance", await Say("draft"));
        await Say("paid 2025");
        var result = await Say("draft");
        Assert.Contains("10,500.00", result);
        Assert.Contains("balance due 7,975.00", result);
        Assert.DoesNotContain("Schedule SE", result);
    }

    [Theory]
    [InlineData("partnership", "1065")]
    [InlineData("s corp", "1120-S")]
    [InlineData("sole proprietor", "Schedule C")]
    public async Task EntityWorkpapersKeepOwnerTaxSeparate(string entity, string form)
    {
        foreach (var line in new[] { "business 2025", "entity " + entity, "receipts 25000", "expenses 4000", "review assets" }) await Say(line);
        var result = await Say("draft");
        Assert.Contains("Federal " + form, result);
        Assert.Contains("21,000.00", result);
        Assert.Contains("Form 4562", result);
        Assert.DoesNotContain("regular tax at 21%", result);
    }

    public static IEnumerable<object[]> States() =>
        "AL AK AZ AR CA CO CT DE FL GA HI ID IL IN IA KS KY LA ME MD MA MI MN MS MO MT NE NV NH NJ NM NY NC ND OH OK OR PA RI SC SD TN TX UT VT VA WA WV WI WY DC"
        .Split(' ').Select(code => new object[] { code });

    [Theory]
    [MemberData(nameof(States))]
    public async Task StateWorkpapersRequireSeparateReviewedLiabilityForBothTracks(string code)
    {
        foreach (bool business in new[] { false, true })
        {
            foreach (var line in new[]{business?"business 2025":"personal 2025","states "+code,business?"entity partnership":"filing single",
                $"state {code} "+(business?"nexus":"resident"),$"state {code} base 120000",$"state {code} paid 1500"}) await Say(line);
            if (business && code == "CA")
            {
                Assert.Contains("California settlement pending", await Say("draft"));
                await Say("state CA activity partnership");
            }
            var pending = await Say("draft");
            Assert.Contains($"[{code} authority](https://", pending);
            Assert.Contains("settlement pending", pending);
            Assert.DoesNotContain("overpayment", pending);
            await Say($"state {code} tax 1000");
            Assert.Contains("overpayment 500.00", await Say("draft"));
        }
    }

    [Theory]
    [InlineData("PA", "3,684.00")]
    [InlineData("IL", "5,940.00")]
    [InlineData("LA", "3,600.00")]
    [InlineData("CO", "5,280.00")]
    [InlineData("NC", "5,100.00")]
    [InlineData("CA", "7,599.00")]
    [InlineData("MS", "4,840.00")]
    [InlineData("IN", "3,600.00")]
    [InlineData("KY", "4,800.00")]
    [InlineData("IA", "4,560.00")]
    [InlineData("AZ", "3,000.00")]
    [InlineData("MI", "5,100.00")]
    [InlineData("GA", "6,228.00")]
    [InlineData("UT", "5,400.00")]
    public async Task ResidentRateChecksAreNotSettlement(string code, string check)
    {
        await Say("personal 2025");
        await Say("filing single");
        await Say("states " + code);
        await Say($"state {code} resident");
        await Say($"state {code} base 120000");
        var report = await Say("draft");
        Assert.Contains("tax check " + check, report);
        Assert.Contains("settlement pending", report);
    }

    [Theory]
    [InlineData("PA", "7,990.00")]
    [InlineData("MI", "6,000.00")]
    [InlineData("CA", "8,840.00")]
    [InlineData("GA", "5,190.00")]
    [InlineData("IL", "7,000.00")]
    [InlineData("NC", "2,250.00")]
    [InlineData("LA", "5,500.00")]
    public async Task CorporateRateCheckUsesStateBasisAndStopsBeforeSettlement(string code, string tax)
    {
        foreach (var line in new[] { "business 2025", "entity c corp", "states " + code, $"state {code} nexus", $"state {code} base 100000" })
            await Say(line);
        var result = await Say("draft");
        Assert.Contains("corporation income tax check " + tax, result);
        Assert.Contains("settlement pending", result);
    }

    [Fact]
    public async Task AttentionReviewAfterRestartAsksOnceAndHonorsPause()
    {
        platform.RegisterCapability<System.Text.Json.JsonElement, object>(PersonalTodoCapabilities.Claim, (_, _) =>
            throw new PlatformCapabilityException(PersonalTodoCapabilities.Claim, PlatformCapabilityErrorCode.Denied, "No personal queue."));
        await Say("personal 2025");
        var at = DateTimeOffset.UtcNow.AddDays(8);
        async Task Review(DateTimeOffset due, Guid id)
        {
            var result = await Host().DeliverEventAsync(AgentAttentionEvents.ReviewDue, new AgentAttentionReviewDueEvent(id, due, due.AddDays(1), "Periodic"), id);
            Assert.True(result.Succeeded, result.Error);
        }
        var ticket = Guid.NewGuid();
        await Review(at, ticket);
        await Review(at, ticket);
        Assert.Contains("states", Assert.Single(deliveries.Values));
        await Say("pause");
        await Review(at.AddDays(20), Guid.NewGuid());
        Assert.Single(deliveries);
        await Say("resume");
        await Say("states CA");
        await Review(at.AddDays(21), Guid.NewGuid());
        Assert.Contains(deliveries.Values, x => x.Contains("Filing status"));
        await Say("forget this case");
        await Review(at.AddDays(40), Guid.NewGuid());
        Assert.Equal(2, deliveries.Count);
    }
}
