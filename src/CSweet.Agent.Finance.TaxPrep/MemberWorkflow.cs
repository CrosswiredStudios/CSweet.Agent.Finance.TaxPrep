// The approved member projection is independent of the numeric tables. Adding a
// workflow does not change the fingerprint of previously reviewed tax numbers.
using System.Collections.Frozen;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed record CashDistributionRules(string Method, string Instructions)
{
    // Store and transmit the original box 19 code so reviewed records survive
    // upgrades. The facts are independent of guaranteed pay and participation.
    internal string? Code(string answer) => answer switch
    {
        "services" or "f" => "f",
        "no-services" or "a" => "a",
        "none" => "none",
        _ => null
    };
}

internal sealed record RentalQbiRules(string Method, int RentalLimit, int RowLimit, string Instructions);

internal sealed record MemberWorkflow(int Year, int RulesRevision, string Projection, string? Qbi, RentalQbiRules? RentalQbi = null,
    string? Agreement = null, CashDistributionRules? CashDistributions = null)
{
    private static readonly Lazy<FrozenDictionary<int, MemberWorkflow>> Approved = new(() =>
    {
        using var input = typeof(MemberWorkflow).Assembly.GetManifestResourceStream("MemberWorkflows.json")!;
        return Read(input);
    });

    internal static FrozenDictionary<int, MemberWorkflow> Read(Stream input)
    {
        var rows = JsonSerializer.Deserialize<MemberWorkflow[]>(input, new JsonSerializerOptions
        {
            AllowDuplicateProperties = false, RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
        }) ?? throw new InvalidDataException("Missing member workflows.");
        var result = new Dictionary<int, MemberWorkflow>();
        foreach (var row in rows)
        {
            if (row == null || !TaxEdition.Years.Contains(row.Year) ||
                row.RulesRevision != TaxEdition.For(row.Year).Revision ||
                !TaxEdition.For(row.Year).SupportsSimplifiedQbi ||
                row.Agreement is not (null or "fixed-cash-full-se") ||
                row.CashDistributions is { } cash && (cash.Method != "partner-services-v1" ||
                    cash.Instructions != $"https://www.irs.gov/pub/irs-prior/i1065--{row.Year}.pdf#page=50") ||
                row.Projection != "ca-ordinary-1065" || row.Qbi is not (null or "single-business-per-filer" or "gross-income-by-filer") ||
                row.RentalQbi is { } rental && (rental.Method != "direct-162-current-year" ||
                    rental.RentalLimit is < 1 or > 3 || rental.RowLimit is < 1 or > 5 ||
                    rental.Instructions != $"https://www.irs.gov/pub/irs-prior/i8995--{row.Year}.pdf") ||
                !result.TryAdd(row.Year, row))
                throw new InvalidDataException("Check the approved member workflow and tax rule revision.");
        }
        return result.ToFrozenDictionary();
    }

    internal static MemberWorkflow? For(int year) => Approved.Value.GetValueOrDefault(year);
}
