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
        decimal scaled = joint ? 2 : head ? 1.5m : 1;
        return code switch
        {
            "AL" => P(joint ? [1000, 6000] : [500, 3000], [2, 4, 5]),
            "AZ" => amount * .025m,
            "AR" => Arkansas2026(amount),
            "CA" => P(joint ? [22912, 54314, 85722, 118996, 150394, 768218, 921854, 1536426] :
                head ? [22927, 54316, 70018, 86654, 102356, 522385, 626864, 1044771] :
                [11456, 27157, 42861, 59498, 75197, 384109, 460927, 768213],
                [1, 2, 4, 6, 8, 9.3m, 10.3m, 11.3m, 12.3m]),
            "CO" => amount * .044m,
            "CT" => P(joint ? [20000, 100000, 200000, 400000, 500000, 1000000] :
                head ? [16000, 80000, 160000, 320000, 400000, 800000] : [10000, 50000, 100000, 200000, 250000, 500000],
                [2, 4.5m, 5.5m, 6, 6.5m, 6.9m, 6.99m]),
            "DE" => P([2000, 5000, 10000, 20000, 25000, 60000], [0, 2.2m, 3.9m, 4.8m, 5.2m, 5.55m, 6.6m]),
            "DC" => P([10000, 40000, 60000, 250000, 500000, 1000000], [4, 6, 6.5m, 8.5m, 9.25m, 9.75m, 10.75m]),
            "GA" => amount * .0499m,
            "HI" => P(new decimal[] { 9600, 14400, 19200, 24000, 36000, 48000, 125000, 175000, 225000, 275000, 325000 }
                .Select(x => x * scaled).ToArray(), [1.4m, 3.2m, 5.5m, 6.4m, 6.8m, 7.2m, 7.6m, 7.9m, 8.25m, 9, 10, 11]),
            // Idaho's input is the taxable remainder after the state's zero-rate allowance.
            "ID" => amount * .053m,
            "IL" => amount * .0495m,
            "IN" => amount * .0295m,
            "IA" => amount * .038m,
            "KS" => amount <= (joint ? 46000 : 23000) ? amount * .052m : amount * .0558m - (joint ? 175 : 87),
            "KY" => amount * .035m,
            "LA" => amount * .03m,
            "ME" => P(joint ? [54850, 129750] : head ? [41100, 97300] : [27400, 64850], [5.8m, 6.75m, 7.15m]) +
                Math.Max(0, amount - (joint || head ? 1500000 : separate ? 750000 : 1000000)) * .02m,
            "MD" => P(joint || head ? [1000, 2000, 3000, 150000, 175000, 225000, 300000, 600000, 1200000] :
                [1000, 2000, 3000, 100000, 125000, 150000, 250000, 500000, 1000000], [2, 3, 4, 4.75m, 5, 5.25m, 5.5m, 5.75m, 6.25m, 6.5m]),
            "MA" => P([1107750], [5, 9]),
            "MI" => amount * .0425m,
            "MN" => P(joint ? [50280, 199750, 348890] : head ? [42340, 170140, 278810] :
                separate ? [25140, 99875, 174445] : [34390, 112980, 209740], [5.35m, 6.8m, 7.85m, 9.85m]),
            "MS" => Math.Max(0, amount - 10000) * .04m,
            "MO" => P([1348, 2696, 4044, 5392, 6740, 8088, 9436], [0, 2, 2.5m, 3, 3.5m, 4, 4.5m, 4.7m]),
            "MT" => P([47500 * scaled], [4.7m, 5.65m]),
            "NE" => P(joint ? [8250, 49530] : head ? [7700, 39620] : [4130, 24760], [2.46m, 3.51m, 4.55m]),
            "NJ" => joint || head
                ? P([20000, 50000, 70000, 80000, 150000, 500000, 1000000], [1.4m, 1.75m, 2.45m, 3.5m, 5.525m, 6.37m, 8.97m, 10.75m])
                : P([20000, 35000, 40000, 75000, 500000, 1000000], [1.4m, 1.75m, 3.5m, 5.525m, 6.37m, 8.97m, 10.75m]),
            "NM" => P(joint || head ? [8000, 25000, 50000, 100000, 315000] : separate ? [4000, 12500, 25000, 50000, 157500] :
                [5500, 16500, 33500, 66500, 210000], [1.5m, 3.2m, 4.3m, 4.7m, 4.9m, 5.9m]),
            "NY" => P(joint ? [17150, 23600, 27900, 161550, 323200, 2155350, 5000000, 25000000] :
                head ? [12800, 17650, 20900, 107650, 269300, 1616450, 5000000, 25000000] :
                [8500, 11700, 13900, 80650, 215400, 1077550, 5000000, 25000000], [3.9m, 4.4m, 5.15m, 5.4m, 5.9m, 6.85m, 9.65m, 10.3m, 10.9m]),
            "NC" => amount * .0399m,
            "ND" => P(joint ? [82800, 304850] : head ? [66400, 277600] : separate ? [41400, 152425] : [49575, 250400], [0, 1.95m, 2.5m]),
            "OH" => amount <= 26050 ? 0 : 332 + (amount - 26050) * .0275m,
            "OK" => P(joint || head ? [7500, 9800, 14400] : [3750, 4900, 7200], [0, 2.5m, 3.5m, 4.5m]),
            "OR" => P(joint || head ? [9100, 22800, 250000] : [4550, 11400, 125000], [4.75m, 6.75m, 8.75m, 9.9m]),
            "PA" => amount * .0307m,
            "RI" => P([82050, 186450], [3.75m, 4.75m, 5.99m]),
            "SC" => P([30000], [1.99m, 5.21m]),
            "UT" => amount * .0445m,
            "VT" => P(joint ? [84700, 204750, 312050] : head ? [68000, 175500, 284150] :
                separate ? [42350, 102375, 156025] : [50750, 122850, 256300], [3.35m, 6.6m, 7.6m, 8.75m]),
            "VA" => P([3000, 5000, 17000], [2, 3, 5, 5.75m]),
            "WV" => P(separate ? [5000, 12500, 20000, 30000] : [10000, 25000, 40000, 60000], [2.11m, 2.81m, 3.16m, 4.22m, 4.58m]),
            "WI" => P(joint ? [20150, 69260, 443630] : separate ? [10080, 34630, 221820] : [15110, 51950, 332720], [3.5m, 4.4m, 5.3m, 7.65m]),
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
        decimal P(decimal[] edges, decimal[] rates) => Progressive(amount, edges, rates);
        var percent = code switch
        {
            "AL" => 6.5m,
            "AZ" => 4.9m,
            "CA" => 8.84m,
            "CO" => 4.4m,
            "CT" => 7.5m,
            "DE" => 8.7m,
            "DC" => 8.25m,
            "FL" => 5.5m,
            "GA" => 4.99m,
            "ID" => 5.3m,
            "IL" => 7m,
            "IN" => 4.9m,
            "KY" => 5m,
            "LA" => 5.5m,
            "MD" => 8.25m,
            "MA" => 8m,
            "MI" => 6m,
            "MN" => 9.8m,
            "MO" => 4m,
            "MT" => 6.75m,
            "NE" => 4.55m,
            "NH" => 7.5m,
            "NM" => 5.9m,
            "NC" => 2m,
            "OK" => 4m,
            "PA" => 7.49m,
            "RI" => 7m,
            "SC" => 5m,
            "TN" => 6.5m,
            "UT" => 4.45m,
            "VA" => 6m,
            "WV" => 6.5m,
            "WI" => 7.9m,
            // NJ selects a rate using entire net income, not just apportioned income.
            "NJ" when entireNetIncome.HasValue => entireNetIncome.Value switch { <= 50000 => 6.5m, <= 100000 => 7.5m, _ => 9m },
            "NY" => amount > 5000000 ? 7.25m : 6.5m,
            _ => 0m
        };
        if (percent > 0) return amount * percent / 100;
        return code switch
        {
            "AK" => P([25000, 49000, 74000, 99000, 124000, 148000, 173000, 198000, 222000], [0, 2, 3, 4, 5, 6, 7, 8, 9, 9.4m]),
            "AR" => P([3000, 6000, 11000], [1, 2, 3, 4.3m]),
            "HI" => P([25000, 100000], [4.4m, 5.4m, 6.4m]),
            "IA" => P([100000], [5.5m, 7.1m]),
            "KS" => P([50000], [3.5m, 6.5m]),
            "ME" => P([350000, 1050000, 3500000], [3.5m, 7.93m, 8.33m, 8.93m]),
            "MS" => P([5000, 10000], [0, 4, 5]),
            "ND" => P([25000, 50000], [1.41m, 3.55m, 4.31m]),
            "OR" => P([1000000], [6.6m, 7.6m]),
            "VT" => P([10000, 25000], [6, 7, 8.5m]),
            _ => throw new ArgumentOutOfRangeException(nameof(code))
        };
    }
}
