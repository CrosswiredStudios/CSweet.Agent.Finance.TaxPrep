using CSweet.TaxEngine.Calculations;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    // A confirmation is bound to the actual activities, classification and reviewed edition.
    public string? PassiveReview { get; set; }
    private sealed record PassiveRow(string Key, decimal Current, decimal Prior, decimal StatePrior, decimal StateCurrent, decimal Allowed = 0, decimal StateAllowed = 0)
    {
        public bool IsRental => Rental(Key);
        public decimal Loss => Math.Max(0, -Current) + Prior;
        public decimal StateLoss => Math.Max(0, -StateCurrent) + StatePrior;
    }
    private sealed record LossPlan(string Stamp, decimal ModifiedIncome, decimal PassiveGains,
        decimal Special, PassiveRow[] Rows, decimal Annual, decimal IncomeChange, decimal StateSpecial, decimal NetAddition);

    private const string SeparateLossReview = "Check the 2025 Form 8582 calculation separately. This worksheet needs a single or joint guided return with confirmed W-2s, completed direct residential rentals and final ordinary partnership income or reviewed passive box 1 losses. Use whole dollars, classify each K-1 and exclude personal use, unsupported assets and unallocated improvements. Use continuing Schedule E carryovers. Check available rows on Parts VII and VIII of both loss forms before proceeding. Review differing balances for full-year California residents. Use “passive manual” to clear a previous calculation, then enter reviewed losses by property.";

    private LossPlan? PlanLosses() => PlanLosses(out _);

    private LossPlan? PlanLosses(out string? capacityIssue)
    {
        capacityIssue = null;
        if (Year != 2025 || Business || Filing is not ("single" or "joint") || HasTrade || PendingW2 != null ||
            WageMismatch || ConfirmedW2.Count == 0 || Interview is not { } plan || plan.Jobs != ConfirmedW2.Count ||
            plan.Properties != PropertyCount || plan.Shares != Interests.Count || PropertyCount > 3 || Interests.Count > 4 ||
            ReturnWages <= 0 ||
            Amounts.Any(x => !HasOwnerPay(x.Key) && x.Value != 0)) return null;

        var rentals = Activities.OrderBy(p => p.Key, StringComparer.Ordinal).ToArray();
        var shares = Interests.OrderBy(p => p.Key, StringComparer.Ordinal).ToArray();
        if (rentals.Any(p => !p.Value.Complete(true) || p.Value.Value("personal") != 0 ||
                p.Value.Value("rented") <= 0 || UnallocatedImprovements(p.Value) ||
                !CheckBuilding(p.Value) ||
                p.Value.Lines.Values.Concat(p.Value.Costs.Values).Any(x => x != Dollars(x))) ||
            shares.Any(p => !OrdinaryShare(p.Value))) return null;
        if (PriorIssue() != null) return null;
        var rows = rentals.Select(p => new PassiveRow(p.Key, p.Value.Net(true), p.Value.Prior?.Federal ?? 0, p.Value.Prior?.California ?? 0, p.Value.Net(true)))
            .Concat(shares.Where(p => p.Value.OrdinaryTreatment == "passive")
                .Select(p => new PassiveRow("k1 " + p.Key, p.Value.PassiveCurrent, p.Value.Prior?.Federal ?? 0, p.Value.Prior?.California ?? 0, p.Value.StatePassiveCurrent)))
            .ToArray();
        var losses = rows.Where(row => row.Loss > 0 || row.StateLoss > 0).ToArray();
        if (losses.Length == 0 || losses.Any(r => r.Loss > 99999999 || r.StateLoss > 99999999)) return null;
        decimal active = shares.Where(p => p.Value.OrdinaryTreatment == "nonpassive").Sum(p => p.Value.Ordinary + p.Value.Guaranteed);
        var rules = Edition.Passive;
        var limits = new RentalAllowance(rules.Ceiling, rules.Maximum, rules.Rate);
        decimal wages = ReturnWages;
        decimal modified = wages + Income("interest") + active;
        if (modified != Dollars(modified)) return null;
        var federal = rows.Select(r => new PassiveAmount(r.IsRental, r.Current, r.Prior)).ToArray();
        var us = PassiveLoss.Calculate(limits, modified, federal);
        // FTB 3801 line 6 uses federal modified income. Only passive interests
        // change the income pool. Nonpassive amounts belong on Side 2, Step 4.
        var annual = AnnualMemberTotal;
        var stateRows = rows.Select(r => new PassiveAmount(r.IsRental, r.StateCurrent, r.StatePrior)).ToArray();
        var ca = annual == 0 && !DifferentPrior && !DifferentBasis ? us : PassiveLoss.Calculate(limits, modified, stateRows);
        capacityIssue = AllocationIssue("Federal Form 8582", federal, us) ??
            AllocationIssue("California Form 3801", stateRows, ca);
        if (capacityIssue != null) return null;
        var net = AnnualIncomeChange - (ca.Allowed - us.Allowed);
        var stamp = JsonSerializer.SerializeToUtf8Bytes(new
        {
            Edition.Fingerprint, Filing, wages, bankInterest = Income("interest"),
            prior = rows.Select(r => new { r.Key, r.Prior }),
            properties = rentals.Select(p => new { p.Key, lines = p.Value.Lines.OrderBy(x => x.Key, StringComparer.Ordinal),
                costs = p.Value.Costs.OrderBy(x => x.Key, StringComparer.Ordinal), p.Value.BuildingBasis, p.Value.ServiceYear, p.Value.ServiceMonth, p.Value.Additions }),
            shares = shares.Select(p => new { p.Key, p.Value.Ordinary, p.Value.Earnings, p.Value.OrdinaryTreatment, p.Value.Basis })
        });
        // Preserve earlier stamps for cases without a prior asset register.
        if (rentals.Any(p => p.Value.History.Length > 0))
            stamp = JsonSerializer.SerializeToUtf8Bytes(new { stamp, history = rentals.Select(p => p.Value.History) });
        if (annual > 0 || shares.Any(p => p.Value.Guaranteed > 0))
            stamp = JsonSerializer.SerializeToUtf8Bytes(new { stamp, adjustments = shares.Select(p => new { p.Value.AnnualTaxShare, p.Value.Guaranteed }) });
        if (DifferentPrior)
            stamp = JsonSerializer.SerializeToUtf8Bytes(new { stamp, statePrior = rows.Select(r => r.StatePrior) });
        var allocations = rows.Select((p, i) => p with
        {
            Allowed = us.Allocations[i].Allowed, StateAllowed = ca.Allocations[i].Allowed
        }).Where(p => p.Loss > 0 || p.StateLoss > 0).ToArray();
        return new(Convert.ToHexString(SHA256.HashData(stamp)), modified, us.Gains, us.Special,
            allocations, annual, AnnualIncomeChange, ca.Special, net);
    }

    // Parts VII and VIII need no rows when there is no suspension. If Part VI
    // fully covers the rental losses, only the other activities continue.
    private static string? AllocationIssue(string form, PassiveAmount[] rows, PassiveResult result)
    {
        if (result.Suspended == 0) return null;
        bool rentalsCovered = result.Special == rows.Where(r => r.ActiveRental).Sum(r => r.OverallLoss);
        int needed = rows.Count(r => r.OverallLoss > 0 && (!r.ActiveRental || !rentalsCovered));
        return needed <= PassiveAllocationRows2025 ? null :
            $"{form} needs {needed} rows in Parts VII and VIII. This kit supports {PassiveAllocationRows2025}. Keep all activities and prepare the overflow separately. Do not remove or combine losses to fit.";
    }

    private static bool OrdinaryShare(Interest k)
    {
        if (!k.Confirmed) return false;
        if (k.Guaranteed > 0) return k.ServicesReviewed && ServiceCandidate(k);
        return BasisReviewed(k) || k.Form == "1065" && k.Ordinary > 0 && k.Ordinary == Dollars(k.Ordinary) &&
            k.Rental == 0 && (k.Earnings == 0 || k.Earnings == k.Ordinary && k.OrdinaryTreatment == "nonpassive") &&
            k.OrdinaryTreatment is "passive" or "nonpassive";
    }

    private bool Applied(LossPlan plan) => PassiveReview == plan.Stamp &&
        plan.Rows.All(x => (x.IsRental ? Activities[x.Key].AllowedLoss : Interests[x.Key[3..]].Released) == x.Allowed);

    internal string PassivePreview() => PriorIssue() ?? (PlanLosses(out var issue) is { } p ? LossSummary(p) : issue ?? SeparateLossReview + " " + PriorHelp);

    private static string LossSummary(LossPlan plan)
    {
        var text = new StringBuilder();
        text.AppendLine($"2025 Form 8582 · Modified income {Money(plan.ModifiedIncome)} · Other passive income including profitable rentals {Money(plan.PassiveGains)} · Special allowance {Money(plan.Special)}");
        foreach (var row in plan.Rows)
            text.AppendLine($"{row.Key} · current {Money(row.Current)} · prior {Money(row.Prior)} · loss {Money(row.Loss)} · allowed {Money(row.Allowed)} · suspended {Money(row.Loss - row.Allowed)}");
        var different = plan.Rows.Any(row => row.Prior != row.StatePrior);
        if (different)
            text.AppendLine("Prior suspensions differ. Verify each continuing activity against both 2024 worksheets. Keep the federal and California amounts separate.");
        if (plan.Annual > 0 || different || plan.Rows.Any(r => r.Current != r.StateCurrent))
        {
            var direction = plan.NetAddition < 0 ? "subtraction" : "addition";
            if (plan.Annual != plan.IncomeChange)
                text.AppendLine($"California positive income change after adjusting loss shares {Money(plan.IncomeChange)}. Compare allowed losses separately.");
            var difference = plan.IncomeChange - plan.NetAddition;
            var change = difference < 0 ? "fewer" : "additional";
            text.AppendLine($"California Form 3801 · K-1 additions {Money(plan.Annual)} · {change} allowed losses {Money(Math.Abs(difference))} · net Schedule CA {direction} {Money(Math.Abs(plan.NetAddition))} · special allowance {Money(plan.StateSpecial)}");
            foreach (var row in plan.Rows)
                text.AppendLine($"California {row.Key} · allowed {Money(row.StateAllowed)} · suspended {Money(row.StateLoss - row.StateAllowed)} · California prior {Money(row.StatePrior)} · current {Money(row.StateCurrent)}");
        }
        text.AppendLine(PriorHelp);
        text.Append("Check active participation and at least 10% ownership throughout each rental in 2025 and each loss year, ordinary passive treatment, basis, amounts at risk, and both prior California and federal balances. Check any California K-1 additions against the final member statements. Verify only listed prior Schedule E suspensions, continuing passive status, and any QBI impact separately. No professional treatment, unlisted suspensions, grouping, dispositions, additional MAGI items, other passive activities, publicly traded partnerships or passive credits. Verify each proposed Schedule E line 22 or line 28(g) amount. To replace the loss amounts after review send “passive confirm ").Append(plan.Stamp[..12].ToLowerInvariant()).Append("”. Otherwise use reviewed amounts separately.");
        return text.ToString();
    }

    private string? AnswerPassive(string command)
    {
        if (Year != 2025 || Business) return SeparateLossReview;
        if (command.StartsWith("passive prior", StringComparison.Ordinal))
        {
            var words = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return words.Length < 2 || words[1] != "prior" ? PriorHelp : RecordPrior(words);
        }
        if (command == "passive manual")
        {
            if (HasPriorPassive || HasPartnerLoss) return "Review prior balances or clear K-1 basis worksheets before leaving the calculation. " + PriorHelp;
            if (PassiveReview == null) return "No computed losses to clear. Review allowed amounts separately.";
            ClearComputedLosses();
        }
        else
        {
            if (PriorIssue() is { } issue) return issue;
            if (PlanLosses(out var capacity) is not { } plan) return capacity ?? SeparateLossReview;
            if (command != "passive confirm " + plan.Stamp[..12].ToLowerInvariant())
                return "Review the current amounts before confirming.\n" + LossSummary(plan);
            if (Applied(plan)) return "This calculation was already applied. Review each rental and any suspended losses.";
            foreach (var row in plan.Rows)
            {
                if (!row.IsRental)
                {
                    Interests[row.Key[3..]].Released = row.Allowed;
                    continue;
                }
                var a = Activities[row.Key];
                a.AllowedLoss = row.Allowed;
                a.Confirmed = false;
            }
            PassiveReview = plan.Stamp;
        }
        InvalidateDependentReview();
        RecordsChecked = false;
        return null;
    }
}
