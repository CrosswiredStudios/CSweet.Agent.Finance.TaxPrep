using System.Text;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    // Form 1040 Schedule 8812 (2026). Only reviewed counts belong in chat.
    public sealed class FamilySheet
    {
        public int Children { get; init; }
        public int Others { get; init; }
        public decimal? Earned { get; set; }
        public decimal? Limit { get; set; }
        public decimal? Line25 { get; set; }
        public decimal? Line21 { get; set; }
        public decimal? Line22 { get; set; }
        public decimal? Line24 { get; set; }
        public bool Confirmed { get; set; }
    }

    public FamilySheet? Family { get; set; }
    internal string OrganizerStatus()
    {
        if (Business) return $"Member allocations recorded · {Partners.Count}. Use “filing packet” for the reconciliation.";
        string counts = Family == null ? "" : $"Qualifying children · {Family.Children}. Other dependents · {Family.Others}. Family review · {(Family.Confirmed ? "confirmed" : "pending")}. ";
        return counts + $"K-1 entries · {Interests.Count} ({Interests.Values.Count(x => x.Confirmed)} confirmed). Use “questions” for remaining checks.";
    }
    private const string FamilyHelp = """
        Use “family 2 1” for two qualifying children under 17 with required SSNs and one different eligible other dependent. Use verified counts only. No names, birth dates or IDs. “family remove” clears these counts.
        Check relationship, age at year end, residence, support, dependent status, joint return, citizenship, tax ID rules for filers and dependents, custody, competing claims and prior disallowance. Review child care, education and EITC separately.
        This estimate assumes no Schedule 8812 line 2 additions, no Form 2555, no Puerto Rico exception and ordinary federal tax. Exclude lines 19 and 28 of Form 1040 from “credits” and “paid”. Use “family confirm” only after these checks. Use “research 8812” to inspect the year-specific form.
        """;

    internal void InvalidateDependentReview()
    {
        Qbi = null;
        EarnedCreditChildren = null;
        if (Family == null) return;
        Family.Confirmed = false;
        Family.Limit = Family.Earned = Family.Line25 = null;
        Family.Line21 = Family.Line22 = Family.Line24 = null;
    }

    private string? AnswerFamily(string text)
    {
        if (Business || !HasReturnEdition) return "The family calculation requires a personal 2025 or 2026 case.";
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        static bool Count(string word, out int n) => int.TryParse(word, System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out n) && n is >= 0 and <= 30;
        if (words is [_, "remove"])
        {
            Family = null;
            Flags = Flags.Where(x => x != "children").ToArray();
        }
        else if (words is [_, var a, var b] && Count(a, out int children) && Count(b, out int others)
            && children + others is > 0 and <= 30)
        {
            Family = new() { Children = children, Others = others };
            Flags = Flags.Except(["none"]).Append("children").Distinct().ToArray();
        }
        else if (Family == null) return FamilyHelp;
        else if (words is [_, "confirm"])
        {
            if (!Flags.Contains("children")) return "Include children in the review topics or use “family remove”.";
            if (Filing is "" or "separate" || !Amounts.ContainsKey("paid") || !Amounts.ContainsKey("credits"))
                return "Verify filing status, credits and paid first. Separate filing requires additional review.";
            if (FamilyQuestions().Any(q => q.Key != "family confirm"))
                return "Complete the open Schedule 8812 fields first. Use “questions”.";
            Family.Confirmed = true;
        }
        else if (words is [_, "payroll", var l21, var l22, var l24] && Amount(l21, out var n21) &&
                 Amount(l22, out var n22) && Amount(l24, out var n24))
        {
            Family.Line25 = Math.Max(0, n21 + n22 - n24);
            (Family.Line21, Family.Line22, Family.Line24) = (n21, n22, n24);
            Family.Confirmed = false;
        }
        else if (words is [_, "earned" or "limit", var value] && Amount(value, out var amount))
        {
            if (words[1] == "earned") Family.Earned = amount;
            else Family.Limit = amount;
            Family.Confirmed = false;
        }
        else return FamilyHelp;
        RecordsChecked = false;
        return null;
    }

    private IEnumerable<(string Key, string Prompt)> FamilyQuestions()
    {
        if (!HasReturnEdition || Business) yield break;
        if (Family == null)
        {
            if (Flags.Contains("children")) yield return ("family", FamilyHelp);
            yield break;
        }
        if (Amounts.GetValueOrDefault("credits") > 0 && Family.Limit == null)
            yield return ("family limit", "Enter the reviewed Schedule 8812 line 13 after other credits using “family limit AMOUNT”. Check ordering on Worksheet A.");
        if (Family.Children > 0 && Family.Earned == null)
            yield return ("family earned", "Use “family earned AMOUNT” for reviewed Schedule 8812 line 18a earned income. Check self-employment and combat pay. Do not use AGI.");
        if (Family.Children >= 3 && Family.Line25 == null)
            yield return ("family payroll", "Use “family payroll LINE21 LINE22 LINE24” for the alternative additional credit test. Check taxes for both spouses and EITC.");
        if (!Family.Confirmed || !Flags.Contains("children"))
            yield return ("family confirm", $"{Family.Children} qualifying children and {Family.Others} other dependents. " + FamilyHelp +
                (Year == 2025 && Family.Children > 0 && States.ContainsKey("CA")
                    ? " Check W-2 box 10 and work-related care for children under 13. Keep receipts and provider IDs for the private Form 2441 review in eligible California kits. Exclude credits calculated there from this estimate."
                    : ""));
    }

    // Line 13 is an estimate only for the ordinary-tax case with no competing credits.
    private (decimal Nonrefundable, decimal Additional) FamilyCredit(decimal agi, decimal available, StringBuilder? output, ReviewForms? forms = null)
    {
        if (!HasReturnEdition || Family is not { Confirmed: true } f) return (0, 0);
        var rules = Edition.Family;
        decimal amount = rules.Child * f.Children + rules.Other * f.Others;
        decimal threshold = Filing == "joint" ? rules.JointThreshold : rules.Threshold;
        decimal excess = rules.Step * decimal.Ceiling(Math.Max(0, agi - threshold) / rules.Step);
        decimal reduction = rules.Reduction * excess / rules.Step;
        decimal after = Math.Max(0, amount - reduction);
        decimal limit = Math.Min(available, f.Limit ?? available);
        decimal used = Math.Min(after, limit);
        decimal remaining = Math.Min(after - used, f.Children * rules.Refundable);
        decimal? earned = f.Earned is decimal value ? WageLine(value) : null;
        decimal earnedTest = Cents(rules.EarnedRate * Math.Max(0, (earned ?? 0) - rules.EarnedFloor));
        decimal refundable = Math.Min(remaining, Math.Max(earnedTest, f.Children >= 3 ? f.Line25 ?? 0 : 0));
        if (forms != null)
        {
            bool alternative = f.Children >= 3 && remaining > earnedTest;
            forms.Add("8812", ("1", agi), ("2d", 0), ("3", agi), ("4", f.Children), ("5", rules.Child * f.Children),
                ("6", f.Others), ("7", rules.Other * f.Others), ("8", amount), ("9", threshold), ("10", excess),
                ("11", reduction), ("12", after), ("13", limit), ("14", used), ("16a", after - used),
                ("count", after > used ? f.Children : null), ("16b", after > used ? rules.Refundable * f.Children : null),
                ("17", remaining > 0 ? remaining : null), ("18a", remaining > 0 ? earned : null),
                ("19", remaining > 0 && earned > rules.EarnedFloor ? earned - rules.EarnedFloor : null), ("20", remaining > 0 ? earnedTest : null),
                ("21", alternative ? f.Line21 : null), ("22", alternative ? f.Line22 : null),
                ("23", alternative ? f.Line21 + f.Line22 : null), ("24", alternative ? f.Line24 : null),
                ("25", alternative ? f.Line25 : null), ("26", alternative ? Math.Max(earnedTest, f.Line25!.Value) : null),
                ("27", remaining > 0 ? refundable : null));
            if (alternative && f.Line21 == null)
                forms.Notes.AppendLine("Older payroll review. Re-enter family payroll to show lines 21–24.");
        }
        output?.AppendLine($"[{Year} Schedule 8812]({IrsForm("f1040s8")}) · line 4 {f.Children} · line 6 {f.Others} · line 8 {Money(amount)} · phaseout {Money(reduction)} · line 12 {Money(after)} · estimated limit {Money(limit)}.");
        output?.AppendLine($"Form 1040 line 19 {Money(used)} · line 28 {Money(refundable)}. Verify Worksheet A, the earned income computation and all eligibility tests.");
        return (used, refundable);
    }
}
