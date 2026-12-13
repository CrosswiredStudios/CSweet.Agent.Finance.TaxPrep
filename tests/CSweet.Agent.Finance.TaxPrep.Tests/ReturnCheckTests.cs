namespace CSweet.Agent.Finance.TaxPrep.Tests;

public partial class IntakeTests
{
    [Fact]
    public async Task ReturnCheckRecomputesAfterCorrectionWithoutChangingReviewOrFetching()
    {
        await Enter("personal 2026", "states PA", "state PA resident", "filing single", "state PA base 60000",
            "state PA credits 0", "state PA additional 0", "state PA tax 1700", "state PA paid 1842");
        int before = Saved.Count();
        string first = await Say("check return");
        Assert.Contains("Missing 2026.US.1040gi", first);
        Assert.Contains("Missing 2026.PA.1040gi", first);
        Assert.Contains("difference 142.00 USD", first);
        Assert.Contains("Differences over one dollar · 1", first);
        Assert.Contains("Next ·", first);
        Assert.Equal(before, Saved.Count());
        await Enter("state PA tax 1842");
        var revised = await Say("check return pa");
        Assert.DoesNotContain("2026.US", revised);
        Assert.Contains("Differences over one dollar · 0", revised);
        Assert.Contains("Reviewed liability 1,842.00 USD", revised);
        await Enter("state PA federal 55000", "state PA additions 0", "state PA reductions 0", "state PA allocation 100");
        Assert.Contains("Base difference · 5,000.00 USD", await Say("check return PA"));
        Assert.Contains("Choose US", await Say("check return CA"));
        Assert.Equal(0, downloads);
        Assert.Empty(documents);
    }

    [Fact]
    public async Task ReturnCheckScopesAnnualInstructionsAndProtectsPriorEditionOnRefresh()
    {
        await Enter("personal 2026", "states CA");
        Web("2026 California individual income tax instructions", finalUrlOverride: "https://www.ftb.ca.gov/forms/2025/2025-540-booklet.html");
        Assert.Contains("No substitute", await Say("fetch CA"));
        Web("2026 Form 1040 instructions");
        await Say("fetch US");
        Web("2026 California estimated individual income tax instructions");
        await Say("fetch CA");
        var first = await Say("check return");
        Assert.Contains("Annual instructions unverified", first);
        Assert.Contains("Instruction editions needing review · 1", first);
        Web("2026 California individual income tax instructions");
        await Say("refresh CA");
        var current = await Say("check return");
        Assert.Contains("Instruction editions needing review · 0", current);
        Web("2026 California estimated individual income tax instructions");
        Assert.Contains("previously cached", await Say("refresh CA"));
        int calls = downloads;
        Assert.Equal(current, await Say("check return"));
        await Enter("business 2026", "entity c corp");
        Assert.Contains("Missing 2026.US.1120", await Say("check return US"));
        await Enter("personal 2025");
        Assert.Contains("Missing 2025.US.1040gi", await Say("check return US"));
        Assert.Equal(calls, downloads);
    }

    [Fact]
    public async Task ReturnCheckKeepsOtherEntityAndNonresidentSourcesInReview()
    {
        await Enter("business 2026", "entity c corp", "states MA");
        Web("2026 Massachusetts S corporation tax instructions");
        Assert.Contains("SHA-256", await Say("fetch MA"));
        Assert.Contains("Annual instructions unverified", await Say("check return MA"));
        Web("2026 Massachusetts corporation income tax instructions");
        await Say("refresh MA");
        Assert.Contains("Instruction editions needing review · 0", await Say("check return MA"));
        Web("2026 Form 1120-F instructions");
        Assert.Contains("No substitute", await Say("fetch US"));
        await Enter("personal 2026", "states CA", "state CA nonresident", "filing single", "state CA base 50000");
        Web("2026 California individual income tax instructions");
        await Say("fetch CA");
        var check = await Say("check return CA");
        Assert.Contains("Verify the nonresident", check);
        Assert.Contains("Instruction editions needing review · 1", check);
        Assert.DoesNotContain("Provisional tax", check);
    }

    [Fact]
    public async Task ReturnCheckPreservesWageEvidenceEvenWhenStateIsMarkedExempt()
    {
        await Enter("personal 2026");
        await Propose(Boxes(), 'A');
        Assert.Contains("W-2 review unresolved", await Say("check return"));
        await Enter("confirm w2", "state PA exempt");
        var summary = await Say("check return");
        Assert.Contains("W-2 evidence is present", summary);
        Assert.Contains("Confirmed W-2s · 1. Federal withholding 6,000.00 USD", summary);
        Assert.Contains("Regional liabilities compared · 0", summary);
        Assert.DoesNotContain("W-2 review unresolved", summary);
    }

    [Theory]
    [MemberData(nameof(Places))]
    public async Task ReturnCheckRoutesBoth2026TracksWithoutImplyingFiling(string code)
    {
        foreach (bool business in new[] { false, true })
        {
            await Enter(business ? "business 2026" : "personal 2026", "states " + code,
                business ? "entity c corp" : "filing single", $"state {code} " + (business ? "nexus" : "resident"),
                $"state {code} base 120000", $"state {code} credits 0", $"state {code} additional 0", $"state {code} tax 0");
            if (business && code == "NJ") await Enter("state NJ entire 120000");
            if (!business && code is "NY" or "CT")
            {
                Assert.Contains("before recapture", await Say("check return " + code));
                await Enter($"state {code} agi 120000");
            }
            int before = Saved.Count();
            var report = await Say("check return " + code);
            Assert.Contains($"Missing 2026.{code}." + (business ? "1120" : "1040gi"), report);
            var separate = ("AS GU MP PR VI " + (business ? "NV OH SD TX WA WY" : "AK FL NH NV SD TN TX WA WY")).Split(' ').Contains(code);
            Assert.Contains("Regional liabilities compared · " + (separate ? 0 : 1), report);
            Assert.Contains(separate ? "Separate worksheet review required" : "Provisional tax", report);
            Assert.Contains("No return has been signed or transmitted", report);
            Assert.Equal(before, Saved.Count());
        }
    }
}
