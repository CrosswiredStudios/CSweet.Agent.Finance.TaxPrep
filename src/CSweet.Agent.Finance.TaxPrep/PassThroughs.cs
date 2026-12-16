using System.Text;
using System.Text.RegularExpressions;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    internal static bool ValidAlias(string name) => Regex.IsMatch(name, @"^[a-z][a-z-]{0,19}$");
    private static bool Signed(string input, out decimal n)
    {
        bool negative = input.StartsWith('-');
        if (!Amount(negative ? input[1..] : input, out n)) return false;
        if (negative) n = -n;
        return true;
    }

    public sealed record Allocation(decimal Ordinary, decimal Guaranteed)
    {
        public decimal? Services { get; init; }
        public MemberCapital? Capital { get; init; }
        public MemberClosing? Closing { get; init; }
        public MemberTerms? Terms { get; init; }
        public Section199A? Statement { get; init; }
        public MemberEarnings? SelfEmployment { get; init; }
    }
    public Dictionary<string, Allocation> Partners { get; set; } = [];
    private const int MaxPartners = 32, MaxInterests = 24;
    private bool TrackPartners => HasReturnEdition && Business && Form == "1065" &&
        (Interview != null || Alias != "" || Partners.Count > 0 || DeductionLines.Count > 0 || Amounts.ContainsKey("guaranteed"));
    private decimal PartnershipResult => Amounts.GetValueOrDefault("receipts") - Amounts.GetValueOrDefault("returns") -
        Amounts.GetValueOrDefault("cogs") + Amounts.GetValueOrDefault("other") -
        Amounts.GetValueOrDefault("expenses") - Amounts.GetValueOrDefault("depreciation");

    public sealed class Interest
    {
        public MemberLink? Link { get; set; }
        public string Form { get; init; } = "";
        public decimal Ordinary { get; init; }
        public decimal Rental { get; init; }
        public decimal Guaranteed { get; init; }
        public bool ServicesReviewed { get; set; }
        public decimal AnnualTaxShare { get; set; }
        public decimal Earnings { get; init; }
        public PriorPassive? Prior { get; set; }
        public decimal? Released { get; set; }
        public CashBasis? Basis { get; set; }
        internal decimal PassiveCurrent => Basis is { Issue: null } b ? -b.Limit(-Ordinary).Admitted : Ordinary;
        internal decimal StatePassiveCurrent => Basis is { Issue: null } b
            ? b.CaliforniaCurrent(-Ordinary, AnnualTaxShare) : Ordinary + AnnualTaxShare;
        public decimal? AllowedOrdinary { get; set; }
        public decimal? AllowedRental { get; set; }
        public string OrdinaryTreatment { get; set; } = "";
        public string RentalTreatment { get; set; } = "";
        public bool Confirmed { get; set; }
        internal bool NeedsLimits => Ordinary < 0 && AllowedOrdinary == null || Rental < 0 && AllowedRental == null;
        internal decimal Net => (Ordinary < 0 ? -AllowedOrdinary.GetValueOrDefault() : Ordinary) +
            (Rental < 0 ? -AllowedRental.GetValueOrDefault() : Rental) + Guaranteed - Released.GetValueOrDefault();
    }
    public Dictionary<string, Interest> Interests { get; set; } = [];
    private decimal EarningsFor(string person) => Interests.Where(x => x.Key.EndsWith(" " + person, StringComparison.Ordinal))
        .Sum(x => x.Value.Earnings);
    private decimal PrimaryProfit => Amounts.GetValueOrDefault("profit") + EarningsFor("primary");
    private decimal SpouseProfit => EarningsFor("spouse");

    private const string PartnerHelp = """
        For a 2025 nonfarm partnership enter “partner alpha se NET GROSS” for the reviewed K-1 box 14 code A and C amounts. Complete each member or clear these entries. Verify classification independently.
        For 2025 fixed shares, add a terms worksheet per member for percentages and liabilities. Enter “partner alpha terms” for details.
        To split guaranteed payments, use “partner west 12000 300 200” for box 1, services (4a) and use of capital (4b). To enter item L use “partner west capital OPEN CONTRIBUTIONS NET OTHER WITHDRAWALS”. Use signed net income and other changes. Check tax basis separately.
        On a 2025 or 2026 partnership case, enter “partner west 12000 500” for one member's reviewed K-1 box 1 and total box 4c. Repeat with a different alias for every member. Use a leading minus for a loss. Use “partner west remove” to correct the roster.
        Enter “guaranteed AMOUNT” for partnership line 10, already included in expenses. Verify actual allocations, separately stated items, distributions and capital accounts. Never use an ownership percentage as a substitute for the partner agreement.
        """;
    private const string InterestHelp = """
        To allocate Schedule E Part II enter “k1 north primary treatment nonpassive passive” after entering the K-1. Select passive or nonpassive for boxes 1 and 2 respectively. Empty boxes do not affect totals. Use only if all guaranteed payments belong in column k. Verify limitations first and confirm again.
        On a personal 2025 or 2026 case use one alias per entity and primary or spouse per recipient. Example “k1 north primary 1065 12000 0 500 12500”. After 1065 enter box 1, box 2, box 4c and the reviewed Schedule SE line 2 contribution from box 14 code A after adjustments. For qualifying 2025 payments review boxes 4a and 4b before “k1 north primary confirm services”. Use signed amounts for losses. For an S corporation use “k1 south spouse 1120s 6000 0 0 0”.
        Review each final K-1, associated activities, basis, at-risk rules, passive limits, guaranteed payments, other boxes, QBI and state differences. Do not duplicate amounts in other income, property or trade worksheets. If other items cannot be accounted for, leave this unconfirmed. Use “k1 north primary confirm” or “k1 north primary remove”.
        """;
    internal string OrganizerHelp(string key) => key switch { "family" => FamilyHelp, "partner" => PartnerHelp, _ => CanImportMember ? InterestHelp + "\n" + ImportHelp : InterestHelp };

    private string? AnswerOwnership(string text)
    {
        var w = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string usage = w[0] == "partner" ? PartnerHelp : InterestHelp;
        if (!HasReturnEdition || w.Length < 3 || !ValidAlias(w[1])) return usage;
        if (w[0] == "partner")
        {
            if (!Business || Form != "1065") return PartnerHelp;
            if (PendingSplit != null) return "Use “allocation cancel” to discard the preview before entering members manually.";
            if (w[2] == "closing") return AnswerClosing(w);
            if (w[2] == "statement") return SetStatement(w);
            if (w[2] == "se") return SetMemberEarnings(w);
            if (w[2] == "terms") return SetTerms(w);
            if (w is [_, _, "remove"])
            {
                if (!Partners.Remove(w[1])) return PartnerHelp;
                if (Partners.Count == 0) FixedRoster = false;
            }
            else if (w.Length == 8 && w[2] == "capital" && Partners.TryGetValue(w[1], out var member) &&
                PartnershipAmount(w[3], out var start, true) && PartnershipAmount(w[4], out var contributions) &&
                PartnershipAmount(w[5], out var net, true) && PartnershipAmount(w[6], out var other, true) &&
                PartnershipAmount(w[7], out var withdrawals))
                Partners[w[1]] = member with { Closing = null, Capital = new(start, contributions, net, other, withdrawals) };
            else if (w.Length is 4 or 5 && PartnershipAmount(w[2], out var ordinary, true) &&
                PartnershipAmount(w[3], out var guaranteed) && (Partners.Count < MaxPartners || Partners.ContainsKey(w[1])))
            {
                decimal capital = 0;
                if (w.Length == 5 && !PartnershipAmount(w[4], out capital)) return PartnerHelp;
                var next = new Allocation(ordinary, guaranteed + capital) { Services = w.Length == 5 ? guaranteed : null };
                if (Partners.TryGetValue(w[1], out var old) && (old.Capital != null || old.Terms != null || old.SelfEmployment != null || old.Statement != null))
                {
                    if (old.Ordinary != next.Ordinary || old.Guaranteed != next.Guaranteed || old.Guaranteed > 0 && old.Services != next.Services)
                        return "Remove this member first to clear item L and member terms, then enter the revised allocation and recheck capital and any box 14 and 20 amounts.";
                    next = next with { Capital = old.Capital, Terms = old.Terms, SelfEmployment = old.SelfEmployment, Statement = old.Statement, Closing = old.Closing };
                }
                Partners[w[1]] = next;
            }
            else return PartnerHelp;
        }
        else
        {
            if (Business || w[2] is not ("primary" or "spouse")) return InterestHelp;
            string key = w[1] + " " + w[2];
            var prior = Interests.GetValueOrDefault(key);
            if (PendingMember?.Key == key) return "Finish the K-1 preview or send “k1 cancel” before editing this entry.";
            if (w is [_, _, _, "remove"] && prior != null)
            {
                Interests.Remove(key);
                if (prior.Link != null) ResetMemberReview();
            }
            else if (w[2] == "spouse" && Filing != "joint") return "Spouse entries require confirmed joint filing status.";
            else if (prior?.Link is { Stale: true } stale) return ReviewAgain(key, stale);
            else if (prior?.Link != null && w.Length > 3 && w[3] is "1065" or "1120s" or "caannual")
                return $"The amounts for {key} came from the LLC. Refresh the import or use “k1 {key} remove” before entering them manually.";
            else if (w.Length > 3 && w[3] == "caannual")
            {
                if (Year != 2025 || prior is not { Form: "1065", Rental: 0 } ||
                    prior.Ordinary <= 0 && (!BasisCandidate(prior) || !CaliforniaBasisCase) ||
                    !States.ContainsKey("CA") || w.Length != 5 || !Amount(w[4], out var add) ||
                    add != Dollars(add) || add > California.AnnualTax) return AnnualMemberHelp;
                if (PassiveReview != null && add != prior.AnnualTaxShare) ClearComputedLosses();
                prior.AnnualTaxShare = add;
                prior.Confirmed = prior.ServicesReviewed = false;
            }
            else if (w.Length > 3 && w[3] == "basis" && prior != null)
            {
                if (SetBasis(w, prior) is { } error) return error;
            }
            else if (prior?.Basis != null && w.Length > 3 && w[3] is "losses" or "treatment")
                return $"Use “k1 {key} basis clear” before switching to a manual loss review.";
            else if (w is [_, _, _, "treatment", "passive" or "nonpassive", "passive" or "nonpassive"] && prior != null)
            {
                if (prior.NeedsLimits) return "Review each allowed loss first. See “questions”.";
                prior.OrdinaryTreatment = w[4];
                prior.RentalTreatment = w[5];
                prior.ServicesReviewed = false;
                prior.Confirmed = false;
            }
            else if (prior != null && w is [_, _, _, "confirm"] or [_, _, _, "confirm", "services"])
            {
                if (prior.NeedsLimits) return "Review each allowed loss first. See “questions”.";
                if (prior.Basis?.Issue is { } issue) return issue;
                if (w.Length == 5 && (Year != 2025 || !ServiceCandidate(prior))) return ServiceHelp;
                prior.ServicesReviewed = w.Length == 5;
                prior.Confirmed = true;
            }
            else if (w is [_, _, _, "losses", var first, var second] && prior != null &&
                Amount(first, out var a) && Amount(second, out var b) &&
                a <= Math.Max(0, -prior.Ordinary) && b <= Math.Max(0, -prior.Rental))
            {
                prior.AllowedOrdinary = a;
                prior.AllowedRental = b;
                prior.OrdinaryTreatment = prior.RentalTreatment = "";
                prior.ServicesReviewed = false;
                prior.Confirmed = false;
            }
            else if (w.Length == 8 && w[3] is "1065" or "1120s" && Signed(w[4], out var ordinary)
                && Signed(w[5], out var rental) && Amount(w[6], out var guaranteed) && Signed(w[7], out var se)
                && (prior != null || Interests.Count < MaxInterests))
            {
                if (w[3] == "1120s" && (guaranteed != 0 || se != 0)) return "S corporation shares require zero in both partnership-only fields.";
                if (Interests.Any(x => x.Key != key && x.Key.StartsWith(w[1] + " ") && x.Value.Form != w[3]))
                    return "Use the same classification for both recipients of one entity.";
                Interests[key] = new() { Form = w[3], Ordinary = ordinary, Rental = rental, Guaranteed = guaranteed, Earnings = se, Prior = prior?.Prior };
            }
            else return usage;
            if (PrimaryProfit <= 0) Amounts.Remove("sswages");
            if (SpouseProfit <= 0) Amounts.Remove("spousewages");
            InvalidateDependentReview();
        }
        RecordsChecked = false;
        return null;
    }

    private IEnumerable<(string Key, string Prompt)> OwnershipQuestions()
    {
        if (DeductionMismatch)
            yield return ("deductions", "Itemized costs plus guaranteed payments must equal expenses. Reconcile the breakdown with “deductions” or use “deductions clear” to retain only the total.");
        if (TrackPartners)
        {
            if (Year == 2025 && Interview != null && States.TryGetValue("CA", out var ca) &&
                ca is { Scope: "nexus", Activity: "llc", DeductedAnnualTax: null } && DeductionLines.GetValueOrDefault("14") > 0)
                yield return ("state CA annualtax", AnnualTaxHelp);
            if (MemberEarningsIssue() is { } issue)
                yield return ("partner se", issue);
            if (StatementIssue() is { } missing)
                yield return ("partner statement", missing);
            if (TermsIssue() is { } terms)
            {
                bool needsCapital = Partners.OrderBy(p => p.Key, StringComparer.Ordinal)
                    .FirstOrDefault(p => p.Value.Terms == null || p.Value.Capital == null).Value?.Terms != null;
                yield return (needsCapital ? "partner capital" : "partner terms", terms);
            }
            if (BooksQuestion() is { } books) yield return books;
            if (Interview == null && Partners.Count < 2) yield return ("partner", PartnerHelp);
            if (Fields().All(x => Amounts.ContainsKey(x.Field)))
            {
                if (Amounts["guaranteed"] > Amounts["expenses"]) yield return ("guaranteed", "Line 10 must already be included in expenses.");
                if (Partners.Values.Sum(x => x.Ordinary) != PartnershipResult ||
                    Partners.Values.Sum(x => x.Guaranteed) != Amounts["guaranteed"])
                    yield return ("partner", "K-1 totals differ from Form 1065 lines 23 or 10. Reconcile each partner before transfer.");
            }
        }
        foreach (var (key, x) in Interests)
        {
            var linked = x.Link == null ? "" : " linked";
            var addition = x.Link == null ? AnnualMemberHelp : "Verify the imported California addition against the final K-1.";
            if (x.Link is { Stale: true } stale)
                yield return ($"k1 {key} preview {stale.Member}", ReviewAgain(key, stale));
            else if (x.Rental != 0 && Activities.ContainsKey("rental " + key.Split(' ')[0]))
                yield return ("k1 " + key, "A K-1 rental and a directly entered rental share this alias. Remove duplicate income or give a separate property its own alias.");
            else if (key.EndsWith(" spouse") && Filing != "joint")
                yield return ("k1 " + key, "Resolve the spouse entry after the filing status change. Review joint status or remove the entry.");
            else if (x.Basis?.Issue is { } problem)
                yield return ("k1 " + key + " losses", problem + " " + BasisHelp);
            else if (x.NeedsLimits)
                yield return ("k1 " + key + " losses", $"Use “k1 {key} losses BOX1 BOX2” for allowed loss magnitudes after basis, at-risk and passive limitations. Include verified zeros. Review carryovers separately." +
                    (Year == 2025 && Interview != null && BasisCandidate(x) ? " " + BasisHelp : ""));
            else if (Interview != null && (x.OrdinaryTreatment == "" || x.RentalTreatment == ""))
                yield return ("k1 " + key + " treatment", $"Review Schedule E Part II for {key}. Use “k1 {key} treatment nonpassive passive” only if those treatments apply to boxes 1 and 2 and all guaranteed payments belong in column k. Empty boxes have no effect.");
            else if (!x.Confirmed && Year == 2025 && ServiceCandidate(x))
                yield return ($"k1 {key} confirm services{linked}", addition + $" Current California addition {Money(x.AnnualTaxShare)}. " + ServiceHelp + $" After review use “k1 {key} confirm services” or “k1 {key} confirm” for the broader draft.");
            else if (!x.Confirmed)
                yield return ("k1 " + key + " confirm" + linked, (Year == 2025 && x.Form == "1065" && (x.Ordinary > 0 || BasisReviewed(x)) && States.ContainsKey("CA")
                    ? addition + $" Current California addition {Money(x.AnnualTaxShare)}. " : "") +
                    (x.Basis == null ? "" : DescribeBasis(x) + " ") + $"Check {x.Form} boxes 1 and 2, separately stated items and SE treatment. Exclude duplicates. After review use “k1 {key} confirm”.");
        }
    }

    private void OwnershipDraft(StringBuilder output)
    {
        if (TrackPartners)
        {
            output.AppendLine("### [Form 1065](https://www.irs.gov/pub/irs-pdf/f1065.pdf) · [Schedule K-1](https://www.irs.gov/pub/irs-pdf/f1065sk1.pdf) allocation review");
            foreach (var (alias, member) in Partners)
                output.AppendLine($"- {alias} · box 1 {Money(member.Ordinary)} · box 4c {Money(member.Guaranteed)}");
            if (Fields().All(x => Amounts.ContainsKey(x.Field)))
            {
                output.AppendLine($"Line 8 {Money(PartnershipResult + Amounts["expenses"] + Amounts["depreciation"])} · line 10 {Money(Amounts["guaranteed"])} · line 22 {Money(Amounts["expenses"] + Amounts["depreciation"])} · line 23 {Money(PartnershipResult)}.");
                output.AppendLine(OwnershipQuestions().Any() ? "Allocation reconciliation pending." :
                    "Boxes 1 and 4c reconcile. Check the roster, other boxes, basis, capital, liabilities, separately stated items and state schedules before issuing any K-1.");
            }
        }
        if (Interests.Count == 0) return;
        output.AppendLine("### Schedule E Part II · verify each recipient and passive or nonpassive column");
        foreach (var (key, x) in Interests)
        {
            output.AppendLine($"- {key} · {x.Form} box 1 {Money(x.Ordinary)} · box 2 {Money(x.Rental)} · guaranteed {Money(x.Guaranteed)} · SE input {Money(x.Earnings)}");
            if (x.Basis != null) output.AppendLine("  " + DescribeBasis(x));
            if (x.Prior is { } prior)
                output.AppendLine($"  Prior passive loss · federal {Money(prior.Federal)} · California {Money(prior.California)} · total passive loss allowed {Money(x.Released ?? 0)}.");
            if (x.Confirmed && !x.NeedsLimits) output.AppendLine($"  Reviewed net {Money(x.Net)} · loss excluded {Money(Math.Max(0, -x.Ordinary) - (x.AllowedOrdinary ?? 0) + Math.Max(0, -x.Rental) - (x.AllowedRental ?? 0) + (x.Prior?.Federal ?? 0) - (x.Released ?? 0))}.");
            else output.AppendLine("  Pending individual K-1 review.");
        }
        output.AppendLine("Check all other boxes, state K-1 adjustments and qualified business income on Form 8995 or 8995-A. Keep distributions and basis separate from income.");
    }
}
