using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    // A confirmation is bound to the actual activities, classification and reviewed edition.
    public string? PassiveReview { get; set; }
    private sealed record RentalLoss(string Key, decimal Loss, decimal Allowed);
    private sealed record LossPlan(string Stamp, decimal ModifiedIncome, decimal PassiveGains,
        decimal Special, RentalLoss[] Rentals);

    private const string SeparateLossReview = "Check the 2025 Form 8582 calculation separately. This worksheet needs a single or joint guided return with confirmed W-2s, completed direct residential rentals and final ordinary partnership income only. Use whole dollars, classify each K-1 and exclude personal use, unsupported assets, unallocated improvements and carryovers. Use “passive manual” to clear a previous calculation, then enter reviewed losses by property.";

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
            !Amounts.TryGetValue("wages", out decimal wages) || wages <= 0 || wages != Dollars(wages) ||
            Amounts.Any(x => !HasOwnerPay(x.Key) && x.Value != 0)) return null;

        var rentals = Activities.OrderBy(p => p.Key, StringComparer.Ordinal).ToArray();
        var shares = Interests.OrderBy(p => p.Key, StringComparer.Ordinal).ToArray();
        if (rentals.Any(p => !p.Value.Complete(true) || p.Value.Value("personal") != 0 ||
                p.Value.Value("rented") <= 0 || UnallocatedImprovements(p.Value) ||
                !CheckBuilding(p.Value) ||
                p.Value.Lines.Values.Concat(p.Value.Costs.Values).Any(x => x != Dollars(x))) ||
            shares.Any(p => !OrdinaryShare(p.Value))) return null;
        var losses = rentals.Where(p => p.Value.Net(true) < 0).ToArray();
        if (losses.Length == 0) return null;
        decimal active = shares.Where(p => p.Value.OrdinaryTreatment == "nonpassive").Sum(p => p.Value.Ordinary);
        decimal gains = rentals.Sum(p => Math.Max(0, p.Value.Net(true))) + shares.Sum(p => p.Value.Ordinary) - active;
        var amounts = losses.Select(p => -p.Value.Net(true)).ToArray();
        decimal excess = Math.Max(0, amounts.Sum() - gains);
        var rules = Edition.Passive;
        decimal modified = wages + active;
        decimal special = Math.Min(excess, Math.Min(rules.Maximum, Dollars(Math.Max(0, rules.Ceiling - modified) * rules.Rate)));
        var allowance = Allocate(special, amounts);
        var remaining = amounts.Select((loss, i) => loss - allowance[i]).ToArray();
        var suspended = Allocate(excess - special, remaining);
        var stamp = JsonSerializer.SerializeToUtf8Bytes(new
        {
            Edition.Fingerprint, Filing, wages,
            properties = rentals.Select(p => new { p.Key, lines = p.Value.Lines.OrderBy(x => x.Key, StringComparer.Ordinal),
                costs = p.Value.Costs.OrderBy(x => x.Key, StringComparer.Ordinal), p.Value.BuildingBasis, p.Value.ServiceYear, p.Value.ServiceMonth, p.Value.Additions }),
            shares = shares.Select(p => new { p.Key, p.Value.Ordinary, p.Value.Earnings, p.Value.OrdinaryTreatment })
        });
        return new(Convert.ToHexString(SHA256.HashData(stamp)), modified, gains, special,
            losses.Select((p, i) => new RentalLoss(p.Key, amounts[i], amounts[i] - suspended[i])).ToArray());
    }

    private static bool OrdinaryShare(Interest k) => k.Form == "1065" && k.Confirmed && k.Ordinary > 0 &&
        k.Ordinary == Dollars(k.Ordinary) && k.Rental == 0 && (k.Earnings == 0 || k.Earnings == k.Ordinary && k.OrdinaryTreatment == "nonpassive") && k.Guaranteed == 0 &&
        k.OrdinaryTreatment is "passive" or "nonpassive";

    private bool Applied(LossPlan plan) => PassiveReview == plan.Stamp &&
        plan.Rentals.All(x => Activities[x.Key].AllowedLoss == x.Allowed);

    internal string PassivePreview() => PlanLosses() is { } p ? LossSummary(p) : SeparateLossReview;

    private static string LossSummary(LossPlan plan)
    {
        var text = new StringBuilder();
        text.AppendLine($"2025 Form 8582 · Modified income {Money(plan.ModifiedIncome)} · Other passive income including profitable rentals {Money(plan.PassiveGains)} · Special allowance {Money(plan.Special)}");
        foreach (var row in plan.Rentals)
            text.AppendLine($"{row.Key} · loss {Money(row.Loss)} · allowed {Money(row.Allowed)} · suspended {Money(row.Loss - row.Allowed)}");
        text.Append("Check active participation and at least 10% ownership throughout each rental, ordinary passive treatment, basis, amounts at risk, and matching California amounts. No professional treatment, prior suspensions, grouping, dispositions, additional MAGI items, other passive activities, publicly traded partnerships or passive credits. Verify each proposed line 22 amount. To replace the loss amounts after review send “passive confirm ").Append(plan.Stamp[..12].ToLowerInvariant()).Append("”. Otherwise use reviewed amounts separately.");
        return text.ToString();
    }

    private string? AnswerPassive(string command)
    {
        if (Year != 2025 || Business) return SeparateLossReview;
        if (command == "passive manual")
        {
            if (PassiveReview == null) return "No computed losses to clear. Review allowed amounts separately.";
            foreach (var a in Activities.Values.Where(a => a.AllowedLoss != null))
            {
                a.AllowedLoss = null;
                a.Confirmed = false;
            }
            PassiveReview = null;
        }
        else
        {
            if (PlanLosses() is not { } plan) return SeparateLossReview;
            if (command != "passive confirm " + plan.Stamp[..12].ToLowerInvariant())
                return "Review the current amounts before confirming.\n" + LossSummary(plan);
            if (Applied(plan)) return "This calculation was already applied. Review each rental and any suspended losses.";
            foreach (var row in plan.Rentals)
            {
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
