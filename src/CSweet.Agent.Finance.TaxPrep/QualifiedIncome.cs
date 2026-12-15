using System.Text;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    public sealed record QbiReview(string Mode, decimal PriorLoss, decimal[] Businesses, bool Confirmed, string[]? MemberKeys = null, string? AllocationReview = null,
        string[]? RentalChoices = null, string? RentalReview = null);
    public bool ReviewQbi { get; set; }
    public QbiReview? Qbi { get; set; }
    private bool HasBusinessIncomeSources => Interests.Count > 0 || Activities.Count > 0 || Income("profit") != 0;
    internal const string QbiHelp = """
        Review 2025 Form 8995. Use “qbi none” only after ruling out qualified business income and loss carryovers. Use “qbi external” if you completed the applicable worksheet separately and already entered its deduction in extra.
        For the simplified calculation use “qbi simplified 0 12000 8000” with your prior business loss as a positive magnitude (zero if none), then one to five signed, reviewed amounts in line 1 order. Enter zero in extra. Use Section 199A statements and eligible net amounts after attributable deductions, suspended loss rules and adjustments for self-employment. Exclude wages and guaranteed payments. Verify each rental independently qualifies.
        Use this calculation only with no agricultural or horticultural cooperative patronage, no aggregation, no REIT or PTP items or carryovers, no qualified dividends or capital gains and ordinary US income only. Check the 2025 instructions and keep business names and IDs offline.
        """;

    private decimal BasicDeduction() => Rules(Year, Filing).Standard +
        (Income("aged") + Income("blindcount")) * (Filing is "joint" or "surviving spouse" ? Edition.Deductions.ExtraMarried : Edition.Deductions.Extra);

    private decimal? BeforeQbi()
    {
        if (Business || Year != 2025 || Filing is "" or "separate" || Flags.Length == 0 ||
            Flags.Intersect(["investments", "dependent"]).Any() || Income("extra") != 0 ||
            Fields().Any(x => !Amounts.ContainsKey(x.Field)) || RemainingWorksheets().Any() ||
            InventoryQuestions().Any() || PendingW2 != null || WageMismatch) return null;
        var agi = FederalIncome(null).AGI;
        var additional = Flags.Intersect(["tips", "overtime", "vehicle", "senior"]).Any()
            ? Cents(Schedule1A(new StringBuilder(), agi, null)) : 0;
        return agi - Math.Max(BasicDeduction(), Income("itemized")) - additional;
    }

    private bool InRange(decimal income) => income >= 0 &&
        income <= (Filing == "joint" ? Edition.Qbi.JointThreshold : Edition.Qbi.Threshold);

    private string? AnswerQbi(string text)
    {
        if (Business || Year != 2025 || !HasBusinessIncomeSources)
            return "Use a 2025 personal case with a rental, trade or K-1 for this worksheet.";
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        QbiReview next;
        if (text == "qbi none" || text == "qbi external")
        {
            if (!Amounts.ContainsKey("extra")) return "Enter extra first. " + QbiHelp;
            next = new(words[1], 0, [], true);
        }
        else
        {
            if (BeforeQbi() is not decimal before || !InRange(before))
                return "Review all income, activity worksheets, other deductions and Form 8995 eligibility first. Check whether Form 8995-A is required. " + QbiHelp;
            if (text.StartsWith("qbi confirm", StringComparison.Ordinal) && Qbi is { Mode: "simplified", Confirmed: false } proposed)
            {
                if (text != QbiConfirmation(proposed)) return "Review the current Form 8995 proposal and use the matching confirmation.";
                if (!CurrentMemberAmounts(proposed)) return "Recheck rentals and linked K-1s and request a new worksheet.";
                next = proposed with { Confirmed = true };
            }
            else if (words.Length >= 2 && words[1] == "rentals")
            {
                if (words.Length < 4 || !Amount(words[2], out var priorRentalLoss) ||
                    RentalProposal(priorRentalLoss, words[3..]) is not { } proposal)
                    return "Check each rental choice, loss and activity count. Include at least one qualifying rental. " + RentalPrompt() + QbiHelp;
                next = proposal;
            }
            else if (words is [_, "linked" or "allocate", var prior])
            {
                if (!Amount(prior, out var carry) || carry != Dollars(carry) || MemberIncomes() is not { } rows ||
                    SharedDeduction(rows) != (words[1] == "allocate"))
                    return "The imported Statements A cannot supply this worksheet. " + MemberQbiHelp;
                next = new("simplified", carry, rows.Select(x => x.Qualified).ToArray(), false,
                    rows.Select(x => x.Key).ToArray(), AllocationReview(rows, carry));
            }
            else if (words.Length is >= 4 and <= 8 && words[1] == "simplified" && Amount(words[2], out decimal loss))
            {
                decimal[] values = new decimal[words.Length - 3];
                for (int i = 0; i < values.Length; i++)
                    if (!Signed(words[i + 3], out values[i])) return QbiHelp;
                next = new("simplified", loss, values, false);
            }
            else return QbiHelp;
        }
        InvalidateDependentReview();
        Qbi = next;
        ReviewQbi = true;
        RecordsChecked = false;
        return null;
    }

    private IEnumerable<(string Key, string Prompt)> QbiQuestions()
    {
        if (Year != 2025 || Business || !HasBusinessIncomeSources) yield break;
        if (Qbi == null && (ReviewQbi || Interview != null))
        {
            var candidates = MemberIncomes();
            var guidance = RentalPrompt() + QbiHelp;
            if (candidates == null) yield return ("qbi", guidance);
            else if (SharedDeduction(candidates)) yield return ("qbi allocate", GrossReview + " " + MemberQbiHelp + "\n" + guidance);
            else yield return ("qbi linked", MemberQbiHelp + "\n" + guidance);
        }
        if (Qbi is not { Mode: "simplified" } proposed) yield break;
        if (!CurrentMemberAmounts(proposed) || BeforeQbi() is not decimal before || !InRange(before))
            yield return ("qbi", "The simplified worksheet needs another review. " + QbiHelp);
        else if (!proposed.Confirmed)
        {
            var rows = string.Join(", ", proposed.Businesses.Select(Money));
            yield return (QbiConfirmation(proposed), MemberBreakdown(proposed) + RentalBreakdown(proposed) + $"Form 8995 · reviewed activities in line 1 order {rows}. Prior loss {Money(proposed.PriorLoss)}. Income before QBI {Money(before)}. Proposed deduction {Money(QbiDeduction(proposed, before))}. Check eligibility and each input before “{QbiConfirmation(proposed)}”.");
        }
    }

    private decimal QbiDeduction(QbiReview calculation, decimal before, ReviewForms? forms = null)
    {
        var total = calculation.Businesses.Sum();
        var net = total - calculation.PriorLoss;
        var eligible = Math.Max(0, net);
        decimal Rounded(decimal value) => WholeMemberTax && FederalIncome(null).SE > 0 ? Dollars(value) : Cents(value);
        var component = Rounded(eligible * Edition.Qbi.Rate);
        var limit = Rounded(Math.Max(0, before) * Edition.Qbi.Rate);
        var deduction = Math.Min(component, limit);
        if (forms != null)
        {
            forms.Notes.AppendLine("Form 8995 · Enter business names and identifying numbers offline in the reviewed order. Verify each Section 199A amount and retain loss carryover records.");
            var lines = new List<(string, decimal?)>();
            for (int i = 0; i < calculation.Businesses.Length; i++)
                lines.Add(($"B{i + 1}", calculation.Businesses[i]));
            // The PDF prints parentheses around the loss fields.
            lines.AddRange([("2", total), ("3", calculation.PriorLoss), ("4", eligible), ("5", component),
                ("6", 0), ("7", 0), ("8", 0), ("9", 0), ("10", component), ("11", before),
                ("12", 0), ("13", before), ("14", limit), ("15", deduction), ("16", Math.Max(0, -net)), ("17", 0)]);
            forms.Add("8995", lines.ToArray());
        }
        return deduction;
    }
}
