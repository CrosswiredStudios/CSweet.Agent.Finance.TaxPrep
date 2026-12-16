using System.Globalization;
using System.Text;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    private const string RefundReview = "Complete 2026 Schedule 3-A for the additional child credit. Payment and settlement totals withheld until Form 1040 lines 32a–32c are reconciled.";

    // Preserve prior editions. Round the 2026 schedules at their individual
    // cents lines so both spouses' amounts add back to the return.
    private decimal Cents(decimal value) => HasReturnEdition ? decimal.Round(value, 2, MidpointRounding.AwayFromZero) : value;

    private sealed class ReviewForms
    {
        internal StringBuilder Notes { get; } = new();
        internal StringBuilder Lines { get; } = new();
        internal void Add(string kind, params (string Line, decimal? Value)[] entries)
        {
            Lines.Append(kind);
            foreach (var (line, value) in entries)
                if (value.HasValue)
                    Lines.Append(' ').Append(line).Append('=').Append(value.Value.ToString("0.##", CultureInfo.InvariantCulture));
            Lines.AppendLine();
        }
    }

    internal string FormDrafts(bool originals = false)
    {
        if (!HasReturnEdition || Form is not ("1040" or "1065"))
            return "Form drafts cover 2025 or 2026 personal and partnership cases. Use “filing packet” for the current case.";
        if (Business && !TrackPartners)
            return "Enter each partner's allocation with “partner” and reconcile the roster first.";
        if (States.Keys.Any(Territory))
            return "Check territory residence and sourcing before preparing a federal form.";
        // Use the same completion and evidence checks as the interview. A
        // reviewed state liability never becomes a calculated state return.
        if (Next() is { } question) return "Form drafts withheld. " + question;
        if (Year == 2025 && !Business && Payments == null &&
            ConfirmedW2.Sum(w => w.Boxes.Withheld) != Amounts["paid"])
            return "Reconcile all payments using “payments W2 FORM1099 OTHER ESTIMATED” before requesting forms.";
        var forms = new ReviewForms();
        if (Year == 2025)
            forms.Notes.AppendLine("Check all identifying fields, dependent details, elections, digital assets, qualified business income, EITC, credits, estimated penalties, refund instructions and signatures separately. California or other state returns may require further schedules.");
        if (Business) PartnershipForms(forms);
        else
        {
            var draft = new StringBuilder();
            PersonalDraft(draft, forms);
            if (forms.Lines.Length == 0) return draft.ToString();
        }
        if (Year == 2025 && !Business) WriteOfficialTransfer(forms.Notes, originals);
        if (Year == 2025 && Business && originals)
        {
            if (PartnershipTransferIssue() is { } issue)
                forms.Notes.AppendLine("Official form transfer unavailable. " + issue);
            else
            {
                forms.Notes.AppendLine("California generally requires software-prepared LLC returns to be e-filed. Check the mandate and any applicable waiver before choosing a filing channel. Verify Schedule B, owner statements and remaining entries in the offline guide.");
                WriteOfflineSteps(forms.Notes);
                WriteRoster(forms.Notes);
            }
        }
        var output = new StringBuilder($"# {Year} form drafts · {Label}\n");
        output.AppendLine("Incomplete review copy only. Do not file, sign or issue. This snapshot stays in chat. Regenerate after edits.")
            .AppendLine("Check the current instructions, missing lines, attachments, names, identifiers and elections offline. Blank fields are unresolved or outside this calculation.")
            .AppendLine(FormattableString.Invariant($"Tax rules · {Edition.Year} revision {Edition.Revision} · {Edition.Fingerprint}"))
            .Append(forms.Notes)
            .AppendLine("Download in Finance. The private ZIP contains federal PDF drafts and separate state worksheets.")
            .AppendLine("```text").AppendLine($"CSWEET-{Year}/1").Append(forms.Lines).AppendLine("END").AppendLine("```");
        LocalDraft(output);
        foreach (var (code, sheet) in States.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            output.AppendLine($"## State worksheet · {code}");
            ExportState(output, code, sheet);
            output.AppendLine($"{Year} · {Form} · {Filing}{Entity} · Review only. Verify state adjustments, taxes and payments separately.");
            StateDraft(output, code, sheet);
        }
        return output.Append($"End of review · {Label} · {States.Count.ToString(CultureInfo.InvariantCulture)} state worksheets").ToString();
    }

    private decimal TradeGrossIncome => Income("receipts") - Income("returns") - Income("cogs") + Income("other");
    private decimal TradeDeductions => Income("expenses") + Income("depreciation");

    private void PartnershipForms(ReviewForms forms)
    {
        decimal N(string field) => Amounts[field];
        var balance = N("receipts") - N("returns");
        var gross = balance - N("cogs");
        List<(string, decimal?)> entries = [("1a", N("receipts")), ("1b", N("returns")), ("1c", balance),
            ("2", N("cogs")), ("3", gross), ("7", N("other")), ("8", TradeGrossIncome),
            ("10", N("guaranteed")), ("16c", N("depreciation")), ("22", TradeDeductions),
            ("23", PartnershipResult), ("K1", PartnershipResult), ("K4c", N("guaranteed"))];
        if (DeductionLines.Count == 0)
            forms.Notes.AppendLine($"Form 1065 · allocate {Money(N("expenses") - N("guaranteed"))} of remaining costs with “deductions”.");
        else
        {
            foreach (string line in OperatingLines) entries.Add((line, DeductionLines.GetValueOrDefault(line)));
            entries.Add(("21", Line21));
        }
        if (Partners.Values.All(p => p.Services.HasValue || p.Guaranteed == 0))
        {
            var services = Partners.Values.Sum(p => p.Services.GetValueOrDefault());
            entries.Add(("K4a", services));
            entries.Add(("K4b", N("guaranteed") - services));
        }
        else forms.Notes.AppendLine("Verify each member’s services and capital split to populate Schedule K lines 4a and 4b.");
        forms.Add("1065", entries.ToArray());
        DetailDraft(forms.Notes);
        BooksDraft(forms.Notes);
        forms.Notes.AppendLine("Verify line 7 and depreciation. Complete Schedule B, other K-1 items, capital, liabilities, ownership, book reconciliation, any required K-2/K-3 and state schedules.");
        int index = 0;
        foreach (var (alias, share) in Partners.OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            forms.Notes.AppendLine($"K-1 copy {++index} · {alias}");
            var c = share.Capital;
            // Both components are nonnegative. A confirmed zero total settles
            // both boxes even on a saved entry made without a separate split.
            decimal? servicesPaid = share.Guaranteed == 0 ? 0 : share.Services;
            forms.Add("K1", ("1", share.Ordinary), ("4c", share.Guaranteed),
                ("4a", servicesPaid), ("4b", share.Guaranteed - servicesPaid),
                ("L1", c?.Start), ("L2", c?.Contributions), ("L3", c?.Income),
                ("L4", c?.Other), ("L5", c?.Withdrawals), ("L6", c?.End));
        }
    }

    private void PersonalForms(ReviewForms forms, decimal total, decimal agi, decimal half, decimal passThrough,
        decimal best, decimal gifts, decimal additional, decimal? qbi, decimal taxable, decimal regular,
        (decimal Nonrefundable, decimal Additional) credit, decimal se, Surtaxes taxes, decimal tax)
    {
        decimal N(string field) => Amounts.GetValueOrDefault(field);
        decimal extension = Year == 2025 ? Payments?.Extension ?? 0 : 0;
        decimal? paid = Year == 2025 ? N("paid") + credit.Additional + EarnedAmount : credit.Additional == 0 ? N("paid") : null;
        if (EarnedAmount > 0 && EarnedCreditChildren > 0)
            forms.Notes.AppendLine("Complete Schedule EIC for the verified qualifying children before filing. Check any Form 8862 requirement.");
        if (paid == null) forms.Notes.AppendLine(RefundReview);
        var wages = ConfirmedW2.Count > 0 ? ConfirmedW2.Sum(f => f.Boxes.Withheld) : null;
        var other = N("other");
        var scheduleE = RentalIncome + passThrough;
        var income = N("profit") + scheduleE;
        var deductions = Cents(additional) + N("extra") + qbi.GetValueOrDefault();
        forms.Notes.AppendLine($"Form 1040 · {Filing}. Check age, blindness, dependents, income classifications, deduction eligibility, credit limits, AMT, NIIT and Additional Medicare Tax.")
            .AppendLine($"Reconcile {Money(N("paid"))} of payments before the additional child credit.");
        if (Payments == null) forms.Notes.AppendLine("Only confirmed W-2 withholding is assigned to 25a. Use “payments” to allocate the total across lines 25 and 26.");
        DetailDraft(forms.Notes);
        BooksDraft(forms.Notes);
        if (other != 0) forms.Notes.AppendLine($"Classify other ordinary income {Money(other)} included in total income before completing line 8.");
        if (N("extra") != 0) forms.Notes.AppendLine($"Verify {Money(N("extra"))} of other deductions included in line 14 against their supporting forms.");
        if (N("adjustments") != 0) forms.Notes.AppendLine($"Allocate {Money(N("adjustments"))} of other adjustments within Schedule 1.");
        if (N("credits") != 0) forms.Notes.AppendLine($"Allocate {Money(N("credits"))} of other credits with Schedule 3 and review their limits.");
        if (N("profit") != 0) forms.Notes.AppendLine("Attach and reconcile Schedule C before using line 3 of Schedule 1.");
        if (additional != 0) forms.Notes.AppendLine("Attach Schedule 1-A and verify all qualifying amounts.");
        var status = Filing switch { "single" => 1, "joint" => 2, "head of household" => 4, "surviving spouse" => 5,
            _ => throw new InvalidOperationException("Unsupported filing status.") };
        forms.Add("1040", ("status", status), ("1a", ReturnWages), ("1z", ReturnWages), ("2b", N("interest")),
            ("8", other == 0 ? income : null), ("9", total), ("10", total - agi), ("11a", agi), ("11b", agi),
            ("12e", best - gifts), ("12f", Year == 2026 ? gifts : null),
            ("13a", Year == 2026 ? additional : qbi), ("13b", Year == 2025 ? additional : null), ("14", best + deductions), ("15", taxable),
            ("16", regular), ("18", regular), ("19", credit.Nonrefundable), ("21", N("credits") + credit.Nonrefundable),
            ("22", tax - se - taxes.Total), ("23", se + taxes.Total), ("24a", Year == 2026 ? tax : null), ("24c", Year == 2026 ? tax : null),
            ("24", Year == 2025 ? tax : null), ("25a", Payments?.Wages ?? wages),
            ("25b", Payments?.Information), ("25c", Payments?.Other), ("25d", Payments?.Withheld ?? (Year == 2025 && wages == N("paid") ? wages : null)),
            ("26", Payments?.Estimated), ("28", credit.Additional),
            ("27a", Year == 2025 ? EarnedAmount : null), ("31", extension > 0 ? extension : null),
            ("32", Year == 2025 ? credit.Additional + EarnedAmount + extension : null), ("33", paid), ("34", paid > tax ? paid - tax : null), ("37", tax > paid ? tax - paid : null));
        if (extension > 0)
        {
            forms.Add("S3", ("10", extension), ("15", extension));
            forms.Notes.AppendLine("Attach Schedule 3. Check the federal extension payment against IRS records. Exclude fees and payments already claimed on line 26. Review any allocation with a former spouse separately.");
        }
        bool hasE = Activities.Keys.Any(Rental) || Interests.Count > 0;
        if (hasE || N("profit") != 0 || agi != total)
            forms.Add("S1", ("3", N("profit")), ("5", scheduleE), ("10", other == 0 ? income : null),
                ("15", half), ("26", total - agi));
        if (Year == 2025)
        {
            if (Medicare != null || Investment != null || se > 0)
                forms.Add("S2", ("4", se), ("11", taxes.Employment + taxes.SelfEmployment),
                    ("12", taxes.Investment), ("21", se + taxes.Total));
        }
        else if (Medicare != null || Investment != null)
            forms.Add("S2", ("4", se), ("6", taxes.Investment), ("11", taxes.SelfEmployment),
                ("15", se + taxes.SelfEmployment + taxes.Investment), ("17b", taxes.Employment),
                ("17d", taxes.Employment), ("20", taxes.Employment), ("21", se + taxes.Total));
        else if (se > 0) forms.Add("S2", ("4", se), ("15", se), ("21", se));
        if (hasE) RentalForms(forms, passThrough);
    }

    private sealed record IncomeColumns(string Name, decimal G, decimal H, decimal I, decimal K);
    private static IncomeColumns Columns(string alias, Interest interest)
    {
        decimal g = interest.Released.GetValueOrDefault(), h = 0, i = 0, k = interest.Guaranteed;
        void Allocate(decimal amount, decimal? loss, string treatment)
        {
            if (amount < 0)
            {
                if (treatment == "passive") g += loss!.Value;
                else i += loss!.Value;
            }
            else if (treatment == "passive") h += amount;
            else k += amount;
        }
        Allocate(interest.Ordinary, interest.AllowedOrdinary, interest.OrdinaryTreatment);
        Allocate(interest.Rental, interest.AllowedRental, interest.RentalTreatment);
        return new(alias, g, h, i, k);
    }

    private void RentalForms(ReviewForms forms, decimal passThrough)
    {
        var rentals = Activities.Where(p => Rental(p.Key)).OrderBy(p => p.Key, StringComparer.Ordinal).ToArray();
        var rows = Interests.Values.All(x => x.OrdinaryTreatment.Length > 0 && x.RentalTreatment.Length > 0)
            ? Interests.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => Columns(x.Key, x.Value)).ToArray() : [];
        if (Interests.Count > 0)
        {
            forms.Notes.AppendLine(rows.Length == 0
                ? "Classify each K-1 in Schedule E Part II using “k1 north primary treatment nonpassive passive” and confirm. Line 32 carries the reviewed net."
                : "Verify Schedule E line 28 details, column k guaranteed payments and any required separate activity statements. Totals appear on the first copy.");
            forms.Notes.AppendLine("Review basis, passive losses, section 179, QBI and state differences separately.");
            OwnershipDraft(forms.Notes);
        }
        int copy = 0;
        do
        {
            List<(string, decimal?)> fields = [];
            foreach (var (i, pair) in rentals.Skip(3 * copy).Take(3).Index())
            {
                var a = pair.Value;
                char col = "ABC"[i];
                forms.Notes.AppendLine($"Schedule E copy {copy + 1} · {col} · {pair.Key}");
                void Add(string line, decimal value) => fields.Add((col + line, value));
                Add("days", a.Value("rented"));
                Add("use", a.Value("personal"));
                Add("3", a.Value("rent"));
                Add("12", a.Value("interest"));
                Add("14", a.Value("repairs"));
                Add("18", a.Value("depreciation"));
                foreach (var cost in a.Costs.OrderBy(x => x.Key, StringComparer.Ordinal))
                    if (Year != 2025 || cost.Key is not ("13a" or "13b")) Add(cost.Key, cost.Value);
                if (Year == 2025) Add("13", a.Costs.GetValueOrDefault("13a") + a.Costs.GetValueOrDefault("13b"));
                if (a.Costs.Count == 0 && a.Value("expenses") > 0)
                    forms.Notes.AppendLine($"Split {Money(a.Value("expenses"))} already included in line 20 using rental costs.");
                Add("20", a.Value("rent") - a.Net(true));
                Add("21", a.Net(true));
                if (a.Loss > 0) Add("22", a.AllowedLoss.GetValueOrDefault());
            }
            foreach (var (index, row) in rows.Skip(copy * 4).Take(4).Index())
            {
                string prefix = "P" + "ABCD"[index];
                fields.AddRange([(prefix + "g", row.G), (prefix + "h", row.H), (prefix + "i", row.I), (prefix + "k", row.K)]);
                forms.Notes.AppendLine($"Schedule E copy {copy + 1} · line 28 row {prefix[1]} · {row.Name}");
            }
            if (copy++ == 0)
            {
                decimal Sum(Func<OwnerActivity, decimal> selector) => rentals.Sum(p => selector(p.Value));
                if (rentals.Length > 0)
                    fields.AddRange([("23a", Sum(x => x.Value("rent"))), ("23c", Sum(x => x.Value("interest"))),
                        ("23d", Sum(x => x.Value("depreciation"))), ("23e", Sum(x => x.Value("rent") - x.Net(true))),
                        ("24", Sum(x => Math.Max(0, x.Net(true)))), ("25", Sum(x => x.AllowedLoss.GetValueOrDefault())),
                        ("26", RentalIncome)]);
                if (Interests.Count > 0) fields.AddRange([("32", passThrough), ("41", RentalIncome + passThrough)]);
                if (rows.Length > 0)
                    fields.AddRange([("29ah", rows.Sum(x => x.H)), ("29ak", rows.Sum(x => x.K)),
                        ("29bg", rows.Sum(x => x.G)), ("29bi", rows.Sum(x => x.I)),
                        ("30", rows.Sum(x => x.H + x.K)), ("31", rows.Sum(x => x.G + x.I))]);
            }
            forms.Add("E", fields.ToArray());
        } while (copy * 3 < rentals.Length || copy * 4 < rows.Length);
        if (rentals.Length > 0)
            forms.Notes.AppendLine("Totals appear once on the first Schedule E. Verify property details, improvements, depreciation, loss limitations, carryovers and Forms 4562 and 8582.");
    }
}
