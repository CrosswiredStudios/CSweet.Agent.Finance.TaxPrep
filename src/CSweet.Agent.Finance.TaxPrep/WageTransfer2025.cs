using System.Globalization;
using System.Text;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    // Only emit evidence after the ordinary completion checks. The client
    // independently recomputes the return and never treats prose as authorization.
    private void WriteOfficialTransfer(StringBuilder output, bool originals)
    {
        bool activities = originals && (Activities.Count > 0 || Interests.Count > 0);
        string? issue = TransferIssue(activities);
        if (issue != null)
        {
            output.AppendLine("Official form transfer unavailable. " + issue + " Keep this case in review.");
            return;
        }
        string Line(WageProposal w)
        {
            var b = w.Boxes;
            return FormattableString.Invariant($"{b.Wages:0.00},{b.Withheld:0.00},{b.States[0].Wages:0.00},{b.States[0].Withheld:0.00}");
        }
        output.AppendLine("Open the 2025 official forms kit in Finance to review elections, personal details and required attachments offline. Never send names, tax IDs or bank numbers here.");
        if (activities) WriteActivityOrder(output);
        output.Append(activities ? "CA-E/1 " : "CA-W2/1 ").Append((Family?.Children ?? 0).ToString(CultureInfo.InvariantCulture))
            .Append(' ').AppendLine(string.Join(' ', ConfirmedW2.Select(Line)));
    }

    private string? TransferIssue(bool activities)
    {
        if (activities && ScheduleTransferIssue() is { } reason) return reason;
        if (!activities && (Activities.Count != 0 || Interests.Count != 0))
            return "Reconcile each activity and K-1, including basis, passive losses, qualified business income and state adjustments. Complete the required schedules separately.";
        if (Filing is not ("joint" or "single") || States.Count != 1 || !States.TryGetValue("CA", out var state) ||
            state.Scope != "resident" || Locals.Count != 0 || state.Calculation?.StandardDependents is not int count)
            return "This kit covers single and joint full-year California residents with the reviewed standard calculation only.";
        if (ConfirmedW2.Count is < 1 or > MaxWageStatements || PendingW2 != null || WageMismatch ||
            ConfirmedW2.Any(x => x.Boxes is not { TaxYear: 2025, Unclear: false, Wages: > 0, Withheld: >= 0,
                States: [{Code: "CA", Wages: > 0, Withheld: >= 0}] } || x.Boxes.Wages != x.Boxes.States[0].Wages ||
                x.Boxes.Withheld + x.Boxes.States[0].Withheld > x.Boxes.Wages))
            return "Confirm each original W-2 and reconcile California wages and withholding. Different state wages require additional review.";
        decimal wage = Amounts["wages"];
        if ((!activities && Dollars(wage) is < 40000 or >= 100000) || Flags.Any(x => x is not ("none" or "children")) ||
            Medicare != null || Investment != null || Amounts.Any(p => p.Value != 0 && !(activities ? HasOwnerPay(p.Key) : p.Key is "wages" or "paid")) ||
            Payments is not { Information: 0, Other: 0, Estimated: 0 } ||
            Amounts["paid"] != ConfirmedW2.Sum(w => w.Boxes.Withheld) ||
            Dollars(state.Lines["paid"]) != Dollars(ConfirmedW2.Sum(w => w.Boxes.States[0].Withheld!.Value)))
            return activities ? "Verify W-2-only payments and standard deductions. Separate taxes, other income, adjustments or credits need additional review." :
                "The kit requires $40,000–$99,999 of rounded wage-only income, verified payments by line and only W-2 withholding.";
        if (count != (Family?.Children ?? 0) || count > 2 ||
            Family != null && (Family is not { Confirmed: true, Others: 0, Limit: null } || Family.Earned != ReviewedEarnedIncome(wage)) ||
            (activities ? EarnedAmount != 0 : WageCredit2025(Dollars(wage), Filing == "joint", count) != EarnedAmount) ||
            EarnedAmount != 0 && EarnedCreditChildren != count)
            return "Check Schedule 8812 and EIC eligibility independently. Only matching qualifying child and California exemption counts from zero to two are supported.";
        if (activities) return null;
        decimal taxable = Math.Max(0, wage - Edition.Ordinary(Filing).Standard);
        if (TableTax2025(taxable, Filing) != TableTax2025(Dollars(taxable), Filing))
            return "Rounding wages changes the tax table interval. Review the exact amounts separately.";
        return null;
    }
}
