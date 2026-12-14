using System.Text;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    // Apartment aliases and ledger totals only. Do not carry financial inputs
    // across years, include the property address or import corporate records.
    internal sealed class OwnerActivity
    {
        public Dictionary<string, decimal> Lines { get; set; } = [];
        public Dictionary<string, decimal> Costs { get; set; } = [];
        public PriorPassive? Prior { get; set; }
        public decimal? AllowedLoss { get; set; }
        public decimal? BuildingBasis { get; set; }
        public int ServiceYear { get; set; }
        public int ServiceMonth { get; set; }
        public Addition[] Additions { get; set; } = [];
        public PriorAsset[] History { get; set; } = [];
        public bool Confirmed { get; set; }

        internal decimal Value(string key) => Lines.GetValueOrDefault(key);
        internal decimal Net(bool rental) => (rental
            ? Value("rent") - Value("interest") - Value("repairs")
            : Value("receipts") - Value("returns") - Value("cogs") + Value("other"))
            - Value("expenses") - Value("depreciation");

        internal bool Complete(bool rental) => Inputs(rental).All(x => Lines.ContainsKey(x.Key));
        internal decimal Loss => Math.Max(0, -Net(true)) + (Prior?.Federal ?? 0);
        internal decimal Carry(bool rental) => rental ? Math.Max(0, Net(true)) - AllowedLoss.GetValueOrDefault() :
            Net(false) >= 0 ? Net(false) : 0;
        internal bool Eligible(bool rental) => Complete(rental) && Net(rental) <= 99999999.99m &&
            (rental ? Loss == 0 || AllowedLoss >= 0 && AllowedLoss <= Loss : Net(false) >= 0) &&
            (!rental || (Value("rented") > 0 && Value("personal") == 0));
    }

    public Dictionary<string, OwnerActivity> Activities { get; set; } = [];
    private const int MaxRentals = 8;
    private static bool Rental(string key) => key.StartsWith("rental ");
    private bool HasTrade => Activities.Keys.Any(k => !Rental(k));
    private decimal RentalIncome => Activities.Where(p => Rental(p.Key)).Sum(p => p.Value.Carry(true));

    private static IEnumerable<(string Key, string Prompt)> Inputs(bool rental)
    {
        if (rental)
        {
            yield return ("rent", "Gross rent and other rental receipts before fees, including advance rent where applicable?");
            yield return ("rented", "How many days was the property rented at fair value?");
            yield return ("personal", "How many days were personal use, including applicable related-party stays?");
            yield return ("interest", "Reviewed rental mortgage interest, excluding principal and escrow?");
            yield return ("repairs", "Reviewed rental repairs, excluding improvements?");
            yield return ("expenses", "Other allowed rental costs including insurance, taxes, utilities and management, excluding all separately listed amounts?");
            yield return ("improvements", "Capital improvements to track separately, excluded from current expenses?");
        }
        else
        {
            yield return ("receipts", "Gross receipts including cash, before refunds? Reconcile 1099s without double counting.");
            yield return ("returns", "Returns and allowances?");
            yield return ("cogs", "Reviewed cost of goods sold?");
            yield return ("other", "Other ordinary business income?");
            yield return ("expenses", "Reviewed business expenses including allowed business use of home, excluding COGS and depreciation?");
        }
        yield return ("depreciation", "Approved depreciation from the asset schedule after limits? Verify basis and placed-in-service dates.");
    }

    private const string Hold = "Needs separate review for losses, nonstandard use, or amounts outside the supported range. Check allocations, at-risk and passive loss rules, and prior carryovers. No automatic carry.";
    private static string Review(string key, OwnerActivity sheet)
    {
        bool rental = Rental(key);
        if (!sheet.Eligible(rental)) return Hold;
        var check = rental ?
            "Confirm ordinary Schedule E treatment, no substantial tenant services, your ownership share, and exclusion from other income." :
            "Confirm one proprietor and no other trades. This replaces the manual profit amount. Exclude these receipts from other income.";
        return $"{key} reviewed carry {Money(sheet.Carry(rental))}. {check} Send “{key} confirm” after review.";
    }

    private IEnumerable<(string Key, string Prompt)> ActivityQuestions()
    {
        if (PriorIssue() is { } issue) yield return ("prior review", issue + " " + PriorHelp);
        var plan = PlanLosses();
        bool propose = plan != null && !Applied(plan) &&
            (HasPriorPassive || HasPartnerLoss || PassiveReview != null || plan.Rows.Any(r => r.IsRental && Activities[r.Key].AllowedLoss == null));
        if (propose)
            yield return ("passive confirm " + plan!.Stamp[..12].ToLowerInvariant(), LossSummary(plan));
        else if ((HasPriorPassive || HasPartnerLoss) && plan == null && PriorIssue() == null)
            yield return ("prior review", "Finish the W-2, rental and K-1 reviews for the 2025 calculation. Check up to three overall loss activities. " + PriorHelp);
        else if (PassiveReview != null && plan == null)
            yield return ("passive manual", "The earlier loss calculation no longer applies. Correct the inputs or clear it with “passive manual” and review each property again.");
        foreach (var (key, sheet) in Activities)
        {
            bool rental = Rental(key);
            if (propose && rental && sheet.Loss > 0) continue;
            foreach (var field in Inputs(rental))
                if (!sheet.Lines.ContainsKey(field.Key)) yield return ($"{key} {field.Key}", field.Prompt);
            if (Year == 2025 && rental && sheet.Complete(true) && !CheckBuilding(sheet))
            {
                if (CurrentBuilding(sheet) && sheet.ServiceMonth is >= 1 and <= 12 && sheet.Value("rented") > AvailableRentalDays(sheet.ServiceMonth))
                    yield return (key + " rented", $"Check the service date for {key}. At most {AvailableRentalDays(sheet.ServiceMonth)} days were available from the start of that month. Correct the date or the fair rental days.");
                else
                    yield return (key + " depreciation", $"Recheck the service month and whole-dollar basis for {key}. The separate 2025 structural bases must total the improvement line. Recalculate the building or enter reviewed depreciation manually.");
                continue;
            }
            if (sheet.Prior != null && sheet.AllowedLoss == null) continue;
            if (rental && HasReturnEdition && sheet.Complete(true) && sheet.Net(true) < 0 &&
                sheet.Value("personal") == 0 && sheet.Value("rented") > 0 && sheet.AllowedLoss == null)
                yield return (key + " allowed", (Year == 2025 ? "For a guided 2025 calculation use “passive”. " : "") + $"Use “{key} allowed AMOUNT” for the reviewed Schedule E line 22 loss magnitude after at-risk and passive limits. Do not include prior-year losses.");
            else if (sheet.Complete(rental) && (!sheet.Confirmed || !sheet.Eligible(rental)))
                yield return (key + " confirm", Review(key, sheet));
        }
    }

    private string? ChangeActivity(string text)
    {
        var error = RecordActivity(text);
        if (error == null) InvalidateDependentReview();
        return error;
    }

    private string? RecordActivity(string text)
    {
        if (Business) return "Use a personal case for individual rental and proprietor worksheets.";
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        const string usage = "Use a short alias without identifying information, such as “rental cabin” or “trade design”. Enter one line at a time or use the alias followed by “remove” to delete the worksheet.";
        if (words.Length < 2 || !ValidAlias(words[1])) return usage;
        string key = words[0] + " " + words[1];
        bool rental = Rental(key);
        bool exists = Activities.TryGetValue(key, out var sheet);
        if (words is [_, _, "remove"])
        {
            if (!exists) return usage;
            Activities.Remove(key);
            if (!rental) { Amounts.Remove("profit"); Amounts.Remove("sswages"); }
            RecordsChecked = false;
            return null;
        }
        if (!exists && (!rental && HasTrade || rental && Activities.Keys.Count(Rental) >= MaxRentals))
            return "Use separate review for more than eight properties or multiple proprietorships.";
        sheet ??= new();
        if (words is [_, _, "confirm"])
        {
            if (!sheet.Complete(rental)) return "Complete the worksheet first. Use “questions”.";
            if (Year == 2025 && rental && !CheckBuilding(sheet))
                return "Review the building basis, service month, rental days and depreciation. Enter whole-dollar basis and no more rental days than were available from the service month through year-end.";
            if (!sheet.Eligible(rental)) return Hold;
            if (!rental) Amounts["profit"] = sheet.Net(false);
            sheet.Confirmed = true;
        }
        else if (rental && HasReturnEdition && words.Length >= 3 && words[2] == "building")
        {
            if (RecordBuilding(sheet, words) is { } error) return error;
            sheet.Confirmed = false;
            sheet.AllowedLoss = null;
        }
        else if (HasReturnEdition && rental && words is [_, _, "allowed", var loss])
        {
            if (HasPriorPassive || HasPartnerLoss) return "Use the combined passive calculation for prior losses or reviewed partnership losses. " + PriorHelp;
            if (!sheet.Complete(true) || sheet.Value("personal") != 0 || sheet.Value("rented") == 0 ||
                sheet.Net(true) >= 0 || !Amount(loss, out var allowed) || allowed > -sheet.Net(true))
                return "Enter an allowed loss from zero through the current property loss after completing a rental-only worksheet. Mixed use and carryovers need separate review.";
            if (PassiveReview != null) return "Clear the computed losses with “passive manual” before entering individual amounts.";
            sheet.AllowedLoss = allowed;
            sheet.Confirmed = false;
        }
        else if (HasReturnEdition && rental && words is [_, _, "costs", ..])
        {
            const string help = "Replace other expenses with reviewed Schedule E lines, e.g. “rental cabin costs 9=600 16=1200 17=200”. Use lines 5–11, 13a, 13b, 15–17 and 19 once each. Omitted lines are zero. Keep 12, 14 and 18 separate.";
            if (words.Length < 4) return help;
            Dictionary<string, decimal> costs = [];
            foreach (string pair in words.Skip(3))
            {
                if (pair.Split('=') is not [var line, var dollars] ||
                    line is not ("5" or "6" or "7" or "8" or "9" or "10" or "11" or "13a" or "13b" or "15" or "16" or "17" or "19")
                    || !Amount(dollars, out var expense) || !costs.TryAdd(line, expense)) return help;
            }
            if (costs.Values.Sum() > 99999999.99m) return help;
            sheet.Costs = costs;
            sheet.Lines["expenses"] = costs.Values.Sum();
            sheet.Confirmed = false;
            sheet.AllowedLoss = null;
        }
        else if (words is [_, _, var field, var value])
        {
            if (!Inputs(rental).Any(x => x.Key == field) || !Amount(value, out var n)) return usage;
            if (field is "rented" or "personal")
            {
                decimal total = n + sheet.Value(field == "personal" ? "rented" : "personal");
                if (n != decimal.Truncate(n) || total > (DateTime.IsLeapYear(Year) ? 366 : 365))
                    return "Use whole, non-overlapping days within the tax year.";
            }
            if (!rental && sheet.Confirmed) Amounts.Remove("profit");
            if (field == "expenses") sheet.Costs.Clear();
            if (field == "depreciation" || field == "improvements" && n != sheet.Value(field) &&
                Year == 2025 && sheet.BuildingBasis != null ||
                field == "personal" && n > 0 && sheet.BuildingBasis != null)
            {
                ClearBuilding(sheet);
            }
            sheet.AllowedLoss = null;
            sheet.Confirmed = false;
            sheet.Lines[field] = n;
        }
        else if (words.Length != 2) return usage;
        Activities[key] = sheet;
        RecordsChecked = false;
        return null;
    }

    private void ActivityDraft(StringBuilder output)
    {
        foreach (var (key, sheet) in Activities)
        {
            bool rental = Rental(key);
            output.AppendLine($"### {(rental ? "Schedule E" : "Schedule C")} · {key}");
            if (rental && HasReturnEdition)
            {
                if (sheet.BuildingBasis is decimal basis)
                    output.AppendLine($"Building basis {Money(basis)} · placed in service {sheet.ServiceYear}-{sheet.ServiceMonth:00} · 27.5-year GDS mid-month, straight line. Verify prior depreciation and Form 4562.");
                ShowHistory(output, key, sheet);
                foreach (var asset in sheet.Additions)
                    output.AppendLine($"Structural improvement · {asset.Month:00}/{Year} · separate basis {Money(asset.Basis)} · depreciation {Money(ResidentialExpense(asset.Basis, Year, asset.Month))} included once in line 18.");
                foreach (var (line, value) in sheet.Costs)
                    output.AppendLine($"- Schedule E line {line} · {Money(value)} (included in expenses)");
                if (sheet.Complete(true))
                {
                    output.AppendLine($"Line 3 {Money(sheet.Value("rent"))} · line 20 {Money(sheet.Value("rent") - sheet.Net(true))} · line 21 {Money(sheet.Net(true))}.");
                    if (sheet.Prior is { } prior)
                        output.AppendLine($"Prior unallowed loss · federal {Money(prior.Federal)} · California {Money(prior.California)}.");
                    if (sheet.AllowedLoss is decimal allowed)
                        output.AppendLine($"Reviewed line 22 loss {Money(allowed)} · excluded {Money(sheet.Loss - allowed)}. Track any carryover separately.");
                    if (sheet.Costs.Count == 0 && sheet.Value("expenses") > 0)
                        output.AppendLine("Split combined expenses into Schedule E lines before filing. Use “" + key + " costs” for instructions.");
                }
            }
            foreach (var (field, n) in sheet.Lines)
                output.AppendLine($"- {field} · {(field is "rented" or "personal" ? $"{n:0} days" : Money(n))}");
            if (rental)
                output.AppendLine("Separate improvements from repairs. Check land allocation, depreciation history, property location, personal use, passive losses and Form 8582 against [IRS Publication 527](https://www.irs.gov/publications/p527) for the applicable year.");
            else
                output.AppendLine("Check [Schedule C](https://www.irs.gov/instructions/i1040sc), home office, mileage, equipment, inventory and business-use limits for the applicable year.");
            if (!sheet.Complete(rental)) output.AppendLine("Incomplete worksheet. See open items.");
            else if (!sheet.Confirmed || !sheet.Eligible(rental))
                output.AppendLine($"Provisional net {Money(sheet.Net(rental))}. " + Review(key, sheet));
            else output.AppendLine($"Reviewed net {Money(sheet.Carry(rental))} included once in the ordinary income calculation when available.");
        }
    }
}
