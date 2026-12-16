using System.Text.RegularExpressions;

namespace CSweet.Agent.Finance.TaxPrep.Tests;

public partial class IntakeTests
{
    private const string FixedRows = "allocation preview fullse qualified alpha:60:0:6000:1200:3600:600:480 beta:40:0:4000:800:2400:400:320";

    private static string SplitAction(string reply)
    {
        var command = Regex.Match(reply, "allocation confirm [a-p]{16}").Value;
        Assert.NotEmpty(command);
        Assert.EndsWith("Next field · " + command, reply);
        return command;
    }

    private async Task FixedBooks(int services = 0)
    {
        await Enter("business 2025 north", "interview", "entity partnership", "states CA", "members 2");
        Assert.EndsWith("Next field · receipts", await Say("interview"));
        await Enter("receipts 30000", "returns 0", "cogs 0", "other 0", "expenses 10000", "depreciation 0",
            $"guaranteed {services}", $"deductions 13={10000-services}");
    }

    [Fact]
    public async Task FixedAllocationRechecksBooksAndAuthorityAcrossRestart()
    {
        await FixedBooks(3000);
        Assert.Contains("line 10", await Say(FixedRows));
        var rows = FixedRows.Replace("alpha:60:0:", "alpha:60:3000:");
        var preview = await Say(rows);
        Assert.Contains("box 1 12,000.00 USD · services 4a/4c 3,000.00 USD · 14A 15,000.00 USD · 14C 18,000.00 USD", preview);
        Assert.Contains("= 15,600.00 USD", preview);
        var first = SplitAction(preview);
        Assert.Equal(first, SplitAction(await Say("interview")));
        await Enter("receipts 31000");
        Assert.Contains("no longer current", await Say(first));
        Assert.Empty(Case("business-2025-north").GetProperty("partners").EnumerateObject());
        var updated = await Say(rows);
        Assert.Contains("box 1 12,600.00 USD", updated);
        var now = SplitAction(updated);
        var writes = Saved.Count();
        Assert.Contains("no longer current", await Say(first));
        authorized = false;
        Assert.Contains("current CEO", await Say(now));
        authorized = true;
        Assert.Equal(writes, Saved.Count());
        var turn = Guid.NewGuid();
        Assert.EndsWith("Next field · partner closing", await Say(now, turn));
        Assert.Contains("turn was recorded", await Say(now, turn));
        Assert.Contains("no longer current", await Say(now));
        Assert.Contains("protected", await Say(rows));
        Assert.Equal(writes + 1, Saved.Count());
        var partners = Case("business-2025-north").GetProperty("partners");
        Assert.Equal(2, partners.EnumerateObject().Count());
        Assert.Equal(12600, partners.GetProperty("alpha").GetProperty("ordinary").GetDecimal());
        Assert.Equal(8400, partners.GetProperty("beta").GetProperty("ordinary").GetDecimal());
    }

    [Fact]
    public async Task FixedAllocationRequiresExplicitAgreementAndAllowsManualFallback()
    {
        await FixedBooks();
        int saved = Saved.Count();
        Assert.Contains("100%", await Say(FixedRows.Replace(":40:", ":41:")));
        Assert.Contains("Each row", await Say(FixedRows.Replace("beta", "alpha")));
        Assert.Contains("Include all", await Say(FixedRows.Replace("fullse ", "")));
        Assert.Contains("Include all", await Say(FixedRows.Split(" beta")[0]));
        Assert.Equal(saved, Saved.Count());
        var action = SplitAction(await Say(FixedRows));
        Assert.Contains("discard", await Say("partner alpha 12000 0"));
        await Enter("allocation cancel", "partner alpha 12000 0");
        Assert.Contains("no longer current", await Say(action));
        Assert.Single(Case("business-2025-north").GetProperty("partners").EnumerateObject());
        await Enter("business 2026 north", "interview", "entity partnership", "members 2");
        Assert.DoesNotContain("allocation confirm", await Say(FixedRows));
    }
}

public class FixedAllocationTests
{
    [Fact]
    public void MatchesIrs2025AtsScenarioTwoLine23AndThreeBoxOneAmounts()
    {
        // Published pages 3 and 9-11. The full scenario has additional items
        // outside our California cash books workflow. Compare only these lines.
        // https://www.irs.gov/pub/irs-wi/TY25-F1065-ats-scenario02.pdf
        var actual = AgreementSplit.Dollars(435300387m - 52122551m, [30, 40, 30]);
        Assert.Equal(new decimal[] { 114953351, 153271134, 114953351 }, actual);
        Assert.Equal(383177836m, actual.Sum());
    }

    [Theory]
    [InlineData(51, 26, 25)]
    [InlineData(-51, -26, -25)]
    public void ReconcilesHalfDollarsInRosterOrder(int total, int first, int second)
    {
        Assert.Equal(new decimal[] { first, second }, AgreementSplit.Dollars(total, [50, 50]));
    }
}
