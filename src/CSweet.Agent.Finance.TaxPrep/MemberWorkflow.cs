// The approved member projection is independent of the numeric tables. Adding a
// workflow does not change the fingerprint of previously reviewed tax numbers.
using System.Collections.Frozen;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed record MemberWorkflow(int Year, int RulesRevision, string Projection, string? Qbi)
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
                row.Projection != "ca-ordinary-1065" || row.Qbi is not (null or "single-business-per-filer" or "gross-income-by-filer") ||
                !result.TryAdd(row.Year, row))
                throw new InvalidDataException("Check the approved member workflow and tax rule revision.");
        }
        return result.ToFrozenDictionary();
    }

    internal static MemberWorkflow? For(int year) => Approved.Value.GetValueOrDefault(year);
}
