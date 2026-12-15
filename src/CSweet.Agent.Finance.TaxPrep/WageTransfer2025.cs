using System.Globalization;
using System.Text;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    // Keep confirmed source rows at cent precision for reconciliation. On
    // whole-dollar returns, round once after adding every employer's box 1.
    private decimal WageLine(decimal value) => Year == 2025 && ConfirmedW2.Count > 0 ? Dollars(value) : value;
    private decimal ReturnWages => WageLine(Income("wages"));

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
        WriteOfflineSteps(output);
        WriteBankEvidence(output);
        WriteWorkPayEvidence(output);
        if (ItemizationReview is { } review)
        {
            output.AppendLine(DeductionComparison());
            output.AppendLine("CA-A/1 " + string.Join(',', review.Expenses.ToAmounts().Select(n => n.ToString("0", CultureInfo.InvariantCulture))));
        }
        if (activities) WriteActivityOrder(output);
        var payments = PaymentEvidence(output);
        output.Append(activities ? "CA-E/" : "CA-W2/").Append(payments.Length == 0 ? "1 " : "2 ")
            .Append((Family?.Children ?? 0).ToString(CultureInfo.InvariantCulture))
            .Append(' ').Append(payments).AppendLine(string.Join(' ', ConfirmedW2.Select(Line)));
    }

    // Only offer downloads after all case and transfer checks have passed.
    private void WriteOfflineSteps(StringBuilder output)
    {
        output.AppendLine("Extract the official forms kit from Finance. Open Start.html offline, verify the assumptions and save editable review PDFs in the updated guide. Enter identity details only on your private device. Never send names, tax IDs or bank numbers here.");
        if (Business)
        {
            output.AppendLine($"Check Form 1065, California Form 568 and both sets of K-1s for {Partners.Count} members. Keep each member’s copies separate. Never distribute the whole ZIP.");
            WriteLlcPaymentReview(output);
            if (Year == 2025)
                output.AppendLine($"Box 20 code AJ · Check gross income {Money(TradeGrossIncome)} and deductions {Money(TradeDeductions)} against Form 1065 lines 8 and 22. Review each member’s allocation in the offline guide. Attach the Schedule K line 20c totals and each partner’s own statement even for a profitable business. Do not substitute box 14C or California receipts.");
            if (Income("guaranteed") > 0)
                output.AppendLine($"Check deductible service payments of {Money(Income("guaranteed"))} once in expenses and separately on Schedule K and each K-1. Reconcile Schedule M-1 and both M-2 schedules. Exclude these payments from distributions, tax capital and Statement A.");
            output.AppendLine("Check Schedule K line 16b separately from Schedule B. Review the K-2 filing exception, standing requests and each partner’s K-3 notice in Start.html. If a partner requested information, review the required schedules and response date separately. No notices are sent.");
            output.AppendLine("Review California Form 568 questions I through KK privately. For Form 1065 question 33, verify the authorized decision. Use Schedule B-2 only for an eligible, timely election and notify each partner within 30 days of electing out. Keep names and tax IDs out of chat.");
            if (ReviewingBooks)
                output.AppendLine("Review Form 1065 Schedule B offline against the closing books. Verify timely K-1 filing and delivery, every disclosure and the authorized audit decision. Keep representative details out of chat.");
            if (Partners.Values.Any(x => x.Statement != null))
                output.AppendLine("Print Statement A separately for every member and the partnership summary. Verify each signed amount before individual limitations.");
            if (Line21 > 0)
                output.AppendLine($"Check the Form 1065 line 21 statement for {Money(Line21)}. Verify each currently deductible business expense against the books. Exclude duplicate, capital, personal and separately reported costs. Review travel limitations and any California differences.");
            if (Line21 > 0 || new[] { "11", "13", "14" }.Any(k => DeductionLines.GetValueOrDefault(k) != 0))
                output.AppendLine("Prepare the separate California Form 568 Schedule B line 21 attachment in the guide.");
        }
        else
        {
            output.AppendLine($"Check Form 1040 and California Form 540 against the original W-2 records ({ConfirmedW2.Count} expected). Review the attachment instructions and compare every printed checkbox and repeated field.");
            if (Year == 2025)
                output.AppendLine("Check the California home at filing section privately, including whether you filed a 2024 resident return. If you paid rent for your own principal home, review the California renter’s credit in Start.html before allocating a refund. This estimate excludes that credit. Keep landlord and address details out of chat.");
            if (Year == 2025 && ConfirmedW2.Count > 1)
                output.AppendLine("Check W-2 boxes 3, 4 and 7 separately for each spouse in the private Social Security review in Start.html. Check for excess withholding across employers on Schedule 3 line 11. This estimate excludes it. Do not add it to income tax withholding. Resolve any single-employer error with payroll first. Keep employer IDs and payroll details offline.");
            if (Year == 2025)
                output.AppendLine("Check estimated tax in Start.html even if a refund appears. Have both prior returns and dated payment confirmations ready. Use the private installment review for Form 2210 and FTB 5805. Verify any waivers, special deadlines and required attachments separately. Keep prior-year figures offline.");
            if (Medicare != null || Investment != null)
                output.AppendLine("Check Forms 8959 and 8960 against every W-2, both Schedules SE if applicable and the investment income worksheets. Verify Schedule 2 and Form 1040 line 25c separately. The kit recomputes using rounded lines, so the final balance may differ from the estimate.");
            if (Year == 2025 && Family is { Children: > 0 })
                output.AppendLine("Check each W-2 box 10 and work-related care receipts. Use the private child care review in the current Start.html for Form 2441 and California FTB 3506. Keep provider names, addresses and tax IDs offline. This estimate precedes care credits and minimum tax. If the review is missing, stop and check the agency instructions.");
            if (PropertyCount + Interests.Count > 0)
                output.AppendLine($"Reconcile Schedule E. Direct rentals {PropertyCount} · recipient K-1s {Interests.Count}. Keep each partnership return separate.");
        }
        output.AppendLine("Finish any missing fields and attachments, review signatures and check the required filing channel. This download does not file a return.");
    }

    private string? TransferIssue(bool activities)
    {
        if (activities && ScheduleTransferIssue() is { } reason) return reason;
        if (!activities && (Activities.Count != 0 || Interests.Count != 0))
            return "Reconcile each activity and K-1, including basis, passive losses, qualified business income and state adjustments. Complete the required schedules separately.";
        if (Filing is not ("joint" or "single") || States.Count != 1 || !States.TryGetValue("CA", out var state) ||
            state.Scope != "resident" || Locals.Count != 0 || state.Calculation?.StandardDependents is not int count)
            return "This kit covers single and joint full-year California residents with the reviewed automatic deduction calculation only.";
        if (ConfirmedW2.Count is < 1 or > MaxWageStatements || PendingW2 != null || WageMismatch ||
            ConfirmedW2.Any(x => x.Boxes is not { TaxYear: 2025, Unclear: false, Wages: > 0, Withheld: >= 0,
                States: [{Code: "CA", Wages: > 0, Withheld: >= 0}] } || x.Boxes.Wages != x.Boxes.States[0].Wages ||
                x.Boxes.Withheld + x.Boxes.States[0].Withheld > x.Boxes.Wages))
            return "Confirm each original W-2 and reconcile California wages and withholding. Different state wages require additional review.";
        if (BankIssue() is { } problem) return problem;
        if (Income("interest") != 0 && ReviewedBankInterest == null)
            return "Review taxable interest by payer with “bankinterest” before generating forms.";
        if (!activities && ReturnWages < Edition.Bank.MinimumWages)
            return "Review wages and earned income credit outside the transfer range.";
        if (SurtaxTransferIssue() is { } issue) return issue;
        if (NeedsWorkPay && (WorkPaySource is null or "external" || WorkPayIssue(WorkPaySource) != null))
            return "Review employee tips and overtime with “workpay” or complete Schedule 1-A separately.";
        if (Flags.Any(x => x is not ("none" or "children" or "tips" or "overtime")) ||
            Amounts.Any(p => p.Value != 0 && !HasOwnerPay(p.Key)) ||
            !PaymentsReconcile(state))
            return "Check wages, verified deductions and payments. Use “payments W2 INFORMATION OTHER ESTIMATED EXTENSION” for verified federal totals including confirmed box 4 withholding and only Form 8959 line 24 in OTHER. Use “state CA payments ESTIMATES APPLIED EXTENSION” for California amounts beyond box 17. Other withholding, adjustments or credits need separate review.";
        if (count != (Family?.Children ?? 0) || count > 2 ||
            Family != null && (Family is not { Confirmed: true, Others: 0, Limit: null } || Family.Earned == null || WageLine(Family.Earned.Value) != ReviewedEarnedIncome(ReturnWages)) ||
            (activities ? EarnedAmount != 0 : ExpectedEic(ReturnWages, count) != EarnedAmount) ||
            EarnedAmount != 0 && EarnedCreditChildren != count)
            return "Check Schedule 8812 and EIC eligibility independently. Only matching qualifying child and California exemption counts from zero to two are supported.";
        return null;
    }
}
