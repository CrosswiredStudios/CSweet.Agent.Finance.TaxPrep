using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    internal bool HasReturnEdition => Year is 2025 or 2026;
    private string IrsForm(string id) => Year == 2025
        ? $"https://www.irs.gov/pub/irs-prior/{id}--2025.pdf" : $"https://www.irs.gov/pub/irs-pdf/{id}.pdf";

    // Publication 1040 uses irregular, upper-exclusive intervals. The marginal
    // bracket computation is reserved for the worksheet at $100,000 and above.
    private static readonly Lazy<int[][]> Federal2025 = new(() =>
    {
        using var reader = new StreamReader(typeof(ReturnFile).Assembly.GetManifestResourceStream(
            "CSweet.Agent.Finance.TaxPrep.FederalTable2025.csv")!);
        string csv = reader.ReadToEnd().ReplaceLineEndings("\n");
        if (Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(csv))) != TaxEdition.For(2025).FederalTableSha256)
            throw new InvalidDataException("Unexpected IRS tax table.");
        var rows = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(row => row.Split(',').Select(c => int.Parse(c, CultureInfo.InvariantCulture)).ToArray()).ToArray();
        if (rows.Length != 2062 || rows.Any(x => x.Length != 5) || rows[^1][0] != 100000)
            throw new InvalidDataException("Missing IRS tax table rows.");
        return rows;
    });

    internal static decimal TableTax2025(decimal taxable, string filing)
    {
        if (taxable is < 0 or >= 100000) throw new ArgumentOutOfRangeException(nameof(taxable));
        int column = filing switch
        {
            "single" => 1, "joint" or "surviving spouse" => 2, "separate" => 3, "head of household" => 4,
            _ => throw new ArgumentException("Check filing status.")
        };
        return Federal2025.Value.First(row => taxable < row[0])[column];
    }

    private decimal RegularTax(decimal taxable, decimal[] brackets) => Year == 2025 && taxable < 100000
        ? TableTax2025(taxable, Filing) : Cents(OrdinaryTax(taxable, brackets, Year));
}
