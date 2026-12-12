namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    // CT-1040 instructions Tables C and D. Each step applies as soon as
    // income exceeds its lower bound. MFS has its own Table C only.
    private static decimal ConnecticutAdjustment(decimal agi, string filing)
    {
        bool joint = filing is "joint" or "surviving spouse", head = filing == "head of household";
        decimal Units(int start, int width, int cap) =>
            Math.Clamp(decimal.Ceiling((agi - start) / width), 0, cap);
        decimal phase = filing switch
        {
            "single" => 25 * Units(56500, 5000, 10),
            "separate" => 25 * Units(50250, 2500, 10),
            "head of household" => 40 * Units(78500, 4000, 10),
            _ => 50 * Units(100500, 5000, 10)
        };
        if (head) return phase + 40 * Units(168000, 8000, 10) + 140 * Units(320000, 8000, 30) + 80 * Units(800000, 8000, 9);
        int scale = joint ? 2 : 1;
        return phase + scale * (25 * Units(105000 * scale, 5000 * scale, 10) + 90 * Units(200000 * scale, 5000 * scale, 30) + 50 * Units(500000 * scale, 5000 * scale, 9));
    }

    // IT-2105-I worksheets 1–16. Taxable income selects the row and
    // NY adjusted gross income controls the four-decimal phase-in.
    private static decimal NewYorkRecapture(decimal agi, decimal income, string filing, decimal regular)
    {
        if (agi <= 107650) return regular;
        if (agi > 25000000) return income * .109m;
        bool joint = filing is "joint" or "surviving spouse", head = filing == "head of household";
        decimal Fraction(decimal floor) => decimal.Round(Math.Clamp((agi - floor) / 50000, 0, 1), 4, MidpointRounding.AwayFromZero);
        int first = joint ? 161550 : head ? 269300 : 215400;
        if (income <= first) return regular + (income * (joint ? .054m : .059m) - regular) * Fraction(107650);
        if (income > 5000000) return regular + (joint ? 64561 : head ? 48606 : 32786) + 32500 * Fraction(5000000);
        if (joint)
        {
            if (income <= 323200) return regular + 333 + 807 * Fraction(161550);
            if (income <= 2155350) return regular + 1140 + 3071 * Fraction(323200);
            return regular + 4211 + 60350 * Fraction(2155350);
        }
        if (head) return income <= 1616450 ? regular + 787 + 2559 * Fraction(269300) : regular + 3346 + 45260 * Fraction(1616450);
        return income <= 1077550 ? regular + 567 + 2047 * Fraction(215400) : regular + 2614 + 30172 * Fraction(1077550);
    }

    // Exact categories on the Nevada return. An unknown industry is
    // never defaulted to the "unclassified" rate.
    private static decimal? NevadaRate(string category) => category switch
    {
        "11" => .00063m,
        "21" => .00051m,
        "22" or "517" => .00136m,
        "23" => .00083m,
        "31" or "32" or "33" => .00091m,
        "42" => .00101m,
        "retail" or "44" or "45" or "52" => .00111m,
        "481" => .00058m,
        "484" => .00202m,
        "482" => .00331m,
        "483" or "485" or "486" or "487" or "488" or "491" or "492" => .00129m,
        "493" or "519" or "92" => .00128m,
        "511" or "512" or "515" or "518" => .00253m,
        "53" => .00250m,
        "professional" or "54" => .00181m,
        "55" => .00137m,
        "561" => .00154m,
        "562" => .00261m,
        "61" => .00281m,
        "62" => .00190m,
        "71" => .00240m,
        "721" => .00200m,
        "722" => .00194m,
        "81" => .00142m,
        _ => null
    };
}
