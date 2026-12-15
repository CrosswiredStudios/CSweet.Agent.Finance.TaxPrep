using System.Text;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    // A W-2 image does not establish job eligibility or the required overtime premium.
    // Keep the review distinct from both the uploaded wages and the user's estimate.
    public string? WorkPaySource { get; set; }

    internal const string WorkPayHelp =
        "Check the 2025 Schedule 1-A instructions and payroll records privately for both spouses. " +
        "Verify employment-valid SSNs issued by the return due date including extensions. " +
        "Count only eligible voluntary tips in listed occupations already in W-2 wages. Check box 7 and the special rules for high wages or multiple occupations. " +
        "For overtime include only the FLSA-required premium in box 1. Complete the IRS overtime worksheet for multiple employers. Exclude regular pay, state-only and contractual extras. " +
        "Keep the supporting records. Use “workpay single” for one tipped employer, “workpay multiple” after completing the IRS worksheet for several tipped employers, " +
        "or “workpay overtime” for overtime alone. Use “workpay external” for separate review including Form 4137, 1099 amounts or exclusions. Never send identifiers.";

    private bool NeedsWorkPay => !Business && Year == 2025 && ConfirmedW2.Count > 0 &&
        Flags.Any(k => k is "tips" or "overtime");

    private bool WorkInputsPresent => Amounts.ContainsKey("magiadds") &&
        Flags.Where(k => k is "tips" or "overtime").All(Amounts.ContainsKey);

    private string? WorkPayIssue(string? source)
    {
        if (!WorkInputsPresent || Filing is not ("single" or "joint") || Income("magiadds") != 0 ||
            PendingW2 != null || WageMismatch)
            return "Confirm single or joint filing and all W-2s. This transfer requires zero Schedule 1-A additions.";
        decimal tips = Income("tips"), overtime = Income("overtime");
        if (tips != Dollars(tips) || overtime != Dollars(overtime) ||
            Flags.Contains("tips") != (tips > 0) || Flags.Contains("overtime") != (overtime > 0))
            return "Use positive whole-dollar totals for each selected deduction. Remove unused topics with “review”.";
        if (tips + overtime > ReturnWages)
            return "The combined amounts exceed confirmed box 1 wages.";
        if (tips == 0) return source == "overtime" ? null : "Confirm overtime alone.";
        if (source == "single" && tips <= Dollars(ConfirmedW2.Max(w => w.Boxes.Wages!.Value))) return null;
        if (source == "multiple" && ConfirmedW2.Count >= 2) return null;
        return "Reconcile tips to one confirmed W-2 or the multiple-employer worksheet and at least two confirmed W-2s.";
    }

    private string WorkPayQuestion() =>
        $"Qualified tips {Money(Income("tips"))} · overtime premium {Money(Income("overtime"))}. " + WorkPayHelp;

    private string? AnswerWorkPay(string text)
    {
        if (!NeedsWorkPay || !WorkInputsPresent) return "Confirm W-2s and enter the selected 2025 Schedule 1-A amounts first.";
        if (text is not ("workpay single" or "workpay multiple" or "workpay overtime" or "workpay external"))
            return WorkPayQuestion();
        string source = text["workpay ".Length..];
        if (source != "external" && WorkPayIssue(source) is { } issue) return issue + " " + WorkPayQuestion();
        if (WorkPaySource != source) RecordsChecked = false;
        WorkPaySource = source;
        return null;
    }

    private void WriteWorkPayEvidence(StringBuilder output)
    {
        if (!NeedsWorkPay) return;
        output.AppendLine("Keep payroll evidence and any multiple-employer worksheet. Recheck Schedule 1-A and Form 1040 line 13b.");
        output.AppendLine(FormattableString.Invariant($"CA-WORK/1 {WorkPaySource} {Income("tips"):0} {Income("overtime"):0}"));
    }
}
