using System.Security.Cryptography;
using System.Text.Json;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    private sealed record RentalRow(string Alias, decimal Net, decimal Amount);

    private const string RentalScope = "Use 162 only for a separately reviewed US section 162 rental business with regular, continuous operations for profit. Use no for a rental you verified is outside QBI. Ownership alone does not qualify. Review eligibility separately if uncertain. This path excludes aggregation, common-control treatment, the rental safe harbor, prior suspended losses and additional adjustments.";

    private RentalRow[]? RentalRows()
    {
        if (MemberWorkflow.For(Year)?.RentalQbi is not { } rules || Activities.Count == 0 ||
            Activities.Count > rules.RentalLimit || Interests.Count >= rules.RowLimit ||
            HasTrade || HasPriorPassive || Income("profit") != 0 || Income("other") != 0 || Income("adjustments") != 0 ||
            BeforeQbi() is not decimal before || !InRange(before) ||
            Interests.Count > 0 && MemberIncomes() == null ||
            Activities.Values.Any(a => a.Net(true) < 0) && (PlanLosses() is not { } plan || !Applied(plan))) return null;

        var result = new List<RentalRow>();
        foreach (var (key, a) in Activities.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            if (!a.Confirmed || !a.Eligible(true) || a.Prior != null || !CheckBuilding(a) ||
                UnallocatedImprovements(a) || a.Costs.Values.Sum() != a.Value("expenses") ||
                a.Lines.Values.Concat(a.Costs.Values).Any(n => n != Dollars(n)) ||
                a.Loss == 0 && a.AllowedLoss.GetValueOrDefault() != 0 ||
                a.Carry(true) != Dollars(a.Carry(true))) return null;
            result.Add(new(key["rental ".Length..], a.Net(true), a.Carry(true)));
        }
        return result.ToArray();
    }

    private string RentalPrompt()
    {
        if (RentalRows() is not { } rows) return "";
        var rules = MemberWorkflow.For(Year)!.RentalQbi!;
        return "Rental choices · " + string.Join(' ', rows.Select(r => r.Alias)) +
            "\nTo include qualifying rentals alongside any imported Statements A, use “qbi rentals 0 " +
            string.Join(' ', rows.Select(r => r.Alias + ":162")) +
            "”. Replace zero with the prior QBI loss. Choose :162 or :no for each rental. " +
            RentalScope + $" Up to {rules.RowLimit} rows. [Form 8995 instructions]({rules.Instructions})\n";
    }

    private QbiReview? RentalProposal(decimal priorLoss, string[] decisions)
    {
        if (priorLoss < 0 || priorLoss != Dollars(priorLoss) || RentalRows() is not { } rentals ||
            decisions.Length != rentals.Length) return null;
        MemberIncome[]? members = Interests.Count == 0 ? [] : MemberIncomes();
        if (members == null) return null;
        var amounts = members.Select(r => r.Qualified).ToList();
        foreach (var (i, rental) in rentals.Index())
        {
            if (decisions[i] == rental.Alias + ":162") amounts.Add(rental.Amount);
            else if (decisions[i] != rental.Alias + ":no") return null;
        }
        var rules = MemberWorkflow.For(Year)!.RentalQbi!;
        if (amounts.Count == members.Length || amounts.Count > rules.RowLimit) return null;
        string review = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Edition.Fingerprint, rules, priorLoss, members, rentals, decisions,
            sources = members.Select(r => Interests[r.Key].Link!.Digest),
            before = BeforeQbi(), Filing
        })))[..12];
        return new("simplified", priorLoss, amounts.ToArray(), false, members.Select(r => r.Key).ToArray(),
            AllocationReview(members, priorLoss), decisions, review);
    }

    private bool CurrentRentalAmounts(QbiReview proposal) =>
        proposal.RentalChoices is { } choices && proposal.MemberKeys is { } keys &&
        RentalProposal(proposal.PriorLoss, choices) is { } current &&
        current.RentalReview == proposal.RentalReview && current.AllocationReview == proposal.AllocationReview &&
        current.MemberKeys!.SequenceEqual(keys) && current.Businesses.SequenceEqual(proposal.Businesses);

    private string RentalBreakdown(QbiReview review)
    {
        if (review.RentalChoices is not { } choices || RentalRows() is not { } rentals) return "";
        var row = review.MemberKeys!.Length;
        return string.Join("\n", rentals.Select((r, i) =>
        {
            var prefix = $"Rental {r.Alias} · Schedule E line 21 {Money(r.Net)}";
            if (choices[i].EndsWith(":no", StringComparison.Ordinal)) return prefix + " · excluded by your choice.";
            var loss = r.Net < 0 ? $" · line 22 allowed {Money(-r.Amount)} · suspended {Money(r.Amount - r.Net)}" : "";
            return prefix + loss + $" · section 162 · row {++row} · {Money(r.Amount)}.";
        })) + "\n" + RentalScope + " Keep separate records for suspended amounts. Verify each choice and the full net amounts before confirming.\n";
    }
}
