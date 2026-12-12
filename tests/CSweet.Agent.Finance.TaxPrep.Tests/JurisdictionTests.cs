namespace CSweet.Agent.Finance.TaxPrep.Tests;

public partial class IntakeTests
{
    public static IEnumerable<object[]> Places() => States().Concat(
        "AS GU MP PR VI".Split(' ').Select(c => new object[] { c }));

    [Theory]
    [MemberData(nameof(Places))]
    public async Task Calendar2026RoutesBothTracksAndNeverInventsSettlement(string code)
    {
        foreach (var business in new[] { false, true })
        {
            foreach (var line in new[]{ business?"business 2026":"personal 2026", "states "+code,
                business?"entity c corp":"filing single", $"state {code} "+(business?"nexus":"resident"),
                $"state {code} base 120000", $"state {code} paid 7000" }) await Say(line);
            if (business && code == "NJ") await Say("state NJ entire 120000");
            string draft = await Say("draft");
            Assert.Contains($"[2026 {code} reference](https://", draft);
            Assert.Contains("settlement pending", draft);
            Assert.DoesNotContain("overpayment", draft);
            if ("AS GU MP PR VI".Split(' ').Contains(code)) Assert.Contains("territory", draft);
            else if ((business ? "NV OH SD TX WA WY" : "AK FL NH NV SD TN TX WA WY").Split(' ').Contains(code))
                Assert.Contains("No general", draft);
            else Assert.Contains((business ? "general C corporation" : "single") + " rate check · ", draft);
            await Say($"state {code} tax 6900");
            Assert.Contains("overpayment 100.00", await Say("draft"));
        }
    }
}
