using System.Globalization;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    // The plan belongs to the return. Hiding the guided view never waives an
    // outstanding item, even after a restart or when using plain chat.
    public sealed class InterviewPlan
    {
        public bool Active { get; set; }
        public int? Jobs { get; set; }
        public int? Properties { get; set; }
        public int? Shares { get; set; }
        public int? Members { get; set; }
    }

    public InterviewPlan? Interview { get; set; }
    internal bool Guided => Interview?.Active == true;
    private int PropertyCount => Activities.Keys.Count(Rental);

    internal string StartInterview()
    {
        if (Interview == null)
        {
            Interview = new();
            RecordsChecked = false;
        }
        Interview.Active = true;
        return InterviewStep();
    }

    private static bool CountKey(string key) => key is "jobs" or "properties" or "k1s" or "members";

    private string? RecordCount(string key, string value)
    {
        if (Interview == null) return "Send “interview” to start a checklist for this case.";
        var (min, max) = key switch
        {
            "jobs" when !Business => (ConfirmedW2.Count, MaxWageStatements),
            "properties" when !Business => (PropertyCount, MaxRentals),
            "k1s" when !Business => (Interests.Count, MaxInterests),
            "members" when Business && Form == "1065" => (Math.Max(2, Partners.Count), MaxPartners),
            _ => (0, -1)
        };
        if (max < 0) return "That count does not apply to this case. Send “interview” for the next step.";
        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int number) || number < min || number > max)
            return $"Enter {key} from {min} to {max}. Existing entries are preserved. Review duplicates separately.";
        switch (key)
        {
            case "jobs": Interview.Jobs = number; break;
            case "properties": Interview.Properties = number; break;
            case "k1s": Interview.Shares = number; break;
            case "members": Interview.Members = number; break;
        }
        RecordsChecked = false;
        return null;
    }

    private IEnumerable<(string Key, string Prompt)> InventoryQuestions()
    {
        if (Interview is not { } plan) yield break;
        if (Business)
        {
            if (Form != "1065") yield break;
            if (PendingSplit is { } offer)
            {
                yield return SplitQuestion(offer);
                yield break;
            }
            if (plan.Members == null || plan.Members < Partners.Count)
                yield return ("members", $"How many members need a K-1 from this partnership? Include every member. Use “members 2” for two. Already entered {Partners.Count}.");
            // A fixed-share proposal requires the operating result first.
            else if (plan.Members > Partners.Count && (!CanSplit || Partners.Count > 0 ||
                Fields().All(f => Amounts.ContainsKey(f.Field))))
                yield return ("add partner", (CanSplit && Partners.Count == 0 ? SplitHelp + " " : "") + $"Enter member {Partners.Count + 1} of {plan.Members} using a new alias. Use “partner” for instructions. Review the allocation against the partnership agreement.");
            yield break;
        }
        if (plan.Jobs == null || plan.Jobs < ConfirmedW2.Count)
            yield return ("jobs", $"How many W-2 statements do you have, including those already confirmed ({ConfirmedW2.Count})? Count both spouses and include typed entries. Use “jobs 1” for one or “jobs 0” for none.");
        if (plan.Properties == null || plan.Properties < PropertyCount)
            yield return ("properties", $"How many rental properties will you report directly? Exclude rentals reported through a K-1. Use “properties 0” for none. Already entered {PropertyCount}.");
        if (plan.Shares == null || plan.Shares < Interests.Count)
            yield return ("k1s", $"How many partnership or S corporation K-1s will you report? Count each recipient separately. Use “k1s 0” for none. Already entered {Interests.Count}.");
        if (plan.Jobs > ConfirmedW2.Count && PendingW2 == null)
            yield return ("upload", $"Attach redacted W-2 {ConfirmedW2.Count + 1} of {plan.Jobs} with “read w2”. Remove names, addresses, IDs, barcodes and account numbers. The configured provider receives the file and chat retains it. " + EntryHelp);
    }

    private IEnumerable<(string Key, string Prompt)> RemainingWorksheets()
    {
        var questions = ActivityQuestions().ToArray();
        bool Defer(string key) => Year == 2025 && Interview != null &&
            (key.EndsWith(" allowed", StringComparison.Ordinal) || key is "passive manual" or "prior review");
        foreach (var q in questions.Where(q => !Defer(q.Key))) yield return q;
        if (!Business && Interview?.Properties > PropertyCount)
            yield return ("add rental", $"Choose a new alias for rental {PropertyCount + 1} of {Interview.Properties}, such as “rental cabin”. Keep addresses and names offline.");
        foreach (var q in OwnershipQuestions()) yield return q;
        if (!Business && Interview?.Shares > Interests.Count)
            yield return ("add k1", $"Enter final K-1 {Interests.Count + 1} of {Interview.Shares}. Use one alias per entity and a separate entry per recipient. Use “k1” for instructions. Keep the partnership's own return separate." +
                (CanImportMember ? " " + ImportHelp : ""));
        foreach (var q in questions.Where(q => Defer(q.Key))) yield return q;
    }

    internal string InterviewStep(string? note = null, string? reviewAction = null)
    {
        if (Interview is not { } plan) return Status();
        static string Tally(int actual, int? target) => $"{actual}/{target?.ToString(CultureInfo.InvariantCulture) ?? "?"}";
        var summary = Business
            ? Form == "1065" ? $"Members {Tally(Partners.Count, plan.Members)}" : "Business"
            : $"W-2s {Tally(ConfirmedW2.Count, plan.Jobs)} · Rentals {Tally(PropertyCount, plan.Properties)} · K-1s {Tally(Interests.Count, plan.Shares)}";
        var pending = Missing().ToList();
        var (key, prompt) = pending.FirstOrDefault();
        if (Year == 2025 && !Business && key != null && key.EndsWith(" confirm") &&
            (key.StartsWith("rental ") || key.StartsWith("k1 ")))
            prompt += " Check last year’s suspended passive losses before finishing this return. " + PriorHelp;
        if (PendingW2 != null)
        {
            key = PendingW2.Review != null ? WageApproval : PossibleDuplicate ? "distinct w2" : "confirm w2";
            prompt = ProposalText;
        }
        if (Year == 2025 && !Business && key == "interest") prompt += " " + BankHelp;
        if (Year == 2025 && !Business && key == "itemized") prompt += " " + ScheduleAHelp;
        if (ItemizationReview != null && key is "state CA base" or "state CA tax")
            prompt += " Use “resident CA compare COUNT” to choose the larger California deduction after review.";
        if (key is "state CA tax" or "state CA base" && !Business && States["CA"].Scope == "resident")
            prompt += " For the California full-year resident worksheet review “resident” first.";
        if (key == "state CA tax" && Business && Form == "1065" && States["CA"].Activity == "llc")
            prompt += " Review “llctax” before using the regular LLC calculation.";
        if (key != null && key.EndsWith(" confirm") && prompt == Hold) key = "activity review";
        if (Year == 2025 && key != null && key.StartsWith("rental ") && key.EndsWith(" expenses"))
            prompt += " For original forms, itemize the other costs by Schedule E line. Use line 19 only for ordinary expenses outside lines 5–18. Give one shared description offline and verify any rental 1099 reporting. Use zero only if none apply.";
        if (Year == 2025 && key != null && key.StartsWith("rental ") && key.EndsWith(" depreciation"))
            prompt += " To calculate a single qualifying residential building, enter the depreciable building basis excluding land, service year and month with the building worksheet. " + HistoryHelp + " For 2025 service this supplies Form 4562. For each qualifying structural improvement include “addition BASIS MONTH” after the building. Use the same 27.5-year method, with at most two new assets per property and separate bases matching the improvement total.";
        if (Year == 2025 && Business && Form == "1065" && key == "add partner")
            prompt += " Check Schedule K line 14 separately. For nonfarm income, use the box 14 worksheet for every member after entering ordinary shares. Check section 199A separately. For one eligible ordinary business review the Statement A worksheet for every partner. For cash-only books with third-party recourse notes or no debt, use “balance cash” to review closing schedules and distributions.";
        if (Year == 2025 && Business && Form == "1065" && key == "expenses")
            prompt += " For original forms, also itemize operating costs with the deductions worksheet.";
        if (Year == 2025 && key is "sswages" or "spousewages")
            prompt += " For the official transfer use only that person's W-2 boxes 3 and 7. Check Form 4137, Form 8919 and railroad pay separately." + SocialReviewPrompt(key);
        if (WholeMemberTax && key == "family earned")
            prompt += $" Check the proposed earned income of {Money(ReviewedEarnedIncome(Income("wages")))} from wages and adjusted box 14 code A earnings less the Schedule SE deduction.";
        if (WholeMemberTax && key == "qbi")
            prompt += $" Verify the section 199A statement for each activity and account for the deductible half of self-employment tax ({Money(FederalIncome(null).Half)}) where attributable.";
        if (Year == 2025 && Business && Form == "1065" && key == "state CA paid" && States["CA"].Activity == "llc")
            prompt += " " + LlcPaymentsHelp;
        if (Year == 2025 && !Business && key == "state CA paid" && States["CA"].Scope == "resident" &&
            ConfirmedW2.Count > 0 && !prompt.Contains(CaliforniaPaymentHelp))
            prompt += " " + CaliforniaPaymentHelp;
        if (key == "payments" && ConfirmedW2.Count > 0)
            prompt += $" Confirmed W-2 withholding totals {Money(ConfirmedW2.Sum(x => x.Boxes.Withheld!.Value))}.";
        if (reviewAction != null)
        {
            key = reviewAction;
            prompt = reviewAction switch
            {
                "upload" => "Attach a clearer redacted copy or enter the boxes from the original.",
                "w2 replace" => "Choose a confirmed form number to correct or use “interview” to resume.",
                _ => "Compare both K-1s with the preview above before adding the member to this return."
            };
        }
        if (WithholdingOnly(key) is { } option)
        {
            var source = key == "payments" ? "federal box 2" : "California box 17";
            prompt += $"\nIf {source} withholding is your only payment for this return, with no other withholding, estimates, applied overpayment or extension payment, review this total. Otherwise use the payment worksheet.\nW-2 payments only · {option}";
        }
        var lead = string.IsNullOrEmpty(note) ? "" : note + "\n\n";
        return $"# Tax interview · {Label}\n\n{lead}{summary} · {pending.Count} open items\n\n" +
            (key == null
                ? "Intake complete. Check the draft and any unresolved exceptions. Nothing has been filed.\n\nNext field · complete"
                : $"{prompt}\n\nNext field · {key}");
    }
}
