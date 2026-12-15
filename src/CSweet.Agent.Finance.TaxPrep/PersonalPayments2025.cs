using System.Text;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    // Form 540 line 72. Keep this separate from both LLC payments and box 17.
    public sealed record CaliforniaPayments(decimal Estimates, decimal Applied, decimal Extension)
    {
        internal decimal Total => Estimates + Applied + Extension;
    }

    private const string CaliforniaPaymentHelp =
        "For a personal 2025 California resident with confirmed W-2s, use “state CA payments ESTIMATES APPLIED EXTENSION”. Enter only 2025 personal estimates, the 2024 overpayment actually applied and Form 3519 payments. Use zero where absent. I add California box 17 once. Exclude LLC payments and credits. This replaces the California payment total.";

    private string? RecordCaliforniaPayments(string text)
    {
        if (Year != 2025 || Business || !States.TryGetValue("CA", out var sheet) || sheet.Scope != "resident" ||
            text.Split(' ', StringSplitOptions.RemoveEmptyEntries) is not [_, _, _, var estimates, var applied, var extension] ||
            !Amount(estimates, out var current) || !Amount(applied, out var prior) || !Amount(extension, out var extra))
            return CaliforniaPaymentHelp;
        var rows = WageRows("CA").ToArray();
        if (PendingW2 != null || rows.Length == 0 || rows.Any(row => row.Withheld == null))
            return "Confirm the California W-2s and resolve missing box 17 entries first. No change.";
        var payments = new CaliforniaPayments(current, prior, extra);
        decimal total = payments.Total + rows.Sum(row => row.Withheld!.Value);
        if (!AmountOk(total)) return "California payment total exceeds the supported range. No change.";
        sheet.Payments540 = payments;
        sheet.Lines["paid"] = total;
        sheet.WageReviewPending = sheet.WageDifferenceChecked = false;
        RecordsChecked = false;
        return null;
    }

    private bool PaymentsReconcile(StateSheet sheet) =>
        Payments is { } p && p.Other == (Medicare == null ? 0 : AdditionalWithholding(Medicare)) &&
        p.Information == (ReviewedBankInterest?.Withheld ?? 0) && !PaymentReviewPending && p.Total == Amounts["paid"] &&
        p.Wages == ConfirmedW2.Sum(w => w.Boxes.Withheld) &&
        !sheet.WageReviewPending && sheet.Lines["paid"] ==
            ConfirmedW2.Sum(w => w.Boxes.States[0].Withheld!.Value) + (sheet.Payments540?.Total ?? 0);

    private string PaymentEvidence(StringBuilder output)
    {
        var ca = States["CA"].Payments540 ?? new CaliforniaPayments(0, 0, 0);
        decimal federal = Payments!.Estimated;
        if (federal + ca.Total + Payments.Extension == 0) return "";
        output.AppendLine($"Check 2025 payments against both accounts. Form 1040 line 26 including any 2024 amount applied {Money(federal)}. Schedule 3 line 10 federal extension {Money(Payments.Extension)}. Form 540 line 72 estimates {Money(ca.Estimates)}, 2024 amount applied {Money(ca.Applied)}, 3519 extension {Money(ca.Extension)}. Keep LLC payments separate. Review late or uneven payments and any required penalty forms separately.");
        return FormattableString.Invariant($"{federal:0.00},{ca.Estimates:0.00},{ca.Applied:0.00},{ca.Extension:0.00},{Payments.Extension:0.00} ");
    }
}
