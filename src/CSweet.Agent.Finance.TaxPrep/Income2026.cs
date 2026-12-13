namespace CSweet.Agent.Finance.TaxPrep;

/// <summary>Ordinary income schedules on a jurisdiction-specific base. See Sources2026.json.
/// Rates are percentages. These computations stop before tax-table rounding, credits,
/// additional taxes, alternative bases and any required whole-year allocation.</summary>
internal sealed partial class ReturnFile
{
    internal static bool Territory(string code) => code is "AS" or "GU" or "MP" or "PR" or "VI";
    internal static bool Alternative(string code, bool company) => company
        ? code is "NV" or "OH" or "SD" or "TX" or "WA" or "WY"
        : code is "AK" or "FL" or "NH" or "NV" or "SD" or "TN" or "TX" or "WA" or "WY";

    internal static decimal Resident2026(string code, string status, decimal amount)
    {
        if (amount < 0) throw new ArgumentOutOfRangeException(nameof(amount));
        bool joint = status is "joint" or "surviving spouse";
        bool head = status == "head of household";
        bool separate = status == "separate";
        if (!joint && !head && !separate && status != "single") throw new ArgumentException("Confirm state filing status.");
        decimal P(decimal[] edges, decimal[] rates) => Progressive(amount, edges, rates);
        if (TaxEdition.For(2026).Resident.TryGetValue(code, out var schedule))
            return schedule.For(status).Compute(amount);
        // Special worksheets stay explicit. Never substitute an ordinary bracket
        // calculation for a missing jurisdiction or an annual program.
        return code switch
        {
            "AR" => Arkansas2026(amount),
            "KS" => amount <= (joint ? 46000 : 23000) ? amount * .052m : amount * .0558m - (joint ? 175 : 87),
            "ME" => P(joint ? [54850, 129750] : head ? [41100, 97300] : [27400, 64850], [5.8m, 6.75m, 7.15m]) +
                Math.Max(0, amount - (joint || head ? 1500000 : separate ? 750000 : 1000000)) * .02m,
            "OH" => amount <= 26050 ? 0 : 332 + (amount - 26050) * .0275m,
            _ => throw new ArgumentOutOfRangeException(nameof(code))
        };
    }

    // 2026 AR1000ES, pp. 2–3. A special table replaces the ordinary
    // bracket in the transition from the low-income to the high-income schedule.
    private static decimal Arkansas2026(decimal income)
    {
        var x = decimal.Floor(income);
        if (x is >= 94701 and < 97601)
        {
            ReadOnlySpan<int> tax = [3136,3150,3163,3177,3191,3204,3218,3232,3245,3259,3273,3287,3300,3314,3328,
                3341,3355,3369,3382,3396,3410,3424,3437,3451,3465,3478,3492,3506,3519];
            return tax[(int)(x - 94701) / 100];
        }
        return x switch
        {
            < 5600 => 0,
            < 11200 => (x - 5599.99m) * .02m,
            < 16000 => 111 + (x - 11199.99m) * .03m,
            < 26400 => 255 + (x - 15999.99m) * .034m,
            < 30000 => 608 + (x - 26399.99m) * .037m,
            < 94701 => 741 + (x - 29999.99m) * .037m,
            < 100000 => 3533 + (x - 97600.99m) * .037m,
            _ => 3618 + (x - 99999.99m) * .037m
        };
    }

    internal static decimal Corporate2026(string code, decimal amount, decimal? entireNetIncome = null)
    {
        if (amount < 0) throw new ArgumentOutOfRangeException(nameof(amount));
        if (TaxEdition.For(2026).Corporate.TryGetValue(code, out var schedule))
            return schedule.Default.Compute(amount);
        return code switch
        {
            "NJ" when entireNetIncome.HasValue => amount * (entireNetIncome.Value switch
                { <= 50000 => 6.5m, <= 100000 => 7.5m, _ => 9m }) / 100,
            "NY" => amount * (amount > 5000000 ? 7.25m : 6.5m) / 100,
            _ => throw new ArgumentOutOfRangeException(nameof(code))
        };
    }
}
