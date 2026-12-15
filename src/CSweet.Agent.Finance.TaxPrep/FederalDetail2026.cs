using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    public sealed record PaymentLines(decimal Wages, decimal Information, decimal Other, decimal Estimated, decimal Extension = 0)
    {
        internal decimal Withheld => Wages + Information + Other;
        internal decimal Total => Withheld + Estimated + Extension;
    }
    public PaymentLines? Payments { get; set; }
    public bool PaymentReviewPending { get; set; }

    public sealed record MemberCapital(decimal Start, decimal Contributions, decimal Income, decimal Other, decimal Withdrawals)
    {
        internal decimal End => Start + Contributions + Income + Other - Withdrawals;
    }

    public Dictionary<string, decimal> DeductionLines { get; set; } = [];
    private static readonly Dictionary<string, string> OtherCosts = new()
    {
        ["legal"] = "Legal and accounting", ["bank"] = "Bank fees", ["professional"] = "Professional fees",
        ["insurance"] = "Insurance", ["office"] = "Office expenses", ["utilities"] = "Utilities",
        ["advertising"] = "Advertising", ["travel"] = "Travel", ["software"] = "Software"
    };

    private static readonly string[] OperatingLines = ["9", "11", "12", "13", "14", "15", "17", "18", "19", "20"];
    private decimal Line21 => DeductionLines.Where(pair => OtherCosts.ContainsKey(pair.Key)).Sum(pair => pair.Value);
    private bool DeductionMismatch => DeductionLines.Count != 0 && Amounts.TryGetValue("expenses", out var expenses) &&
        Amounts.TryGetValue("guaranteed", out var guaranteed) && DeductionLines.Values.Sum() + guaranteed != expenses;

    internal static string DetailHelp(string command) => command == "payments"
        ? "For a personal 2025 or 2026 case use “payments W2 FORM1099 OTHER ESTIMATED” for verified Form 1040 lines 25a, 25b, 25c and 26. Include applied prior-year overpayments on 26. For 2025 only, append an optional fifth amount for a federal extension payment on Schedule 3 line 10. Exclude processing fees. Replaces paid. Exclude credits and state payments. Use “paid AMOUNT” to replace the breakdown with a total."
        : "For a 2025 or 2026 partnership use “deductions 9=1000 13=300 bank=40 legal=60”. Replace all operating lines together. Use lines 9, 11–15, 17–20 and supported line 21 categories " +
            string.Join(", ", OtherCosts.Keys) + ". Omitted lines are zero. Exclude guaranteed payments and depreciation. Reconcile against expenses including line 10. Use “deductions clear” to drop the breakdown.";

    // Keep long bare numbers out of chat. Only grouped dollar amounts may
    // exceed the ordinary input limit, and only on the partnership worksheet.
    private static bool PartnershipAmount(string raw, out decimal amount, bool signed = false)
    {
        bool negative = signed && raw.StartsWith('-');
        string text = negative ? raw[1..] : raw;
        if (!Amount(text, out amount) &&
            !(Regex.IsMatch(text, @"^\$?[1-9][0-9]{2},[0-9]{3},[0-9]{3}(?:\.[0-9]{1,2})?$") &&
              decimal.TryParse(text.TrimStart('$'), NumberStyles.AllowThousands | NumberStyles.AllowDecimalPoint,
                  CultureInfo.InvariantCulture, out amount))) return false;
        if (negative) amount = -amount;
        return true;
    }

    private string? AnswerDetail(string text)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (!HasReturnEdition || words.Length < 2) return DetailHelp(words[0]);
        if (words[0] == "payments")
        {
            decimal extension = 0;
            if (Business || words.Length is not (5 or 6) ||
                words.Length == 6 && (Year != 2025 || !Amount(words[5], out extension)) ||
                !Amount(words[1], out var w2) || !Amount(words[2], out var info) ||
                !Amount(words[3], out var other) || !Amount(words[4], out var estimated)) return DetailHelp("payments");
            var next = new PaymentLines(w2, info, other, estimated, extension);
            if (next.Total > 99_999_999.99m) return "Payment total exceeds the supported range. No change.";
            if (ConfirmedW2.Count > 0 && w2 != ConfirmedW2.Sum(x => x.Boxes.Withheld))
                return "Line 25a differs from confirmed W-2s. Review the originals with “review w2s” first. No change.";
            Payments = next;
            PaymentReviewPending = false;
            Amounts["paid"] = next.Total;
        }
        else
        {
            if (Form != "1065") return DetailHelp("deductions");
            Dictionary<string, decimal> lines = [];
            if (words is not [_, "clear"])
            {
                foreach (string entry in words.Skip(1))
                    if (entry.Split('=') is not [var key, var value] ||
                        !(OperatingLines.Contains(key) || OtherCosts.ContainsKey(key)) ||
                        !PartnershipAmount(value, out var amount) || !lines.TryAdd(key, amount))
                        return DetailHelp("deductions");
                if (lines.Values.Sum() > 999_999_999.99m) return "Costs exceed the supported range. No change.";
            }
            if (States.TryGetValue("CA", out var ca)) ca.DeductedAnnualTax = null;
            DeductionLines = lines;
        }
        RecordsChecked = false;
        return null;
    }

    private void DetailDraft(StringBuilder output)
    {
        if (Payments is { } p && !PaymentReviewPending)
            output.AppendLine($"Federal payments · 25a {Money(p.Wages)} · 25b {Money(p.Information)} · 25c {Money(p.Other)} · 25d {Money(p.Withheld)} · 26 {Money(p.Estimated)}." +
                (p.Extension > 0 ? $" Schedule 3 line 10 and Form 1040 line 31 · extension {Money(p.Extension)}." : ""));
        if (DeductionLines.Count > 0)
        {
            foreach (var line in OperatingLines)
                if (DeductionLines.TryGetValue(line, out var amount)) output.AppendLine($"- Form 1065 line {line} · {Money(amount)}");
            output.AppendLine($"Form 1065 line 21 · Other deductions · {Money(Line21)}");
            foreach (var (key, name) in OtherCosts)
                if (DeductionLines.TryGetValue(key, out var amount)) output.AppendLine($"- {name} · {Money(amount)}");
            output.AppendLine("Verify deductibility, statements, limits and classification. Each cost belongs on one line only.");
        }
        foreach (var (alias, partner) in Partners.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            if (partner.Services is decimal services)
                output.AppendLine($"- {alias} · 4a services {Money(services)} · 4b capital {Money(partner.Guaranteed - services)}");
            if (Year == 2025 && partner.Statement is { } statement)
                output.AppendLine($"- {alias} · K-1 box 20 Z* STMT · Statement A ordinary income {Money(partner.Ordinary)} before partner adjustments · W-2 wages {Money(statement.Wages)} · UBIA {Money(statement.Ubia)}.");
            if (partner.SelfEmployment is { } employment)
                output.AppendLine($"- {alias} · K-1 box 14 · code A {Money(employment.Net)} · code C {Money(employment.Gross)}. Compare with the partnership SE worksheet.");
            if (partner.Terms is { } terms)
                output.AppendLine($"- {alias} · Fixed profit {terms.Profit}%, loss {terms.Loss}%, capital {terms.Capital}% · nonrecourse {Money(terms.NonrecourseStart)} to {Money(terms.NonrecourseEnd)} · qualified {Money(terms.QualifiedStart)} to {Money(terms.QualifiedEnd)} · recourse {Money(terms.RecourseStart)} to {Money(terms.RecourseEnd)}.");
            if (partner.Capital is { } capital)
                output.AppendLine($"- {alias} · Item L · beginning {Money(capital.Start)} · contributed {Money(capital.Contributions)} · current net {Money(capital.Income)} · other {Money(capital.Other)} · withdrawals {Money(capital.Withdrawals)} · ending {Money(capital.End)}. Check tax capital against Schedule M-2. Review outside basis separately.");
        }
    }
}
