namespace CSweet.Agent.Finance.TaxPrep.Tests;

public partial class IntakeTests
{
    [Fact]
    public async Task FilingOptionsKeepWageReviewPrivateAndLeaveNoDeliveryEffects()
    {
        await Enter("personal 2026", "states PA CA", "filing single");
        await Propose(Boxes(), 'A');
        Assert.Contains("Resolve outstanding wage", await Say("[personal 2026] filing options"));
        await Enter("confirm w2");
        var before = Saved.Count();
        var turn = Guid.NewGuid();
        string guide = await Say("[personal 2026] filing options", turn);
        Assert.Equal(guide, await Say("[personal 2026] filing options", turn));
        Assert.Contains("1 confirmed W-2", guide);
        Assert.Contains("private partners", guide);
        Assert.Contains("Free File Fillable Forms", guide);
        Assert.Contains("PA authority", guide);
        Assert.Contains("CA authority", guide);
        Assert.DoesNotContain("60,000", guide);
        Assert.DoesNotContain("60000", guide);
        var pa = await Say("filing options PA");
        Assert.Contains("PA authority", pa);
        Assert.DoesNotContain("CA authority", pa);
        Assert.DoesNotContain("Free File", pa);
        Assert.Contains("Choose US", await Say("filing options XXX"));
        Assert.Equal(before, Saved.Count());
        Assert.Empty(documents);
        Assert.Empty(deliveries);
        Assert.Equal(0, downloads);
        Assert.Equal(0, bankReads);
        isPrivate = false;
        Assert.DoesNotContain("PA authority", await Say("filing options"));
    }

    [Theory]
    [InlineData("sole proprietor", "Schedule C", true)]
    [InlineData("partnership", "1065", false)]
    [InlineData("s corp", "1120-S", false)]
    [InlineData("c corp", "1120", false)]
    public async Task FilingOptionsUseActualEntityAndCheckAuthorityAfterRestart(string kind, string expected, bool individual)
    {
        await Enter("business 2026");
        Assert.Contains("classification", await Say("filing options"));
        await Enter("entity " + kind, "states GU");
        var before = Saved.Count();
        string reply = await Say("[business 2026] filing options");
        Assert.Contains(expected, reply);
        Assert.Contains("territory guidance", reply);
        Assert.Equal(individual, reply.Contains("Free File Fillable Forms"));
        Assert.Equal(!individual, reply.Contains("electronic filing requirements"));
        Assert.Equal(kind is "partnership" or "s corp", reply.Contains("Schedule K-1"));
        authorized = false;
        Assert.Contains("current CEO", await Say("[business 2026] filing options"));
        Assert.Equal(before, Saved.Count());
        Assert.Equal(0, downloads);
    }

    [Fact]
    public async Task FilingOptionsNeverAdvertiseCurrentOffersForOlderYears()
    {
        await Enter("personal 2023", "states none");
        string reply = await Say("[personal 2023] filing options US");
        Assert.Contains("Prior-year return", reply);
        Assert.DoesNotContain("Free File", reply);
        Assert.Contains("if paper filing is permitted", reply);
        Assert.Contains("Nothing has been signed", reply);
    }
}
