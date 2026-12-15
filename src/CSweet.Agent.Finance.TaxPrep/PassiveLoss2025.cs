using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    // A confirmation is bound to the actual activities, classification and reviewed edition.
    public string? PassiveReview { get; set; }
    private sealed record PassiveRow(string Key, decimal Current, decimal Prior, decimal Allowed = 0)
    {
        public bool IsRental => Rental(Key);
        public decimal Loss => Math.Max(0, -Current) + Prior;
        public decimal OverallLoss => Math.Max(0, Prior - Current);
    }
    private sealed record LossPlan(string Stamp, decimal ModifiedIncome, decimal PassiveGains,
        decimal Special, PassiveRow[] Rows);

    private const string SeparateLossReview = "Check the 2025 Form 8582 calculation separately. This worksheet needs a single or joint guided return with confirmed W-2s, completed direct residential rentals and final ordinary partnership income or reviewed passive box 1 losses. Use whole dollars, classify each K-1 and exclude personal use, unsupported assets and unallocated improvements. Only matching continuing Schedule E carryovers qualify. Use “passive manual” to clear a previous calculation, then enter reviewed losses by property.";

    // Largest remainders preserve each whole-dollar total without depending on insertion order.
    private static decimal[] Allocate(decimal total, decimal[] weights)
    {
        decimal sum = weights.Sum();
        if (total == 0) return new decimal[weights.Length];
        var amounts = weights.Select(n => decimal.Floor(n * total / sum)).ToArray();
        foreach (int i in Enumerable.Range(0, weights.Length)
                     .OrderByDescending(i => weights[i] * total % sum).Take((int)(total - amounts.Sum())))
            amounts[i]++;
        return amounts;
    }

    private LossPlan? PlanLosses()
    {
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
        var rows = rentals.Select(p => new PassiveRow(p.Key, p.Value.Net(true), p.Value.Prior?.Federal ?? 0))
            .Concat(shares.Where(p => p.Value.OrdinaryTreatment == "passive")
                .Select(p => new PassiveRow("k1 " + p.Key, p.Value.PassiveCurrent, p.Value.Prior?.Federal ?? 0)))
            .ToArray();
        var losses = rows.Where(row => row.Loss > 0).ToArray();
        if (losses.Length == 0 || losses.Any(r => r.Loss > 99999999) ||
            losses.Count(r => r.OverallLoss > 0) > 3) return null;
        decimal active = shares.Where(p => p.Value.OrdinaryTreatment == "nonpassive").Sum(p => p.Value.Ordinary);
        decimal gains = rows.Sum(r => Math.Max(0, r.Current));
        decimal excess = Math.Max(0, losses.Sum(r => r.Loss) - gains);
        decimal rentalLoss = Math.Max(0, -rows.Where(r => r.IsRental).Sum(r => r.Current - r.Prior));
        var rules = Edition.Passive;
        decimal wages = ReturnWages;
        decimal modified = wages + Income("interest") + active;
        decimal cap = Math.Min(rules.Maximum, Dollars(Math.Max(0, rules.Ceiling - modified) * rules.Rate));
        // Part VI applies only to rental activities with overall losses.
        // Part VII allocates the remaining suspension across both types.
        decimal special = Math.Min(cap, Math.Min(excess, rentalLoss));
        var allowance = Allocate(special, losses.Select(r => r.IsRental ? r.OverallLoss : 0).ToArray());
        var remaining = losses.Select((r, i) => r.OverallLoss - allowance[i]).ToArray();
        var suspended = Allocate(excess - special, remaining);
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
        return new(Convert.ToHexString(SHA256.HashData(stamp)), modified, gains, special,
            losses.Select((p, i) => p with { Allowed = p.Loss - suspended[i] }).ToArray());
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

    internal string PassivePreview() => PriorIssue() ?? (PlanLosses() is { } p ? LossSummary(p) : SeparateLossReview + " " + PriorHelp);

    private static string LossSummary(LossPlan plan)
    {
        var text = new StringBuilder();
        text.AppendLine($"2025 Form 8582 · Modified income {Money(plan.ModifiedIncome)} · Other passive income including profitable rentals {Money(plan.PassiveGains)} · Special allowance {Money(plan.Special)}");
        foreach (var row in plan.Rows)
            text.AppendLine($"{row.Key} · current {Money(row.Current)} · prior {Money(row.Prior)} · loss {Money(row.Loss)} · allowed {Money(row.Allowed)} · suspended {Money(row.Loss - row.Allowed)}");
        text.AppendLine(PriorHelp);
        text.Append("Check active participation and at least 10% ownership throughout each rental in 2025 and each loss year, ordinary passive treatment, basis, amounts at risk, and matching California amounts. Verify only listed prior Schedule E suspensions, continuing passive status, and any QBI impact separately. No professional treatment, unlisted suspensions, grouping, dispositions, additional MAGI items, other passive activities, publicly traded partnerships or passive credits. Verify each proposed Schedule E line 22 or line 28(g) amount. To replace the loss amounts after review send “passive confirm ").Append(plan.Stamp[..12].ToLowerInvariant()).Append("”. Otherwise use reviewed amounts separately.");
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
            if (PlanLosses() is not { } plan) return SeparateLossReview;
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
