using CSweet.Agent.SDK;
using System.Text.Json;

namespace CSweet.Agent.Finance.TaxPrep.Tests;

public partial class IntakeTests
{
    [Fact]
    public async Task LeapYearStatementIncludesFebruary29AndDecember31()
    {
        await Enter("personal 2024");
        var start = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var rows = Enumerable.Range(0, 366).Select(i => new Posting(i.ToString(), "a", start.AddDays(i), -1,
            i is 59 or 365 ? "dental" : "other")).ToArray();
        platform.RegisterCapability<JsonElement, object>(PlatformCapabilities.FinanceProfileRead, (request, ct) =>
        {
            Assert.Equal(2024, request.GetProperty("year").GetInt32());
            int offset = request.GetProperty("offset").GetInt32();
            return Task.FromResult<object>(new
            {
                status = "Imported",
                revision = chat,
                since = start,
                syncedAt = start.AddYears(1),
                accounts = new[] { new { key = "a", currency = "USD" } },
                entries = rows.Skip(offset).Take(100),
                nextOffset = offset + 100 < 366 ? (int?)(offset + 100) : null
            });
        });
        var text = await Say("review bank");
        Assert.Contains("366 posted", text);
        Assert.Contains("2024-02-29", text);
        Assert.Contains("2024-12-31", text);
        Assert.Contains("2 possible deductions", text);
        Assert.DoesNotContain("Months with no", text);
    }

    [Fact]
    public async Task PersonalReviewBindsToThisTurnScansEveryMonthAndKeepsSuggestionsOutOfTaxFigures()
    {
        await Enter("personal 2026", "wages 55000", "itemized 500");
        var before = Checkpoint.GetRawText();
        Assert.Contains("/personal-bank", await Say("bank"));
        Assert.Empty(Calls(PlatformCapabilities.FinanceProfileRead));
        Guid turn = Guid.NewGuid();
        var data = Enumerable.Range(0, 365).Select(i => new Posting("r" + i, "a", Jan.AddDays(i), -22,
            i switch
            {
                0 => "DENTAL CLINIC 99999999",
                50 => "Transfer to clinic",
                51 => "Mortgage principal",
                95 => "Charity donation",
                142 => "STUDENT LOAN",
                299 => "Property management",
                364 => "County property tax",
                _ => "unclassified"
            })).Append(new("credit", "a", Jan, 1200, "Donation")).ToArray();
        platform.RegisterCapability<JsonElement, object>(PlatformCapabilities.FinanceProfileRead, (request, ct) =>
        {
            Assert.Equal(turn, request.GetProperty("personalTurnId").GetGuid());
            Assert.False(request.TryGetProperty("bankActivity", out _));
            Assert.False(request.TryGetProperty("owner", out _));
            Assert.Equal(2026, request.GetProperty("year").GetInt32());
            int offset = request.GetProperty("offset").GetInt32();
            if (offset > 0) Assert.Equal(chat, request.GetProperty("revision").GetGuid());
            return Task.FromResult(Snapshot(data.Skip(offset).Take(100).ToArray(), offset < 300 ? offset + 100 : null));
        });
        var result = await Say("review bank", turn);
        Assert.Equal(4, Calls(PlatformCapabilities.FinanceProfileRead).Count());
        Assert.Contains("5 possible deductions", result);
        Assert.Contains("Medical", result);
        Assert.Contains("Charity", result);
        Assert.Contains("1098-E", result);
        Assert.Contains("Rental", result);
        Assert.Contains("2026-12-31", result);
        Assert.DoesNotContain("99999999", result);
        Assert.DoesNotContain("Transfer to clinic", result);
        Assert.DoesNotContain("Mortgage principal", result);
        Assert.DoesNotContain("Months with no", result);
        Assert.Equal(before, Checkpoint.GetRawText());
        Assert.Empty(Calls(PlatformCapabilities.LlmChatStream));
        Assert.Empty(Calls(CommunicationCapabilities.MessageSend));
        Assert.Empty(documents);
    }

    [Fact]
    public async Task BankSuggestionPagesReauthorizeAndNeverPresentMissingMonthsAsComplete()
    {
        await Enter("personal 2026");
        bool granted = true;
        var lines = Enumerable.Range(0, 21).Select(i => new Posting("k" + i, "a", Jan.AddDays(i), -19, "tuition")).ToArray();
        platform.RegisterCapability<JsonElement, object>(PlatformCapabilities.FinanceProfileRead, (r, _) => Task.FromResult(
            granted ? Snapshot(lines, until: Jan.AddMonths(1)) : Snapshot([], revision: Guid.Empty)));
        var page1 = await Say("review bank");
        Assert.Contains("partial evidence", page1);
        Assert.Contains("Months with no posted activity", page1);
        Assert.Contains("review bank 2", page1);
        Assert.DoesNotContain("2026-01-21", page1);
        Assert.Contains("2026-01-21", await Say("review bank 2"));
        granted = false;
        var denied = await Say("review bank 2");
        Assert.Contains("/personal-bank", denied);
        Assert.DoesNotContain("tuition", denied);
        Assert.DoesNotContain("tuition", Checkpoint.GetRawText());
    }

    [Fact]
    public async Task BusinessReviewUsesOnlyCompanyGrantAndRequestsSubstantiation()
    {
        BankPages((_, _) => Snapshot([new("s","a",Jan,-14,"Software hosting"),
            new("r","a",Jan,-19,"restaurant"),new("e","a",Jan,-44,"medical clinic")]));
        await Enter("business 2026", "entity partnership", "expenses 500");
        var response = await Say("review bank");
        Assert.Contains("2 possible deductions", response);
        Assert.Contains("verify purpose", response);
        Assert.Contains("Travel or meals", response);
        Assert.DoesNotContain("medical clinic", response);
        Assert.All(Calls(PlatformCapabilities.FinanceProfileRead), c => Assert.False(c.Arguments.TryGetProperty("personalTurnId", out _)));
        Assert.Equal(500, Case("business-2026").GetProperty("amounts").GetProperty("expenses").GetInt32());
        reviewer = false;
        Assert.Contains("CEO must grant", await Say("review bank"));
        Assert.Equal(1, bankReads);
    }
}
