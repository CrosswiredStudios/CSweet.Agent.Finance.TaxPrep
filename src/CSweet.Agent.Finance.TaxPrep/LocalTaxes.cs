using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    // These workpapers never flow into state tax or payments. Some combined
    // returns already include a local component in the reviewed state amounts.
    public Dictionary<string, Dictionary<string, decimal>> Locals { get; set; } = [];

    private const string LocalHelp = "Choose a listed state and a short locality code, then base, rate (percent), tax or paid. Example “local OH school-1234 base 35000”.";
    private string? RecordLocal(string text)
    {
        var parts = text.Split(' ', 5, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 5 || !States.ContainsKey(parts[1].ToUpperInvariant()) ||
            !Regex.IsMatch(parts[2], @"^[a-z0-9][a-z0-9-]{0,29}$")) return LocalHelp;
        string key = parts[1].ToUpperInvariant() + " " + parts[2];
        string field = parts[3];
        decimal value;
        if (field == "rate")
        {
            if (!Regex.IsMatch(parts[4], @"^[0-9]{1,3}(\.[0-9]{1,6})?$") ||
                !decimal.TryParse(parts[4], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value) || value > 100) return LocalHelp;
        }
        else if (!(field is "base" or "tax" or "paid" ||
            Year == 2026 && !Business && (field is "first" or "second" && key is "PA philly-resident" or "PA philly-nonresident" ||
                field == "q4" && key == "IN 06")) || !Amount(parts[4], out value)) return LocalHelp;
        if (!Locals.ContainsKey(key) && Locals.Count >= 64) return "The case has reached 64 local worksheets.";
        Locals.TryAdd(key, []);
        Locals[key][field] = value;
        RecordsChecked = false;
        return null;
    }

    private IEnumerable<(string Key, string Prompt)> MissingLocal()
    {
        foreach (var (key, lines) in Locals)
        {
            if (Year == 2026 && !Business && key is "PA philly-resident" or "PA philly-nonresident" && !lines.ContainsKey("rate"))
            {
                if (!lines.ContainsKey("first")) yield return ("local " + key + " first", "Philadelphia taxable earnings from January through June?");
                if (!lines.ContainsKey("second")) yield return ("local " + key + " second", "Philadelphia taxable earnings from July through December?");
            }
            if (!lines.ContainsKey("tax")) yield return ("local " + key + " tax", "Reviewed local liability after credits? Reconcile any amount already on the state return.");
            if (!lines.ContainsKey("paid")) yield return ("local " + key + " paid", "Payments for this locality? Avoid counting them twice.");
        }
    }

    private void LocalDraft(StringBuilder output)
    {
        foreach (var (key, lines) in Locals)
        {
            output.AppendLine($"\n### {Year} local worksheet · {key}");
            foreach (var (field, n) in lines)
                output.AppendLine($"- {field} · {(field == "rate" ? n.ToString(CultureInfo.InvariantCulture) + "%" : Money(n))}");
            if (lines.TryGetValue("rate", out var supplied))
            {
                if (lines.TryGetValue("base", out var localBase))
                    output.AppendLine($"User-supplied local rate check · {Money(localBase * supplied / 100)}.");
                else output.AppendLine("Supply the base for this local rate.");
            }
            else if (Year == 2026 && !Business)
            {
                string area = key[..2], place = key[3..];
                string status = States[area].Filing == "" ? Filing : States[area].Filing;
                if (area == "PA" && place is "philly-resident" or "philly-nonresident")
                {
                    output.AppendLine("[Philadelphia earnings tax](https://www.phila.gov/services/payments-assistance-taxes/taxes/income-taxes/earnings-tax-employees/) · enter first and second half taxable earnings separately. Exclude wages already subject to city wage tax.");
                    if (lines.TryGetValue("first", out var h1) && lines.TryGetValue("second", out var h2))
                    {
                        decimal total = place == "philly-resident" ? h1 * .0374m + h2 * .03735m : h1 * .0343m + h2 * .03425m;
                        output.AppendLine($"Split-year earnings check · {Money(total)}.");
                    }
                }
                else if (area == "IN" && County(place, 92, out int indiana))
                {
                    output.AppendLine("[Indiana county rates](https://www.in.gov/dor/files/reference/dn01.pdf) · verify residence and effective dates. Withholding comparison only.");
                    if (indiana == 6) output.AppendLine("Boone changed in October. Enter q4 for October–December only. Check the earlier period separately.");
                    if (lines.TryGetValue(indiana == 6 ? "q4" : "base", out var wages))
                        output.AppendLine($"County withholding check · {Money(wages * Indiana[indiana - 1])}.");
                }
                else if (lines.TryGetValue("base", out var taxable) && status != "")
                {
                    if (key == "NY nyc")
                        output.AppendLine($"[NYC resident check](https://www.tax.ny.gov/pdf/2026/inc/it2105i_2026.pdf) · {Money(Nyc(taxable, status))} before credits. Use only for full-year city residents.");
                    if (area == "MD" && County(place, 24, out int maryland))
                        output.AppendLine($"[Maryland resident county check](https://www.marylandcomptroller.gov/content/dam/mdcomp/tax/legal-publications/facts/withholding-tax-facts-2026.pdf) · {Money(Maryland(taxable, status, maryland))} before credits.");
                }
            }
            output.AppendLine("Separate reconciliation only. Do not add amounts already included in another return.");
            if (lines.TryGetValue("tax", out var tax) && lines.TryGetValue("paid", out var paid)) Settlement(output, tax, paid);
            else output.AppendLine("Local settlement pending reviewed tax and payments.");
        }
    }

    private static bool County(string place, int count, out int id) =>
        int.TryParse(place, out id) && place.Length == 2 && id > 0 && id <= count;

    // DOR Departmental Notice 1, effective October 1. County codes 01 through 92.
    private static readonly decimal[] Indiana = [
        .016m,.0159m,.0175m,.0179m,.025m,.0171m,.025234m,.024733m,.0295m,.02m,
        .0235m,.0265m,.0165m,.015m,.014m,.0245m,.0213m,.015m,.012m,.02m,
        .0282m,.0189m,.021m,.017m,.0288m,.013m,.0275m,.0235m,.011m,.0194m,
        .01m,.017m,.0202m,.0235m,.0195m,.021m,.02864m,.025m,.0103m,.025m,
        .014m,.017m,.01m,.0165m,.015m,.0145m,.0175m,.0225m,.0202m,.0125m,
        .025m,.0254m,.0214m,.0265m,.0272m,.01m,.0175m,.02m,.0175m,.025m,
        .0265m,.014m,.012m,.005m,.0145m,.0285m,.023m,.03m,.0238m,.0215m,
        .0175m,.0216m,.017m,.008m,.0171m,.0199m,.017m,.0145m,.0128m,.026m,
        .0275m,.0125m,.015m,.02m,.029m,.0212m,.01m,.02m,.0125m,.021m,
        .0232m,.016829m];

    private static decimal Maryland(decimal amount, string status, int county)
    {
        bool family = status is "joint" or "surviving spouse" or "head of household";
        ReadOnlySpan<decimal> rates = [3.20m,0,3.20m,3.20m,3.20m,3.20m,3.03m,2.74m,3.03m,3.30m,0,2.65m,
            3.06m,3.20m,3.30m,3.20m,3.20m,3.20m,3.20m,3.20m,2.40m,2.95m,3.20m,2.25m];
        return county switch
        {
            2 => Progressive(amount, family ? [75000, 480000] : [50000, 400000], [2.7m, 2.94m, 3.2m]),
            11 => Progressive(amount, family ? [25000, 100000, 250000] : [25000, 50000, 150000], [2.25m, 2.75m, 2.96m, 3.2m]),
            _ => amount * rates[county - 1] / 100
        };
    }

    private static decimal Nyc(decimal x, string status)
    {
        (int a, int b, int c, int taxA, int taxB, int taxC) = status switch
        {
            "joint" or "surviving spouse" => (21600, 45000, 90000, 665, 1545, 3264),
            "head of household" => (14400, 30000, 60000, 443, 1030, 2176),
            _ => (12000, 25000, 50000, 369, 858, 1813)
        };
        return x <= a ? x * .03078m : x <= b ? taxA + (x - a) * .03762m : x <= c ? taxB + (x - b) * .03819m : taxC + (x - c) * .03876m;
    }
}
