using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    // Method and previously allowed or allowable depreciation belong to each
    // asset, not to the property as a whole. Never infer a method from a total.
    internal sealed record PriorAsset(int Year, int Month, decimal Basis, string Method, decimal Prior)
    {
        internal string Marker => FormattableString.Invariant($"{Year}:{Month}:{Basis:0}:{Method}:{Prior:0}");
    }

    private const string HistoryHelp = "For a prior residential building use “prior sl AMOUNT” or “prior table AMOUNT” after the service month. For each earlier improvement add “asset BASIS YEAR MONTH METHOD AMOUNT” before 2025 additions. Match whole-dollar depreciation through 2024 under the original method. Check corrections, short years, basis changes, ADS and state differences separately.";

    private static readonly Lazy<int[][]> ResidentialRates = new(() =>
    {
        using var reader = new StreamReader(typeof(ReturnFile).Assembly.GetManifestResourceStream(
            "CSweet.Agent.Finance.TaxPrep.ResidentialTable2025.csv")!);
        string csv = reader.ReadToEnd().ReplaceLineEndings("\n");
        if (Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(csv))) !=
            "6CC8A90A69BFA8A6ACE3F33880B5A409EFF9414EC8DB2E24FFD14BBF9D7074F5")
            throw new InvalidDataException("Unexpected Table A-6.");
        return csv.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(row => row.Split(',').Select(x => int.Parse(x, CultureInfo.InvariantCulture)).ToArray()).ToArray();
    });

    // IRS Pub. 946 (2025), chapter 4 and Table A-6. Replay whole-dollar
    // calendar years without switching methods or applying a catch-up amount.
    private decimal AnnualExpense(PriorAsset asset, int year, decimal taken)
    {
        int age = year - asset.Year;
        decimal left = asset.Basis - taken;
        if (left <= 0) return 0;
        if (asset.Method == "table")
        {
            var rates = ResidentialRates.Value;
            return age >= rates.Length ? 0 : Math.Min(left, Dollars(asset.Basis * rates[age][asset.Month] / 100000m));
        }
        decimal elapsed = age == 0 ? 0 : 12m * age - asset.Month + .5m;
        decimal remaining = Edition.ResidentialMonths - elapsed;
        if (remaining <= 0) return 0;
        decimal months = age == 0 ? 12.5m - asset.Month : Math.Min(remaining, 12m);
        return Dollars(left * months / remaining);
    }

    private bool MatchedHistory(PriorAsset[] history, int year, int month, decimal basis)
    {
        if (Year != 2025 || history.Length is < 1 or > 8 ||
            (history[0].Year, history[0].Month, history[0].Basis) != (year, month, basis)) return false;
        foreach (var item in history)
        {
            if (item.Year < year || item.Year >= Year || item.Month is < 1 or > 12 ||
                item.Year == year && item.Month < month || item.Basis is <= 0 or > 99999999 ||
                item.Basis != Dollars(item.Basis) || item.Method is not ("sl" or "table")) return false;
            decimal taken = 0;
            for (int y = item.Year; y < Year; y++) taken += AnnualExpense(item, y, taken);
            if (taken != item.Prior) return false;
            // Rounded table percentages can leave an unexplained residual.
            // Never increase a deduction to consume it.
            if (item.Method == "table" && Year - item.Year >= (item.Month <= 6 ? 27 : 28) &&
                taken + AnnualExpense(item, Year, taken) != item.Basis) return false;
        }
        return true;
    }

    private string? ReadHistory(string[] words, ref int pos, int year, int month, decimal basis, out PriorAsset[] history)
    {
        history = [];
        if (pos >= words.Length || words[pos] != "prior") return null;
        if (Year != 2025 || year >= Year || pos + 2 >= words.Length || !Amount(words[pos + 2], out decimal prior))
            return HistoryHelp;
        var assets = new List<PriorAsset> { new(year, month, basis, words[pos + 1], prior) };
        pos += 3;
        while (pos < words.Length && words[pos] == "asset")
        {
            if (pos + 5 >= words.Length || assets.Count == 8 || !Amount(words[pos + 1], out decimal cost) ||
                !int.TryParse(words[pos + 2], out int placed) || !int.TryParse(words[pos + 3], out int service) ||
                !Amount(words[pos + 5], out decimal accumulated)) return HistoryHelp;
            assets.Add(new(placed, service, cost, words[pos + 4], accumulated));
            pos += 6;
        }
        history = assets.ToArray();
        return MatchedHistory(history, year, month, basis) ? null :
            "The asset history does not reconcile. Check the original schedules and remaining basis before replacing this worksheet. " + HistoryHelp;
    }

    private void ShowHistory(StringBuilder output, string key, OwnerActivity sheet)
    {
        foreach (var (index, asset) in sheet.History.Index())
        {
            var charge = AnnualExpense(asset, Year, asset.Prior);
            string label = index == 0 ? "building" : $"improvement {index}";
            string method = asset.Method == "sl" ? "straight line without tables" : "Table A-6";
            output.AppendLine($"{key} · {label} · {asset.Month:00}/{asset.Year} · {method} · basis {Money(asset.Basis)} · through 2024 {Money(asset.Prior)} · 2025 {Money(charge)} · remaining {Money(asset.Basis - asset.Prior - charge)}.");
        }
    }
}
