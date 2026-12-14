using System.Globalization;
using System.Text;
using CSweet.TaxEngine.Calculations;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    public sealed record BankReview(InterestPayer[] Payers, string RuleId, bool Confirmed);
    public BankReview? BankStatements { get; set; }

    internal const string BankHelp =
        "Use “bankinterest 1200.25 400:96” for two payers. Enter each domestic taxable bank interest amount in source order, " +
        "adding :WITHHELD for federal backup withholding from box 4. Combine statements from the same payer. " +
        "Use only ordinary amounts taxable in full federally and in California. Keep names and account numbers offline. " +
        "Review other boxes, exempt interest, bonds, adjustments, nominees, foreign accounts or trusts, state withholding and seller financing separately. " +
        "Use “bankinterest clear” to withdraw the list.";

    private InterestResult? ReviewedBankInterest
    {
        get
        {
            if (Year != 2025 || Business || BankStatements is not { Confirmed: true } b || b.RuleId != Edition.Fingerprint) return null;
            try
            {
                var totals = BankInterest.Calculate(Edition.Bank, b.Payers);
                return totals.Line2b == Income("interest") ? totals : null;
            }
            catch (InvalidDataException) { return null; }
        }
    }

    internal string BankSummary()
    {
        if (BankStatements is not { } b) return "Interest worksheet cleared. Enter the replacement amounts or “interest 0” if none.";
        var totals = BankInterest.Calculate(Edition.Bank, b.Payers);
        var rows = b.Payers.Select((p,i) => $"Payer {i+1} · interest {Money(p.Taxable)} · federal withholding {Money(p.Withheld)}");
        return string.Join("\n", rows) +
            $"\nForm 1040 line 2b {Money(totals.Line2b)} · total bank interest {Money(totals.Taxable)} · box 4 total {Money(totals.Withheld)}. " +
            (totals.NeedsScheduleB ? "Schedule B required. Add payer names in order offline." : "Interest alone is below or at the Schedule B threshold.");
    }

    private string? BankIssue()
    {
        if (BankStatements is not { } b) return null;
        const string stale = "Check the amounts and enter the bank interest list again. " + BankHelp;
        if (Business || Year != 2025 || b.RuleId != Edition.Fingerprint) return stale;
        try
        {
            var totals = BankInterest.Calculate(Edition.Bank, b.Payers);
            if (totals.Line2b != Income("interest")) return stale;
            if (!b.Confirmed) return BankSummary() +
                "\nConfirm only if complete, with no other Schedule B triggers, foreign accounts, signature authority or foreign trusts. Use “bankinterest confirm”.";
        }
        catch (InvalidDataException) { return stale; }
        return null;
    }

    private string? AnswerBank(string text)
    {
        if (Year != 2025 || Business) return "The bank interest worksheet requires a 2025 personal case.";
        if (text == "bankinterest confirm")
        {
            if (BankStatements is not { } old) return BankHelp;
            BankStatements = old with { Confirmed = true };
            if (BankIssue() is { } error)
            {
                BankStatements = old;
                return error;
            }
            RecordsChecked = false;
            return null;
        }
        if (text == "bankinterest clear")
        {
            if (BankStatements == null) return "No active bank interest worksheet.";
            BankStatements = null;
            Amounts.Remove("interest");
        }
        else
        {
            var fields = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length < 2 || fields.Length - 1 > Edition.Bank.PayerRows) return BankHelp;
            var payers = new List<InterestPayer>();
            foreach (var field in fields.Skip(1))
            {
                var pair = field.Split(':');
                decimal withheld = 0;
                if (pair.Length > 2 || !Amount(pair[0], out var taxable) ||
                    pair.Length == 2 && !Amount(pair[1], out withheld)) return BankHelp;
                payers.Add(new(taxable, withheld));
            }
            InterestResult totals;
            try { totals = BankInterest.Calculate(Edition.Bank, payers); }
            catch (InvalidDataException ex) { return ex.Message; }
            BankStatements = new(payers.ToArray(), Edition.Fingerprint, false);
            Amounts["interest"] = totals.Line2b;
        }
        InvalidateDependentReview();
        if (States.TryGetValue("CA", out var state)) DropCalculation(state);
        RecordsChecked = false;
        return null;
    }

    private void WriteBankEvidence(StringBuilder output)
    {
        if (BankStatements is not { } b) return;
        output.AppendLine(BankSummary());
        output.AppendLine("CA-INT/1 " + string.Join(" ", b.Payers.Select(p =>
            FormattableString.Invariant($"{p.Taxable:0.00},{p.Withheld:0.00}"))));
    }
}
