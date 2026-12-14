using System.Text;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    internal sealed record LlcPayments(decimal Annual, decimal Fee, decimal Extension, decimal Credit)
    {
        internal decimal Current => Annual + Fee + Extension;
        internal decimal Total => Current + Credit;
        internal bool Matches(decimal paid) => paid == Total && Total <= 99999999 &&
            new[] { Annual, Fee, Extension, Credit }.All(n => n >= 0 && n == Dollars(n));
    }

    private const string LlcPaymentsHelp =
        "Use “state CA llcpayments ANNUAL FEE EXTENSION CREDIT” for this LLC only. Enter 2025 Forms 3522, 3536 and 3537 payments and the prior overpayment applied to 2025. Use whole dollars and zero where absent. Exclude withholding, member payments, elective tax and penalties. This replaces the payment total.";

    private string? RecordLlcPayments(string text)
    {
        if (Year != 2025 || !Business || Form != "1065" || !States.TryGetValue("CA", out var sheet) ||
            sheet is not { Scope: "nexus", Activity: "llc" } ||
            text.Split(' ', StringSplitOptions.RemoveEmptyEntries) is not [_, _, _, var annual, var fee, var extension, var prior] ||
            !Amount(annual, out decimal a) || !Amount(fee, out decimal f) || !Amount(extension, out decimal e) ||
            !Amount(prior, out decimal p)) return LlcPaymentsHelp;
        var inputs = new LlcPayments(a, f, e, p);
        if (!inputs.Matches(inputs.Total)) return LlcPaymentsHelp;
        sheet.Payments568 = inputs;
        sheet.Lines["paid"] = inputs.Total;
        RecordsChecked = false;
        return null;
    }

    private void WriteLlcPaymentReview(StringBuilder output)
    {
        var ca = States["CA"];
        if (ca.Payments568 is { } p)
            output.AppendLine($"Form 568 · line 8 {Money(p.Current)} · prior credit line 10 {Money(p.Credit)} · total line 12 {Money(p.Total)}.");
        else
            output.AppendLine("Confirm that the full California payment total belongs on Form 568 line 8. " + LlcPaymentsHelp);
        decimal difference = ca.Lines["tax"] - ca.Lines["paid"];
        output.AppendLine(difference < 0
            ? $"Check the Form 568 line 17 overpayment of {Money(-difference)}. Decide privately how much to apply to 2026 on line 18 and verify the line 19 refund."
            : $"Check the Form 568 balance of {Money(difference)} before penalties and interest. Review line 21 before paying.");
    }
}
