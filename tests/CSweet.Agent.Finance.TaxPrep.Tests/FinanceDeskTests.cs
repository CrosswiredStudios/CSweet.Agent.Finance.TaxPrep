using CSweet.Agent.SDK;
using System.Text.Json;

namespace CSweet.Agent.Finance.TaxPrep.Tests;

public partial class IntakeTests
{
    [Fact]
    public async Task FinanceDeskConfirmsWagesInTheSelectedCaseAcrossRestart()
    {
        Vision(Boxes());
        var id = Guid.NewGuid();
        Assert.Contains("box 1 60,000.00", await Say("[personal 2026] read w2", id, [Image(id)]));
        await Enter("[business 2026] entity c corp", "[personal 2025] wages 91");
        var confirm = Guid.NewGuid();
        await Say("[personal 2026] confirm w2", confirm);
        await Say("[personal 2026] confirm w2", confirm);
        Assert.Single(Case("personal-2026").GetProperty("confirmedW2").EnumerateArray());
        Assert.Equal(60000, Case("personal-2026").GetProperty("amounts").GetProperty("wages").GetDecimal());
        Assert.Equal(91, Case("personal-2025").GetProperty("amounts").GetProperty("wages").GetDecimal());
        Assert.Empty(Case("business-2026").GetProperty("amounts").EnumerateObject());
        var before = Checkpoint.GetRawText();
        await Say("[personal 2026] business 2025");
        await Say("[business 2099] entity c corp");
        Assert.Equal(before, Checkpoint.GetRawText());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FinanceDeskReviewsOnlyTheBoundPostingWithoutChangingTaxFigures(bool current)
    {
        await Enter("personal 2026", "wages 300");
        var before = Checkpoint.GetRawText();
        var revision = current ? chat : Guid.NewGuid();
        var turn = Guid.NewGuid();
        var reference = new string('A', 64);
        platform.RegisterCapability<JsonElement, object>(PlatformCapabilities.FinanceProfileRead, (request, ct) =>
        {
            Assert.Equal(turn, request.GetProperty("personalTurnId").GetGuid());
            Assert.Equal(revision, request.GetProperty("revision").GetGuid());
            return Task.FromResult(Snapshot([new Posting(reference, "a", Jan, -38, "Dental clinic"),
                new Posting("other", "a", Jan, -41, "Charity donation")], null));
        });
        var text = await Say($"[personal 2026] review posting {revision:N} {reference}", turn);
        if (current)
        {
            Assert.Contains("Medical", text);
            Assert.Contains("-38.00 USD", text);
        }
        else Assert.Contains("withheld", text);
        Assert.DoesNotContain("41.00", text);
        Assert.Equal(before, Checkpoint.GetRawText());
    }
}
