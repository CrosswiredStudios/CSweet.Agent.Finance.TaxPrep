using System.Text;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    // A partner's outside basis is independent of item L. Only the current
    // deduction consumes basis. Prior PALs already passed that test.
    public sealed record CashBasis(decimal Federal, decimal California, decimal Contributions, decimal Distributions)
    {
        internal decimal Available => Federal + Contributions - Distributions;
        internal decimal Admitted(decimal loss) => Math.Min(loss, Available);
        internal string? Issue => Federal != California
            ? "Federal and California outside basis differ. Review both returns separately."
            : Available < 0 ? "Cash exceeds available basis. Review distribution gain separately."
            : Available > 99999999 ? "Review outside basis separately for this amount." : null;
    }

    private const string BasisHelp = "For a continuing passive partnership with only a whole-dollar box 1 loss, use “k1 ALIAS PERSON basis FEDERAL CA IN OUT passive”. Verify beginning outside basis separately for each return, cash contributions before withdrawals and cash distributions. All investment must be at risk. No debt, other basis changes, prior basis or at-risk carryovers, other items or ownership changes. Do not use item L as outside basis. Use “k1 ALIAS PERSON basis clear” to remove this worksheet.";
    private static bool BasisCandidate(Interest k) => k.Form == "1065" && k.Ordinary < 0 &&
        k.Ordinary == Dollars(k.Ordinary) && k.Rental == 0 && k.Guaranteed == 0 && k.Earnings == 0;
    private static bool BasisReviewed(Interest k) => BasisCandidate(k) && k.Basis is { Issue: null } &&
        k.OrdinaryTreatment == "passive" && k.AllowedOrdinary == 0;

    private static string DescribeBasis(Interest k)
    {
        var b = k.Basis!;
        if (b.Issue != null) return b.Issue;
        var admitted = b.Admitted(-k.Ordinary);
        return $"Box 1 loss {Money(-k.Ordinary)} · available outside basis {Money(b.Available)} · current loss entering passive review {Money(admitted)} · basis suspended {Money(-k.Ordinary - admitted)} · closing outside basis {Money(b.Available - admitted)}.";
    }

    private string? SetBasis(string[] words, Interest k)
    {
        if (Year != 2025 || Interview == null || !BasisCandidate(k)) return BasisHelp;
        CashBasis? next = null;
        if (words is not [_, _, _, _, "clear"])
        {
            if (words is not [_, _, _, _, _, _, _, _, "passive"]) return BasisHelp;
            var amounts = new decimal[4];
            for (int i = 0; i < amounts.Length; i++)
                if (!Amount(words[4 + i], out amounts[i]) || amounts[i] != Dollars(amounts[i])) return BasisHelp;
            next = new(amounts[0], amounts[1], amounts[2], amounts[3]);
        }
        if (PassiveReview != null) ClearComputedLosses();
        k.Basis = next;
        // The combined, confirmed passive result goes to Released once only.
        // Never retain an earlier manual deduction alongside it.
        k.AllowedOrdinary = next == null ? null : 0;
        k.AllowedRental = k.Released = null;
        k.OrdinaryTreatment = k.RentalTreatment = next == null ? "" : "passive";
        k.Confirmed = false;
        return null;
    }

    private bool HasPartnerLoss => Interests.Values.Any(x => x.Basis != null && x.PassiveCurrent < 0);
    private void WriteBasisRows(StringBuilder output)
    {
        if (!Interests.Values.Any(x => x.Basis != null)) return;
        output.Append("|basis=").Append(string.Join(',', Interests.OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => p.Value.Basis is { } b
                ? FormattableString.Invariant($"{p.Key.Replace(' ', ':')}:{-p.Value.Ordinary:0}:{b.Federal:0}:{b.California:0}:{b.Contributions:0}:{b.Distributions:0}")
                : "0")));
    }
}
