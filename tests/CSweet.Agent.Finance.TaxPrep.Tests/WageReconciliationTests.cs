using System.Text.Json;
using CSweet.Agent.SDK;

namespace CSweet.Agent.Finance.TaxPrep.Tests;

public partial class IntakeTests
{
    private async Task<string> Propose(string boxes, char digest)
    {
        Vision(boxes);
        var id = Guid.NewGuid();
        return await Say("[personal 2026] read w2", id, [Image(id, digest)]);
    }

    [Fact]
    public async Task MatchingFederalBoxesRequireDistinctJobDecisionAcrossRestart()
    {
        await Enter("personal 2026");
        await Propose(Boxes(), 'A');
        await Enter("confirm w2");
        var reply = await Propose(Boxes(), 'B');
        Assert.Contains("Possible duplicate", reply);
        Assert.Contains("confirm distinct w2", await Say("questions"));
        int before = Saved.Count();
        Assert.Contains("confirm distinct w2", await Say("confirm w2"));
        Assert.Contains("Excluded unconfirmed", await Say("review w2s"));
        Assert.Equal(before, Saved.Count());
        Assert.Single(Case("personal-2026").GetProperty("confirmedW2").EnumerateArray());

        var decision = Guid.NewGuid();
        await Say("[personal 2026] confirm distinct w2", decision);
        await Say("[personal 2026] confirm distinct w2", decision);
        Assert.Equal(before + 1, Saved.Count());
        var forms = Case("personal-2026").GetProperty("confirmedW2").EnumerateArray();
        Assert.Equal([new string('A', 64), new string('B', 64)], forms.Select(f => f.GetProperty("digest").GetString()));
        var summary = await Say("review w2s");
        Assert.Contains("Federal totals · box 1 120,000.00 USD · box 2 12,000.00 USD", summary);
        Assert.Contains("PA · 2 row(s) · box 16 120,000.00 USD · box 17 3,684.00 USD", summary);
        Assert.DoesNotContain(new string('A', 64), summary);
        Assert.Equal(2, Calls(PlatformCapabilities.LlmChatStream).Count());
    }

    [Fact]
    public async Task StateWageEvidenceSurvivesOmissionAndDoesNotBecomeAnAutomaticCredit()
    {
        await Enter("personal 2026");
        var boxes = JsonSerializer.Serialize(new {
            form = "W-2", taxYear = 2026, wages = 60000, withheld = 6000, unclear = false,
            states = new object[] { new {code = "PA", wages = 60000, withheld = 1842},
                new {code = "NJ", wages = 40000, withheld = (decimal?)null} }
        });
        await Propose(boxes, 'C');
        await Enter("confirm w2");
        Assert.Contains("states NJ PA", await Say("states PA"));
        Assert.Contains("Keep all confirmed", await Say("states none"));
        Assert.Equal(2, Case("personal-2026").GetProperty("states").EnumerateObject().Count());
        Assert.Equal(6000, Case("personal-2026").GetProperty("amounts").GetProperty("paid").GetDecimal());
        await Enter("states PA NJ", "state PA resident", "state NJ nonresident",
            "state PA tax 1840", "state NJ tax 900", "state PA paid 1000", "state NJ paid 100");
        var draft = await Say("draft");
        Assert.Contains("1 missing, verify", draft);
        Assert.Contains("state NJ paid verified", await Say("questions"));
        Assert.Contains("Reconcile PA box 17", draft);
        Assert.DoesNotContain("Using your reviewed state liability", draft);
        await Enter("state PA paid 1850", "state NJ paid verified 100");
        draft = await Say("draft");
        Assert.Contains("Potential overpayment 10.00", draft);
        Assert.Contains("Estimated balance due 800.00", draft);
        Assert.Contains("NJ · payment difference manually reviewed", draft);
        await Enter("state NJ paid 101");
        Assert.DoesNotContain("balance due 799.00", await Say("draft"));
        await Enter("personal 2025");
        Assert.Contains("No confirmed", await Say("review w2s"));
        Assert.DoesNotContain("1,842", await Say("draft"));
    }

    [Fact]
    public async Task WageCorrectionsReopenPreviouslyReviewedSettlementsWithoutDeletingManualData()
    {
        await Enter("personal 2026", "states PA", "state PA resident", "state PA paid 3000", "state PA tax 2500");
        await Propose(Boxes(), 'A');
        Assert.Contains("State settlement pending", await Say("draft"));
        await Enter("discard w2");
        Assert.Contains("Potential overpayment 500.00", await Say("draft"));
        await Propose(Boxes(), 'A');
        await Enter("confirm w2");
        Assert.Contains("Recheck PA liability", await Say("questions"));
        Assert.DoesNotContain("Potential overpayment 500.00", await Say("draft"));
        await Enter("state PA paid 3000");
        Assert.DoesNotContain("Potential overpayment 500.00", await Say("draft"));
        await Enter("state PA tax 2500");
        Assert.Contains("Potential overpayment 500.00", await Say("draft"));
        await Enter("state PA exempt");
        await Propose(Boxes(amount: 4000), 'D');
        await Enter("confirm w2");
        Assert.Contains("Confirm the filing obligation", await Say("questions"));
        await Enter("state PA resident", "state PA tax 2500", "state PA paid verified 3000", "clear w2s");
        Assert.Contains("Recheck PA liability", await Say("questions"));
        Assert.DoesNotContain("Potential overpayment 500.00", await Say("draft"));
        await Enter("state PA paid 3000", "state PA tax 2500");
        Assert.Contains("Potential overpayment 500.00", await Say("draft"));
    }
}
