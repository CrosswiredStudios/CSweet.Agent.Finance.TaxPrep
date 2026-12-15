using CSweet.TaxEngine.Calculations;
using System.Text.Json.Serialization;
using System.Text;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    // A partner's outside basis is independent of item L. Only the current
    // deduction consumes basis. Prior PALs already passed that test.
    public sealed record CashBasis(decimal Federal, decimal California, decimal Contributions, decimal Distributions)
    {
        // A previously rejected pair must stay unconfirmed on upgrade.
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Separate { get; init; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Nonpassive { get; init; }
        internal bool Covers(decimal loss) => Issue == null &&
            Math.Min(Federal, California) + Contributions - Distributions >= loss;
        internal PartnerLossAdjustment StateLimit(decimal loss, decimal annual) =>
            PartnerLossAdjustment.Calculate(loss, California, Contributions, Distributions, annual)
                ?? throw new InvalidDataException();
        internal decimal CaliforniaCurrent(decimal loss, decimal annual)
        {
            var state = StateLimit(loss, annual);
            return state.Income - state.Limit.Admitted;
        }
        internal PartnerLossLimit Limit(decimal loss) =>
            PartnerLossLimit.Calculate(loss, Federal, Contributions, Distributions)
                ?? throw new InvalidDataException();
        internal string? Issue => Federal != California && !Separate
            ? "Federal and California outside basis differ. Verify each record and enter both again with “passive separate” or “nonpassive separate” for a full-year California resident."
            : Math.Min(Federal, California) + Contributions < Distributions
                ? "Cash exceeds available basis. Review distribution gain separately."
            : Math.Max(Federal, California) + Contributions - Distributions > 99999999
                ? "Review outside basis separately for this amount." : null;
    }

    private bool DifferentBasis => Interests.Values.Any(x => x.Basis is { } b && (b.Federal != b.California || x.AnnualTaxShare > 0));
    private bool CaliforniaBasisCase => Year == 2025 && States.Count == 1 &&
        States.TryGetValue("CA", out var ca) && ca.Scope == "resident";

    private const string BasisHelp = "For a continuing passive partnership with only a whole-dollar box 1 loss, use “k1 ALIAS PERSON basis FEDERAL CA IN OUT passive”. For a verified nonpassive trade use “nonpassive” in place of “passive”. Check material participation, no prior losses, full basis and at-risk coverage in both jurisdictions, and a verified self-employment share of zero or the full loss. For different opening balances on a full-year California-only return, check the original records for both and end with “passive separate” or “nonpassive separate”. Verify beginning outside basis separately for each return, cash contributions before withdrawals and cash distributions. All investment must be at risk. Check the California annual tax on line 18c separately with “k1 ALIAS PERSON caannual AMOUNT”. No debt, other basis changes, prior basis or at-risk carryovers, other items or ownership changes. Do not use item L as outside basis. Use “k1 ALIAS PERSON basis clear” to remove this worksheet.";
    private static bool BasisCandidate(Interest k) => k.Form == "1065" && k.Ordinary < 0 &&
        k.Ordinary == Dollars(k.Ordinary) && k.Rental == 0 && k.Guaranteed == 0 &&
        (k.Earnings == 0 || k.Earnings == k.Ordinary);
    private static bool BasisReviewed(Interest k) => BasisCandidate(k) && k.Basis is { Issue: null } b &&
        (b.Nonpassive ? k.OrdinaryTreatment == "nonpassive" && k.AllowedOrdinary == -k.Ordinary &&
            k.Prior == null && b.Covers(-k.Ordinary) :
            k.Earnings == 0 && k.OrdinaryTreatment == "passive" && k.AllowedOrdinary == 0);

    private static string DescribeBasis(Interest k)
    {
        var b = k.Basis!;
        if (b.Issue != null) return b.Issue;
        string treatment = b.Nonpassive ? "nonpassive deduction" : "current loss entering passive review";
        string Summary(PartnerLossLimit limit) =>
            $"available outside basis {Money(limit.Available)} · {treatment} {Money(limit.Admitted)} · basis suspended {Money(limit.Held)} · closing outside basis {Money(limit.Closing)}.";
        var loss = -k.Ordinary;
        var prefix = $"Box 1 loss {Money(loss)} · ";
        if (b.Federal == b.California && k.AnnualTaxShare == 0) return prefix + Summary(b.Limit(loss));
        var state = b.StateLimit(loss, k.AnnualTaxShare);
        var adjustment = k.AnnualTaxShare == 0 ? "" :
            $"line 1 {Money(k.Ordinary + k.AnnualTaxShare)} · line 18c {Money(k.AnnualTaxShare)} · basis used by expense {Money(state.ExpenseApplied)} · excess nondeductible expense {Money(state.ExpenseExcess)} · ";
        return prefix + "Federal " + Summary(b.Limit(loss)) + " California " + adjustment + Summary(state.Limit);
    }

    private string? SetBasis(string[] words, Interest k)
    {
        if (Year != 2025 || Interview == null || !BasisCandidate(k)) return BasisHelp;
        CashBasis? next = null;
        if (words is not [_, _, _, _, "clear"])
        {
            bool separate = words is [_, _, _, _, _, _, _, _, _, "separate"];
            if ((!separate && words.Length != 9) || words[8] is not ("passive" or "nonpassive")) return BasisHelp;
            bool active = words[8] == "nonpassive";
            if (!active && k.Earnings != 0) return "The passive worksheet requires verified zero box 14 code A. Check participation independently.";
            var amounts = new decimal[4];
            for (int i = 0; i < amounts.Length; i++)
                if (!Amount(words[4 + i], out amounts[i]) || amounts[i] != Dollars(amounts[i])) return BasisHelp;
            if (separate && (!CaliforniaBasisCase || amounts[0] == amounts[1])) return BasisHelp;
            next = new(amounts[0], amounts[1], amounts[2], amounts[3]) { Separate = separate, Nonpassive = active };
            if (active && (!next.Covers(-k.Ordinary) || k.Prior != null))
                return "A nonpassive loss requires sufficient federal and California basis for the full loss, full at-risk coverage and no prior suspensions. Review other cases separately.";
        }
        if (PassiveReview != null) ClearComputedLosses();
        k.Basis = next;
        // A reviewed nonpassive loss goes directly to column (i). Passive
        // amounts are carried only by Released after the combined review.
        k.AllowedOrdinary = next == null ? null : next.Nonpassive ? -k.Ordinary : 0;
        k.AllowedRental = k.Released = null;
        k.RentalTreatment = next == null ? "" : "passive";
        k.OrdinaryTreatment = next?.Nonpassive == true ? "nonpassive" : k.RentalTreatment;
        k.Confirmed = false;
        return null;
    }

    private bool HasPartnerLoss => Interests.Values.Any(x => x.Basis is { Nonpassive: false } && (x.PassiveCurrent < 0 || x.StatePassiveCurrent < 0));
    private void WriteBasisRows(StringBuilder output)
    {
        if (!Interests.Values.Any(x => x.Basis != null)) return;
        static string StateResult(Interest k, CashBasis b)
        {
            if (b.Federal == b.California && k.AnnualTaxShare == 0) return "";
            var calculation = b.StateLimit(-k.Ordinary, k.AnnualTaxShare);
            var state = calculation.Limit;
            var expense = k.AnnualTaxShare == 0 ? "" :
                FormattableString.Invariant($":{k.AnnualTaxShare:0}:{calculation.ExpenseExcess:0}");
            return FormattableString.Invariant($":{state.Admitted:0}:{state.Held:0}:{state.Closing:0}") + expense;
        }
        output.Append("|basis=").Append(string.Join(',', Interests.OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => p.Value.Basis is { } b
                ? FormattableString.Invariant($"{p.Key.Replace(' ', ':')}:{-p.Value.Ordinary:0}:{b.Federal:0}:{b.California:0}:{b.Contributions:0}:{b.Distributions:0}") + StateResult(p.Value, b) + (b.Nonpassive ? ":active" : "")
                : "0")));
    }
}
