using System.Text.RegularExpressions;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace CSweet.Agent.Finance.TaxPrep.Tests;

public class PublicationTableTests
{
    [Theory]
    [Trait("Category", "PublicSourceSmoke")]
    [InlineData(2025, "https://www.irs.gov/pub/irs-prior/p1040--2025.pdf")]
    [InlineData(2026, "https://www.irs.gov/pub/irs-pdf/p1040.pdf")]
    public async Task VerifyAllOrdinaryTaxTableCells(int year, string url)
    {
        if (Environment.GetEnvironmentVariable("CSWEET_TAX_DEMO") != "1") return;
        using var http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false });
        using var pdf = PdfDocument.Open(await http.GetByteArrayAsync(url));
        var heading = ContentOrderTextExtractor.GetText(pdf.GetPage(1));
        Assert.Matches($@"{year}\s+Returns", heading);
        var columns = new[] { "single", "joint", "separate", "head of household" }.Select(s => ReturnFile.Rules(year, s).Edges).ToArray();
        var intervals = new Dictionary<int, int>();
        foreach (var page in pdf.GetPages().Skip(1).Take(12))
        {
            var text = ContentOrderTextExtractor.GetText(page).Replace(",", "");
            // Skip the introductory example, which is printed in column order.
            if (page.Number == 2) text = text[Regex.Match(text, @"\b0\s+5\s+0\s+0\s+0\s+0\b").Index..];
            foreach (Match row in Regex.Matches(text, @"(?<!\d)(?=(\d{1,5})\s+(\d{1,6})\s+(\d+)\s+(\d+)\s+(\d+)\s+(\d+)(?!\d))"))
            {
                var start = int.Parse(row.Groups[1].Value);
                var end = int.Parse(row.Groups[2].Value);
                if (end != start + (start switch { 0 => 5, 5 or 15 => 10, < 3000 => 25, _ => 50 }) || start >= 25 && start % 25 != 0) continue;
                if (int.Parse(row.Groups[3].Value) > end) continue;
                for (int i = 0; i < 4; i++)
                {
                    decimal expected = decimal.Parse(row.Groups[i + 3].Value);
                    decimal actual = ReturnFile.OrdinaryTax(start, columns[i], year);
                    Assert.True(actual == expected, $"{year} {start}–{end} col {i} · table {expected}, got {actual}");
                }
                intervals.TryAdd(start, end);
            }
        }
        int next = 0;
        while (intervals.TryGetValue(next, out int upper)) next = upper;
        Assert.True(next == 100000, $"First missing interval {next}, found {intervals.Count} rows");
    }
}
