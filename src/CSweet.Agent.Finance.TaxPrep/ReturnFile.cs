using System.Globalization;
using System.Text.RegularExpressions;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    public int Year { get; init; }
    public bool Business { get; init; }
    public string Entity { get; set; } = "";
    public string Filing { get; set; } = "";
    public bool StatesConfirmed { get; set; }
    public string LastPublicationArea { get; set; } = "";
    public Dictionary<string, StateSheet> States { get; set; } = [];
    public Dictionary<string, decimal> Amounts { get; set; } = [];
    public Dictionary<string, decimal> Comparison { get; set; } = [];
    public string[] Flags { get; set; } = [];
    public bool RecordsChecked { get; set; }
    public string? ReviewedRules { get; set; }
    public bool Paused { get; set; }
    public DateTimeOffset NextContact { get; set; }
    public Guid? Request { get; set; }
    public Guid? FromOfficer { get; set; }
    public Guid? Offered { get; set; }
    public Dictionary<Guid, Guid> Documents { get; set; } = [];
    public string Alias { get; init; } = "";
    internal string AliasSuffix => Alias.Length == 0 ? "" : " " + Alias;
    internal static string CaseKey(string kind, int year, string alias) =>
        $"{kind}-{year}" + (alias.Length == 0 ? "" : "-" + alias);
    internal string Label => $"{(Business ? "business" : "personal")} {Year}{AliasSuffix}";
    internal string Form => !Business ? "1040" : Entity switch
    {
        "sole proprietor" => "1040sc",
        "c corp" => "1120",
        "s corp" => "1120s",
        "partnership" => "1065",
        _ => ""
    };
    internal sealed class StateSheet
    {
        public string Scope { get; set; } = "";
        public string Filing { get; set; } = "";
        public string Activity { get; set; } = "";
        public string TaxCode { get; set; } = "";
        public Dictionary<string, decimal> Lines { get; set; } = [];
        public RateRow? Row { get; set; }
        public decimal? DeductedAnnualTax { get; set; }
        public LlcPayments? Payments568 { get; set; }
        public CaliforniaPayments? Payments540 { get; set; }
        public bool WageReviewPending { get; set; }
        public bool WageLiabilityPending { get; set; }
        public bool CaliforniaReviewPending { get; set; }
        public StateCalculation? Calculation { get; set; }
        public bool WageDifferenceChecked { get; set; }
        internal void InvalidateWageReview()
        {
            WageReviewPending = Lines.ContainsKey("paid");
            WageLiabilityPending = Lines.ContainsKey("tax");
            WageDifferenceChecked = false;
        }
    }
    internal sealed record RateRow(decimal Floor, decimal FixedTax, decimal Percent);

    internal string? PriorProfile(ReturnFile prior)
    {
        if (Amounts.Count > 0 || Entity != "" || Filing != "" || StatesConfirmed || Flags.Length != 0 || Activities.Count > 0 || PendingW2 != null || Family != null || Interests.Count > 0)
            return "Use prior details only on a new case. Existing answers are preserved.";
        Entity = prior.Entity;
        Filing = prior.Filing;
        Flags = prior.Flags.ToArray();
        foreach (var code in prior.States.Keys) States.TryAdd(code, new());
        return null;
    }
    internal static string Money(decimal n) => n.ToString("N2", CultureInfo.InvariantCulture) + " USD";
    private static bool Amount(string text, out decimal n)
    {
        n = 0;
        return Regex.IsMatch(text, @"^\$?(?:\d+|\d{1,3}(?:,\d{3})+)(?:\.\d{1,2})?$") &&
            decimal.TryParse(text.TrimStart('$'), NumberStyles.AllowThousands | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out n)
            && n <= 99999999.99m;
    }
    private IEnumerable<(string Field, string Question)> Fields()
    {
        if (Business)
        {
            yield return ("receipts", "Gross receipts before returns, excluding loans and transfers?");
            yield return ("returns", "Customer returns and allowances?");
            yield return ("cogs", "Reviewed cost of goods sold, excluding costs counted elsewhere?");
            yield return ("other", "Other ordinary business income?");
            yield return ("expenses", "Deductible operating expenses after business-use limits, excluding COGS and depreciation?");
            yield return ("depreciation", "Approved depreciation and expensing after limits?");
            if (TrackPartners) yield return ("guaranteed", "Form 1065 line 10 guaranteed payments included in expenses? Do not subtract these twice.");
            if (Form == "1120")
            {
                yield return ("additions", "Other taxable adjustments increasing federal income?");
                yield return ("reductions", "Reviewed special deductions and reductions after limits?");
            }
            if (Form != "1120") yield break;
        }
        else
        {
            yield return ("wages", "Total wages from W-2 box 1?");
            yield return ("interest", "Taxable interest?");
            yield return ("other", "Other ordinary income excluding wages, interest, rental and K-1 worksheets and sole proprietor earnings?");
            yield return ("profit", "Schedule C net profit for one proprietor? Report losses for separate review.");
            if (PrimaryProfit > 0)
                yield return ("sswages", "Primary filer's Schedule SE line 8d wages already subject to the cap? Assign manual trade profit to this filer only.");
            if (SpouseProfit > 0)
                yield return ("spousewages", "Spouse's own Schedule SE line 8d wages already subject to the cap?");
            yield return ("adjustments", "Reviewed income adjustments other than half of self-employment tax?");
            yield return ("itemized", "Allowable Schedule A total after limits?");
            yield return ("extra", Year == 2026 ? "Other verified deductions after AGI, including applicable qualified business income. Exclude amounts modeled separately for Schedule 1-A and nonitemizer charity." : Interview != null && Year == 2025 && HasBusinessIncomeSources
                ? "Other verified deductions after AGI? Enter zero for the built-in simplified QBI worksheet. If already calculated externally, include the reviewed QBI deduction here. Keep Schedule 1-A separate."
                : "Other verified deductions after AGI, including qualified business income if applicable?");
            if (HasReturnEdition)
            {
                if (Flags.Intersect(["tips", "overtime", "senior", "vehicle"]).Any())
                    yield return ("magiadds", "Confirmed Schedule 1-A line 2e additions to AGI? Check exclusions and ensure extra excludes all Schedule 1-A amounts.");
                if (Flags.Contains("tips")) yield return ("tips", "Qualified tips from Schedule 1-A (2025 line 6, 2026 line 8) after eligibility and net income limits? Check the listed occupation, tip records and any multiple-employer worksheet.");
                if (Flags.Contains("overtime")) yield return ("overtime", "Qualified overtime premium from Schedule 1-A (2025 line 14c, 2026 line 20)? Check payroll records for the FLSA-required premium. Exclude regular pay and state-only overtime.");
                if (Flags.Contains("vehicle")) yield return ("carinterest", "Qualified personal vehicle loan interest from Schedule 1-A (2025 line 23, 2026 line 29) after removing business amounts?");
                if (Flags.Contains("senior"))
                {
                    yield return ("aged", "How many taxpayers qualify for the additional standard deduction for age?");
                    yield return ("enhanced", "How many of those taxpayers qualify for the Schedule 1-A enhanced deduction? Confirm eligibility offline.");
                }
                if (Flags.Contains("blind")) yield return ("blindcount", "How many taxpayers qualify for the additional standard deduction for blindness?");
                if (Year == 2026 && Flags.Contains("charity")) yield return ("cashgifts", "Eligible nonitemizer cash gifts to qualifying organizations? Include eligible gifts in the separate itemized total only after its own limits.");
            }
        }
        yield return ("credits", "Verified usable nonrefundable credits? Exclude any credit calculated in the family worksheet.");
        yield return ("paid", "Total federal withholding, estimated payments and refundable credits? Exclude any additional child credit calculated here.");
    }

    private IEnumerable<(string Key, string Prompt)> Missing()
    {
        if (PendingW2 != null) yield return ("w2", Confirmation);
        if (PendingMember is { } offer)
            yield return ($"k1 {offer.Key} preview {offer.Member}", $"A K-1 preview for {offer.Key} is waiting. Use the import command in the preview, request a fresh preview or send “k1 cancel” to discard it.");
        foreach (var q in SurtaxQuestions()) yield return q;
        if (PaymentReviewPending) yield return ("payments", "The W-2 inputs changed. Review each component again with “payments” or replace the combined total using “paid AMOUNT”.");
        if (CoveredWageConflict() is { } conflict) yield return conflict;
        if (WageMismatch) yield return ("w2", "Resolve conflicting wages and paid totals, or use “clear w2s” to remove the forms and both amounts.");
        if (WageCodes.Except(States.Keys).Any()) yield return ("states", RestoreWageStates());
        else if (!StatesConfirmed) yield return ("states", Business ? "Where was the business formed and where did it have sales, staff or property? Use “states CA OR”." :
            "Where did you live, work or receive income? Use state codes like “states CA OR” or “states none”.");
        if (Business && Entity == "") yield return ("entity", "Which federal classification applies? Use sole proprietor, partnership, S corp or C corp. Confirm the election for an LLC.");
        if (!Business && Filing == "") yield return ("filing", "Filing status? Use single, joint, separate, head of household or surviving spouse.");
        foreach (var q in InventoryQuestions()) yield return q;
        foreach (var q in RemainingWorksheets()) yield return q;
        foreach (var q in RequiredSurtaxReviews()) yield return q;
        if (BankIssue() is { } interestIssue) yield return ("bankinterest", interestIssue);
        if (ReviewedBankInterest is { } bank && (Payments?.Information ?? 0) != bank.Withheld)
            yield return ("payments", $"Reconcile 1099 withholding to the confirmed box 4 total {Money(bank.Withheld)} using “payments W2 INFORMATION OTHER ESTIMATED EXTENSION”.");
        foreach (var q in Fields())
        {
            if (q.Field == "paid" && Interview != null && !Business && Payments == null)
                yield return ("payments", DetailHelp("payments"));
            else if (!Amounts.ContainsKey(q.Field) && !(q.Field == "profit" && HasTrade))
                yield return (q.Field, q.Question);
        }
        if (Flags.Length == 0) yield return ("review", Business ?
            "Which topics need review? Use “review vehicle office assets payroll owners” or “review none”." :
            "Which topics need review? Use “review children education retirement health charity senior tips overtime vehicle investments dependent blind” or “review none”.");
        if (Business && Flags.Contains("vehicle") && Year is 2025 or 2026)
        {
            if (!Comparison.ContainsKey("miles1")) yield return ("miles1", "Documented business miles from January through June?");
            if (!Comparison.ContainsKey("miles2")) yield return ("miles2", "Documented business miles from July through December?");
            if (!Comparison.ContainsKey("actual")) yield return ("actual", "Allowable business share of actual vehicle costs for comparison?");
        }
        if (NeedsWorkPay && WorkInputsPresent && WorkPaySource == null) yield return ("workpay", WorkPayQuestion());
        if (DeductionIssue() is { } deductionIssue) yield return ("schedulea", deductionIssue);
        foreach (var q in QbiQuestions()) yield return q;
        foreach (var q in FamilyQuestions()) yield return q;
        if (AskEarned && EarnedCreditChildren == null) yield return ("eic", EarnedHelp);
        foreach (var (code, s) in States)
        {
            if (s.Scope == "") yield return ("state " + code, Business ? "Enter nexus, review or exempt after checking the state filing rules." :
                "Enter resident, nonresident, part-year, review or exempt after checking filing rules.");
            if (s.Scope is "exempt") continue;
            if (StateCalculationIssue(code, s) is string issue) yield return ("state " + code, issue);
            if (s.Scope is "review") yield return ("state " + code, "Confirm the filing obligation with the authority.");
            bool general = Year != 2026 || !(Territory(code) || Alternative(code, Business));
            bool caPartnership = HasReturnEdition && code == "CA" && Form == "1065" && s.Scope == "nexus";
            if (caPartnership && s.Activity == "")
                yield return ("state CA activity", "Use “state CA activity llc” only for an LLC subject to the regular annual tax and fee. Use “state CA activity partnership” for a non-LLC partnership or “state CA activity special” after separate review of exceptions.");
            if (caPartnership && s.Activity == "llc" && !s.Lines.ContainsKey("revenue"))
                yield return ("state CA revenue", CaliforniaIncome);
            bool needsBase = general && !(caPartnership && s.Activity == "llc") || Year == 2026 && Business && code is "TX" or "NV" or "OH" or "WA";
            if (needsBase && !s.Lines.ContainsKey("base")) yield return ("state " + code + " base", Year == 2026 ? BasisNote(code) + " What is the reviewed base?" : "State taxable base from the state worksheet after sourcing, allocation and adjustments?");
            if (Year == 2026 && Form == "1120" && code == "NJ" && !s.Lines.ContainsKey("entire"))
                yield return ("state NJ entire", "What is the entire net income before apportionment?");
            if (Year == 2026 && Business && code is "TX" or "WA" or "NV" && s.Activity == "")
                yield return ("state " + code + " activity", code switch
                {
                    "TX" => "Franchise activity · retail, wholesale, general or review?",
                    "WA" => "B&O classification · retail, manufacturing, service or review?",
                    _ => "Commerce category · Nevada return NAICS category, retail, professional or review?"
                });
            if (Year == 2026 && Business && code == "TX" && s.Activity != "review" && !s.Lines.ContainsKey("revenue"))
                yield return ("state TX revenue", "Annualized total revenue for the Texas report year?");
            if (Year == 2026 && Business && code == "WA" && s.Activity == "service" && !s.Lines.ContainsKey("prior"))
                yield return ("state WA prior", "Prior-year taxable service income including any required affiliate totals?");
            if (Year == 2026 && !Business && code is "NY" or "CT" && s.Scope == "resident" && !s.Lines.ContainsKey("agi"))
                yield return ("state " + code + " agi", "State adjusted gross income for the rate recapture worksheet?");
            if (Year == 2026 && Territory(code) && s.Scope is "resident" or "nexus")
                foreach (var q in TerritoryQuestions(code, s)) yield return q;
            if (caPartnership && s.CaliforniaReviewPending) yield return ("state CA tax", "Recheck the California entity obligation and re-enter “state CA tax AMOUNT” after review.");
            else if (s.WageLiabilityPending) yield return ("state " + code + " tax", $"Recheck {code} liability after the wage change. Re-enter “state {code} tax AMOUNT” after review.");
            else if (!s.Lines.ContainsKey("tax")) yield return ("state " + code + " tax", "Reviewed total liability after credits, including additional taxes?");
            if (PaymentCheck(code, s) is { } reason) yield return ("state " + code + " paid", reason);
            else if (!s.Lines.ContainsKey("paid")) yield return ("state " + code + " paid", "Total state withholding, payments and refundable credits?");
        }
        foreach (var q in MissingLocal()) yield return q;
        if (RecordsChecked && TaxEdition.Years.Contains(Year) && ReviewedRules != Edition.Fingerprint)
            yield return ("records", "Tax rules changed since review. Reconcile the new draft before saying “records checked” again.");
        else if (!RecordsChecked) yield return ("records", (LossReviewPending ? "Recheck allowed losses, passive limits and carryovers across activities. " : "") +
            "Have you checked the full year against supporting records, applicable local taxes and prior returns? Say “records checked” after verification.");
    }
    internal string? Next()
    {
        var q = Missing().FirstOrDefault();
        return q.Key == null ? null : $"{q.Prompt} ({q.Key})";
    }
    internal string Questions() => string.Join("\n", Missing().Select(q => $"- {q.Key} — {q.Prompt}").DefaultIfEmpty("Intake complete. Review the draft and unresolved exceptions."));
    internal string Status() => $"{Label} case · {Entity}{Filing} · {string.Join(", ", States.Keys)}\n" +
        string.Join("\n", Amounts.Select(x => $"{x.Key} {Money(x.Value)}")) + "\n" +
        (Next() ?? "Intake complete. Request “draft” for review.") + (Paused ? " Follow-ups paused." : "");

    internal string? Answer(string text)
    {
        var countParts = text.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        if (countParts.Length == 2 && CountKey(countParts[0])) return RecordCount(countParts[0], countParts[1]);
        if (text == "workpay" || text.StartsWith("workpay ")) return AnswerWorkPay(text);
        if (text == "bankinterest" || text.StartsWith("bankinterest ")) return AnswerBank(text);
        if (text == "schedulea" || text.StartsWith("schedulea ")) return AnswerScheduleA(text);
        if (text.StartsWith("passive ")) return AnswerPassive(text);
        if (text.StartsWith("qbi ")) return AnswerQbi(text);
        if (text.StartsWith("medicare ") || text.StartsWith("niit ")) return AnswerSurtax(text);
        if (text.StartsWith("resident ") || text.StartsWith("llctax ")) return AnswerStateCalculation(text);
        if (text == "state ca annualtax" || text.StartsWith("state ca annualtax ")) return RecordAnnualTax(text);
        if (text == "state ca llcpayments" || text.StartsWith("state ca llcpayments ")) return RecordLlcPayments(text);
        if (text == "state ca payments" || text.StartsWith("state ca payments ")) return RecordCaliforniaPayments(text);
        if (text.StartsWith("se wages ", StringComparison.Ordinal)) return ApproveSocialWages(text);
        if (text.StartsWith("payments only ", StringComparison.Ordinal)) return ReviewWithholdingOnly(text);
        if (text.StartsWith("payments ") || text.StartsWith("deductions ")) return AnswerDetail(text);
        if (Regex.IsMatch(text, @"^(rental|trade)( |$)")) return ChangeActivity(text);
        if (text == "eic" || text.StartsWith("eic ")) return AnswerEarned(text);
        if (text.StartsWith("family ")) return AnswerFamily(text);
        if (text == "balance" || text.StartsWith("balance ")) return AnswerBalance(text);
        if (text.StartsWith("k1 ") || text.StartsWith("partner ")) return AnswerOwnership(text);
        if (text.StartsWith("local ")) return RecordLocal(text);
        if (text == "records checked")
        {
            if ((Interview != null || PendingMember != null) && Missing().FirstOrDefault() is { Key: not null and not "records" } open)
                return "Finish the checklist before confirming the records. " + open.Prompt;
            ReviewedRules = TaxEdition.Years.Contains(Year) ? Edition.Fingerprint : null;
            RecordsChecked = true;
            return null;
        }
        var keys = Fields().Select(x => x.Field).Concat(["states", "filing", "entity", "review", "miles1", "miles2", "actual"])
            .Concat(States.Keys.SelectMany(k => new[] { "", " base", " paid", " tax", " additions", " reductions", " federal", " allocation", " bracket", " credits", " additional", " filing", " activity", " prior", " revenue", " entire", " agi", " code", " wages", " surtaxbase" }.Select(s => "state " + k.ToLowerInvariant() + s)))
            .OrderByDescending(k => k.Length);
        string? field = keys.FirstOrDefault(k => text.StartsWith(k + " ") || text.StartsWith(k + ":") || text.StartsWith(k + "="));
        var value = field == null ? text : text[field.Length..].TrimStart(' ', ':', '=');
        field ??= Missing().FirstOrDefault().Key?.ToLowerInvariant();
        const string invalid = "I could not record that answer. Use “questions” for the expected fields. Enter nonnegative USD totals up to 99,999,999.99 with at most two decimals. Keep losses and complex items for separate review.";
        if (field == null) return invalid;
        if (CountKey(field)) return RecordCount(field, value);
        if (field == "qbi" || field.StartsWith("qbi ", StringComparison.Ordinal)) return QbiHelp;
        if (field == "add rental" && ValidAlias(value) && !Activities.ContainsKey("rental " + value))
            return ChangeActivity("rental " + value);
        if (field.StartsWith("add ") || field == "upload") return Missing().First().Prompt;
        if (field.StartsWith("rental ") || field.StartsWith("trade "))
            return field.EndsWith(" confirm") ? "Use the full confirmation command shown in “questions”." : ChangeActivity(field + " " + value);
        if (field.StartsWith("family") || field.StartsWith("partner") || field.StartsWith("k1"))
            return "Use the full worksheet command shown in “questions”.";
        if (field == "profit" && HasTrade) return "Update the trade worksheet or remove it before entering profit manually.";
        if (field.StartsWith("local ")) return RecordLocal(field + " " + value);
        if (field == "states")
        {
            var codes = value.ToUpperInvariant().Split([' ', ','], StringSplitOptions.RemoveEmptyEntries).Distinct().ToArray();
            if (value == "none") codes = [];
            else if (codes.Length == 0 || codes.Any(k => k == "US" || !Library.Authorities.ContainsKey(k))) return "Use two-letter state, DC or territory codes (AS, GU, MP, PR, VI), separated by spaces.";
            if (WageCodes.Except(codes).Any()) return RestoreWageStates();
            if (States.Any(p => !codes.Contains(p.Key) && (p.Value.Scope != "" || p.Value.Lines.Count > 0 || p.Value.Row != null ||
                p.Value.Activity != "" || p.Value.Filing != "" || p.Value.TaxCode != "" || Locals.Keys.Any(k => k.StartsWith(p.Key + " ")))))
                return "Existing state worksheets are preserved. Use “state XX exempt” only after confirming that no filing is needed.";
            foreach (var old in States.Keys.Except(codes).ToArray()) States.Remove(old);
            foreach (var code in codes) States.TryAdd(code, new());
            StatesConfirmed = true;
        }
        else if (field == "filing" && !Business)
        {
            string status = value switch
            {
                "mfj" or "married filing jointly" => "joint",
                "mfs" or "married filing separately" => "separate",
                "hoh" => "head of household",
                "single" or "joint" or "separate" or "head of household" or "surviving spouse" => value,
                _ => ""
            };
            if (status == "") return "Choose single, joint, separate, head of household or surviving spouse.";
            if (Filing != status) foreach (var sheet in States.Values) sheet.Row = null;
            if (Filing != status)
            {
                Amounts.Remove("enhanced");
                Amounts.Remove("aged");
                Amounts.Remove("blindcount");
            }
            Filing = status;
        }
        else if (field == "entity" && Business)
        {
            string kind = value switch
            {
                "sole proprietor" or "sole proprietorship" or "schedule c" => "sole proprietor",
                "partnership" or "1065" => "partnership",
                "s corp" or "s corporation" or "1120s" => "s corp",
                "c corp" or "c corporation" or "1120" => "c corp",
                _ => ""
            };
            if (kind == "") return "Confirm the tax election. An LLC name alone does not establish its classification.";
            if (Entity != "" && Entity != kind && (Books != null || Partners.Count > 0 || DeductionLines.Count > 0 || Amounts.Count > 0 ||
                Locals.Count > 0 || States.Values.Any(x => x.Lines.Count > 0 || x.Row != null || x.TaxCode != "")))
                return "Entity change would mix tax treatments. Save your existing draft, then use “forget this case” and reopen it before changing classification.";
            Entity = kind;
        }
        else if (field == "review")
        {
            var tags = value.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries).Distinct().ToArray();
            var valid = "none children education retirement health charity senior tips overtime investments dependent blind vehicle office assets payroll owners".Split(' ');
            if (tags.Length == 0 || tags.Except(valid).Any() || tags.Length > 1 && tags.Contains("none")) return "Use topic names shown in “questions”.";
            if (!Business && HasReturnEdition)
            {
                var before = Fields().Select(f => f.Field).ToArray();
                Flags = tags;
                foreach (var obsolete in before.Except(Fields().Select(f => f.Field))) Amounts.Remove(obsolete);
            }
            else Flags = tags;
        }
        else if (Business && field is "miles1" or "miles2" or "actual")
        {
            if (!Amount(value, out var n)) return invalid;
            Comparison[field] = n;
        }
        else if (field.StartsWith("state "))
        {
            var parts = field.Split(' ');
            if (!States.TryGetValue(parts[1].ToUpperInvariant(), out var state)) return invalid;
            if (state.Calculation is { } active &&
                (parts.Length == 2 && value != state.Scope ||
                 parts.Length > 2 && (parts[2] is "base" or "agi" or "credits" or "additional" or "filing" or "bracket" or "activity" ||
                    parts[1] == "ca" && parts[2] == "tax")))
                return active.Status == "llc" ? "Use “llctax clear” before changing the calculated treatment." :
                    $"Re-enter the resident worksheet or use “resident {parts[1].ToUpperInvariant()} clear” before entering manual values.";
            if (parts.Length == 2)
            {
                if (value is not ("review" or "exempt") && (Business ? value != "nexus" : value is not ("resident" or "part-year" or "nonresident"))) return invalid;
                if (state.Scope != value) state.Row = null;
                if (value != state.Scope && (state.Payments540 != null || state.Payments568 != null))
                {
                    state.Payments568 = null;
                    state.Payments540 = null;
                    state.Lines.Remove("paid");
                }
                state.Scope = value;
            }
            else if (parts[2] == "code")
            {
                if (Year != 2026 || parts[1] is not ("vi" or "gu" or "as" or "mp") ||
                    value != "review" && value != (parts[1] == "as" ? "historical" : "mirror")) return invalid;
                state.TaxCode = value;
            }
            else if (parts[2] == "filing")
            {
                if (Business || value is not ("single" or "joint" or "separate" or "head of household" or "surviving spouse")) return invalid;
                state.Filing = value;
                state.Row = null;
            }
            else if (parts[2] == "activity")
            {
                if (!Business || !(parts[1] switch
                {
                    "ca" => HasReturnEdition && Form == "1065" && state.Scope == "nexus" && value is "llc" or "partnership" or "special",
                    "tx" => value is "retail" or "wholesale" or "general" or "review",
                    "nv" => value == "review" || NevadaRate(value) != null,
                    "wa" => value is "retail" or "manufacturing" or "service" or "review",
                    _ => false
                })) return invalid;
                if (parts[1] == "ca" && state.Activity != value)
                {
                    if (state.Payments568 != null)
                    {
                        state.Payments568 = null;
                        state.Lines.Remove("paid");
                    }
                    state.Lines.Remove("revenue");
                    state.CaliforniaReviewPending = state.Lines.ContainsKey("tax");
                }
                state.Activity = value;
            }
            else if (parts[2] == "bracket")
            {
                if (value == "clear") state.Row = null;
                else if (value.Split(' ', StringSplitOptions.RemoveEmptyEntries) is [var bottom, var fixedTax, var percent] &&
                    Amount(bottom, out var b) && Amount(fixedTax, out var tax) &&
                    Regex.IsMatch(percent, @"^\d{1,3}(\.\d{1,5})?$") &&
                    decimal.TryParse(percent, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var rate) && rate <= 100 &&
                    state.Lines.TryGetValue("base", out var taxable) && taxable >= b)
                    state.Row = new(b, tax, rate);
                else return "First enter the taxable base, then the applicable official bracket row as floor, tax at floor and marginal percent. Example format “state XX bracket 10000 250 4.75”.";
            }
            else
            {
                bool verified = parts[2] == "paid" && value.StartsWith("verified ", StringComparison.Ordinal) &&
                    WageCodes.Contains(parts[1].ToUpperInvariant());
                if (verified) value = value["verified ".Length..].Trim();
                if (!Amount(value, out var n) || parts[2] == "allocation" && n > 100 ||
                    parts[2] == "surtaxbase" && (Year != 2026 || Form != "1120" || parts[1] is not ("pr" or "vi")) ||
                    parts[2] == "wages" && (Year != 2026 || Business || parts[1] is not ("mp" or "as")) ||
                    parts[2] == "entire" && (Year != 2026 || Form != "1120" || parts[1] != "nj") ||
                    parts[2] == "agi" && (Year != 2026 || Business || parts[1] is not ("ny" or "ct")) ||
                    parts[2] == "revenue" && !(Business && parts[1] == "tx" ||
                        HasReturnEdition && Form == "1065" && parts[1] == "ca" && state.Scope == "nexus" && state.Activity == "llc") ||
                    parts[2] == "prior" && (!Business || parts[1] != "wa")) return invalid;
                if (parts[2] == "base" && state.Lines.GetValueOrDefault("base") != n) state.Row = null;
                if (parts[2] == "revenue" && parts[1] == "ca" &&
                    (!state.Lines.TryGetValue("revenue", out var old) || n != old))
                    state.CaliforniaReviewPending = state.Lines.ContainsKey("tax");
                if (parts[2] == "tax") state.WageLiabilityPending = state.CaliforniaReviewPending = false;
                if (parts[2] == "paid")
                {
                    state.Payments568 = null;
                    state.Payments540 = null;
                    state.WageReviewPending = false;
                    state.WageDifferenceChecked = verified;
                }
                state.Lines[parts[2]] = n;
            }
        }
        else if (Fields().Any(q => q.Field == field) &&
                 (HasReturnEdition && Form == "1065" ? PartnershipAmount(value, out var amount) : Amount(value, out amount)))
        {
            if (field is "aged" or "enhanced" or "blindcount")
            {
                if (Filing == "" || amount != decimal.Truncate(amount) || amount > (Filing == "joint" ? 2 : 1))
                    return "Confirm filing status first. Use a whole count of 0 or 1, or up to 2 on a joint return.";
                if (field == "enhanced" && (!Amounts.TryGetValue("aged", out var count) || amount > count))
                    return "Confirm aged first. The eligible count cannot exceed the number meeting the age test.";
                if (field == "aged" && Amounts.GetValueOrDefault("enhanced") > amount) Amounts.Remove("enhanced");
            }
            if (field == "paid")
            {
                Payments = null;
                PaymentReviewPending = false;
            }
            if (field == "wages" && Payments != null && Amounts.GetValueOrDefault("wages") != amount)
                PaymentReviewPending = true;
            if (field == "interest") BankStatements = null;
            if (field == "itemized") DropDeductionReview();
            Amounts[field] = amount;
        }
        else return invalid;
        if (field is "review" or "filing" or "magiadds" or "wages" or "tips" or "overtime") WorkPaySource = null;
        if (!field.StartsWith("state ") && field != "states") InvalidateDependentReview();
        RecordsChecked = false;
        return null;
    }
}
