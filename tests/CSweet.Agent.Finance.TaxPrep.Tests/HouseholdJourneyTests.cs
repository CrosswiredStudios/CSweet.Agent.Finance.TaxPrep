using CSweet.Agent.SDK;
using CSweet.WorkManagement.Contracts;

namespace CSweet.Agent.Finance.TaxPrep.Tests;

public partial class IntakeTests
{
    private async Task Joint(decimal wages = 120000)
    {
        await OwnerCase();
        await Enter("filing joint", $"wages {wages}", "states CA");
    }

    [Fact]
    public async Task JointHouseholdReconcilesTwoRentalsTwoPartnershipsAndChildrenOnceAfterRestart()
    {
        await Joint();
        await Property("birch");
        await Property("loft");
        await Enter("rental birch costs 9=600 16=1200 17=200", "rental birch confirm", "rental loft confirm",
            "k1 north primary 1065 12000 0 500 12500", "k1 south spouse 1065 8000 0 0 8000",
            "sswages 184500", "spousewages 40000", "family 2 0");
        Assert.Contains("Estimate withheld", await Say("draft"));
        await Enter("k1 north primary confirm", "k1 south spouse confirm", "family earned 137000", "family confirm");
        var count = Saved.Count();
        string packet = await Say("[personal 2026] filing packet");
        Assert.Equal(packet, await Say("filing packet"));
        Assert.Equal(count, Saved.Count());
        Assert.Contains("line 26 28,000.00 USD · line 32 20,500.00 USD · Schedule 1 line 5 48,500.00 USD", packet);
        Assert.Contains("line 9 168,500.00", packet);
        Assert.Contains("Schedule E line 16 · 1,200.00", packet);
        Assert.Contains("primary 334.77 USD · spouse 1,130.36 USD", packet);
        Assert.Contains("line 19 4,400.00 USD · line 28 0.00", packet);
        Assert.Contains("Schedule CA", packet);
        Assert.Contains("CalFile eligibility", packet);
        Assert.Contains("Individual Free File does not file a partnership return", packet);
        // Optional test-to-test transfer of this synthetic fixture only.
        if (Environment.GetEnvironmentVariable("CSWEET_TEST_PACKET_DIR") is { Length: > 0 } folder)
            await File.WriteAllTextAsync(Path.Combine(folder, "synthetic-household.txt"), packet);
        Assert.DoesNotContain("W2-2026|", await Say("1040 worksheet"));
        Assert.DoesNotContain("birch", await Say("[personal 2025] filing packet"));
        await Enter("[personal 2026] k1 north primary 1065 10000 0 0 10000");
        Assert.Contains("Estimate withheld", await Say("draft"));
        Assert.Contains("family confirm", await Say("questions"));
        Assert.Contains("k1 north primary confirm", await Say("questions"));
        Assert.Empty(documents);
        Assert.Empty(deliveries);
        Assert.Equal(0, bankReads);
        isPrivate = false;
        Assert.DoesNotContain("birch", await Say("filing packet"));
    }

    [Fact]
    public async Task RentalShareConflictHaltsFederalCarryUntilTheDuplicateIsRemoved()
    {
        await Joint();
        await Property("oak");
        await Enter("rental oak confirm", "k1 oak primary 1065 0 14000 0 0", "k1 oak primary confirm");
        Assert.Contains("Remove duplicate", await Say("questions"));
        Assert.Contains("Estimate withheld", await Say("filing packet"));
        await Enter("rental oak remove");
        Assert.Contains("adjusted gross income 134,000.00", await Say("draft"));
    }

    [Fact]
    public async Task HouseholdAndPartnershipPacketsRetainEveryStateAndDC()
    {
        var areas = Library.Authorities.Keys.Where(code => code != "US" && !ReturnFile.Territory(code)).Order().ToArray();
        Assert.Equal(51, areas.Length);
        foreach (var scope in new[] { "personal 2026", "business 2026 west" })
        {
            await Enter(scope, "states " + string.Join(" ", areas));
            if (scope.StartsWith("business")) await Enter("entity partnership");
            else await Enter("filing joint", "family 2 0");
            foreach (var area in areas)
                Assert.Contains($"[{area} authority]", await Say($"[{scope}] filing options {area}"));
        }
    }

    [Theory]
    [InlineData("Schedule 8812 Form 1040 2025 Credits for Qualifying Children")]
    [InlineData("Draft Schedule 8812 Form 1040 2026 Credits for Qualifying Children")]
    [InlineData("Schedule E Form 1040 2026 Supplemental Income")]
    public async Task FamilyResearchRejectsPriorDraftAndWrongForms(string title)
    {
        Web(title);
        await Enter("personal 2026");
        Assert.Contains("No substitute year", await Say("research 8812"));
        Assert.DoesNotContain("2026.US.f1040s8", await Say("years"));
    }

    [Fact]
    public async Task NamedBusinessCasesReconcilePartnerAllocationsSeparatelyAndRejectStaleAuthority()
    {
        await Enter("business 2026 north", "entity partnership", "states CA", "receipts 40000", "returns 0",
            "cogs 5000", "expenses 12000", "other 0", "depreciation 3000", "guaranteed 500",
            "partner alpha 12000 500", "partner beta 8000 0");
        await Enter("[business 2026 south] entity partnership", "receipts 97000", "states NY");
        Assert.Contains("97,000.00", await Say("[business 2026 south] status"));
        Assert.DoesNotContain("97,000.00", await Say("[business 2026] status"));
        string packet = await Say("[business 2026 north] filing packet");
        Assert.Contains("Line 8 35,000.00 USD", packet);
        Assert.Contains("line 23 20,000.00", packet);
        Assert.Contains("Boxes 1 and 4c reconcile", packet);
        Assert.Contains("Form 568", packet);
        Assert.DoesNotContain("97,000", packet);
        var turn = Guid.NewGuid();
        await Say("[business 2026 north] partner alpha 12001 500", turn);
        Assert.Contains("recorded", await Say("[business 2026 north] partner alpha 12001 500", turn));
        Assert.Contains("K-1 totals differ", await Say("questions"));
        Assert.Contains("pending", await Say("filing packet"));
        Assert.Contains("organization", await Say("[business 2026 south] ask cfo"));
        Assert.Contains("organization", await Say("[business 2026 north] review bank"));
        Assert.Contains("excluded", await Say("[business 2026 north] draft"));
        Assert.Empty(deliveries);
        Assert.Equal(0, bankReads);
        Assert.Contains("business 2026 north", await Say("cases"));
        authorized = false;
        Assert.DoesNotContain("north", await Say("cases"));
        Assert.Contains("current CEO", await Say("[business 2026 south] filing packet"));
        Assert.DoesNotContain("north", await Say("[personal 2026 north] status"));
        Assert.Empty(documents);
    }

    [Fact]
    public async Task NamedEntityFollowUpsRemainDistinctAndIdempotent()
    {
        platform.RegisterCapability<System.Text.Json.JsonElement, object>(PersonalTodoCapabilities.Claim, (_, _) =>
            throw new PlatformCapabilityException(PersonalTodoCapabilities.Claim, PlatformCapabilityErrorCode.Denied, "Unavailable"));
        await Enter("business 2026 north", "business 2026 south");
        var id = Guid.NewGuid();
        var at = DateTimeOffset.UtcNow.AddDays(8);
        for (int i = 0; i < 2; i++)
            Assert.True((await Host().DeliverEventAsync(AgentAttentionEvents.ReviewDue, new AgentAttentionReviewDueEvent(id, at, at.AddDays(1), "Periodic"), id)).Succeeded);
        Assert.Equal(2, deliveries.Count);
        Assert.Single(deliveries.Values, x => x.Contains("2026 north"));
        Assert.Single(deliveries.Values, x => x.Contains("2026 south"));
    }

    [Theory]
    [InlineData(400000, "4,900.00")]
    [InlineData(400001, "4,850.00")]
    [InlineData(401000, "4,850.00")]
    [InlineData(401001, "4,800.00")]
    [InlineData(500000, "0.00")]
    public async Task FamilyCreditUsesJointPhaseoutAndSeparateDependentCounts(int wages, string expected)
    {
        await Joint(wages);
        await Enter("family 2 1", "family earned 80000", "family confirm");
        Assert.Contains($"line 19 {expected} USD · line 28 0.00 USD", await Say("draft"));
        await Enter("credits 500");
        Assert.Contains("family limit", await Say("questions"));
        Assert.Contains("Estimate withheld", await Say("draft"));
        await Enter("family limit 12000", "family earned 80000", "family confirm");
        Assert.Contains("Schedule 8812", await Say("draft"));
        await Enter("filing separate");
        Assert.DoesNotContain("Estimated balance due", await Say("draft"));
    }

    [Theory]
    [InlineData(2, 2500, "0.00")]
    [InlineData(2, 12500, "1,500.00")]
    [InlineData(2, 30000, "3,400.00")]
    [InlineData(3, 10000, "1,900.00")]
    [InlineData(3, 30000, "4,125.00")]
    public async Task RefundableCreditChecksEarnedIncomeAndThreeChildAlternative(int count, int earned, string expected)
    {
        await Joint(earned);
        await Enter($"family {count} 0", $"family earned {earned}");
        if (count == 3)
        {
            Assert.Contains("family payroll", await Say("questions"));
            await Enter("family payroll 1800 300 200");
        }
        await Enter("family confirm");
        Assert.Contains($"line 19 0.00 USD · line 28 {expected} USD", await Say("draft"));
        await Enter("family 0 1", "family confirm");
        Assert.Contains("line 19 0.00 USD · line 28 0.00", await Say("draft"));
    }

    [Fact]
    public async Task LossesRequireReviewedLimitsAndNewApprovalAfterEditing()
    {
        await Joint();
        await Property("oak");
        await Enter("rental oak rent 6000", "k1 firm primary 1065 -5000 -300 0 0");
        Assert.Contains("rental oak allowed", await Say("questions"));
        Assert.Contains("allowed loss", await Say("rental oak allowed 4001"));
        Assert.Contains("allowed loss", await Say("k1 firm primary confirm"));
        Assert.Contains("Estimate withheld", await Say("draft"));
        await Enter("rental oak allowed 1000", "rental oak confirm", "k1 firm primary losses 2000 100", "k1 firm primary confirm");
        Assert.Contains("Estimate withheld", await Say("draft"));
        await Enter("records checked");
        var draft = await Say("draft");
        Assert.Contains("line 26 -1,000.00 USD · line 32 -2,100.00", draft);
        Assert.Contains("adjusted gross income 116,900.00", draft);
        await Enter("rental oak depreciation 4500");
        Assert.Contains("rental oak allowed", await Say("questions"));
        Assert.Contains("Estimate withheld", await Say("draft"));
    }

    [Theory]
    [InlineData("family 2.1 1")]
    [InlineData("family 0 0")]
    [InlineData("family 123-45-6789 1")]
    [InlineData("partner red 100 200")]
    [InlineData("k1 bad@email primary 1065 1 0 0 1")]
    [InlineData("k1 pine primary 1120s 500 0 0 500")]
    [InlineData("k1 pine spouse 1065 500 0 0 500")]
    [InlineData("k1 pine primary 1065 1 0 0")]
    [InlineData("rental oak costs 16=100 16=10")]
    [InlineData("rental oak costs 12=500")]
    [InlineData("business 2026 123456")]
    public async Task InvalidHouseholdCommandsPreserveCurrentCase(string command)
    {
        await OwnerCase();
        int count = Saved.Count();
        await Say(command);
        Assert.Equal(count, Saved.Count());
    }

    [Fact]
    public async Task SameRecipientCombinesEarningsBeforeCapAndReplacesCorrections()
    {
        await Joint();
        await Enter("k1 first primary 1065 20000 0 0 20000", "k1 first primary confirm",
            "k1 second primary 1065 10000 0 0 10000", "k1 second primary confirm", "sswages 180000",
            "k1 third spouse 1120s 6000 0 0 0", "k1 third spouse confirm");
        var draft = await Say("draft");
        Assert.Contains("primary 1,361.45 USD · spouse 0.00 USD", draft);
        Assert.Contains("line 32 36,000.00", draft);
        await Enter("filing single");
        Assert.Contains("spouse entry", await Say("questions"));
        await Enter("k1 third spouse remove");
        Assert.Contains("line 32 30,000.00", await Say("draft"));
    }
}
