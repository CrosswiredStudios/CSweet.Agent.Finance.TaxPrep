using System.Globalization;
using CSweet.TaxEngine.Calculations;
using System.Security.Cryptography;
using System.Text;

namespace CSweet.Agent.Finance.TaxPrep;

internal sealed partial class ReturnFile
{
    // The CTC and EIC qualifying-child tests differ. Never infer EIC status
    // from a family worksheet, an image, or a positive prior-year credit.
    public int? EarnedCreditChildren { get; set; }
    private const string EarnedHelp = "Check 2025 Form 1040 line 27a using the IRS EIC worksheet. For US wage-only cases or wages with only confirmed domestic bank interest, use “eic eligible 2” with the separately verified EIC child count (0–3, use 3 for three or more). Confirm valid SSNs, ages, US residence, relationship, support, competing claims, income exclusions, investment limits, dependency, prior disallowance and any required Form 8862. Use “eic none” if ineligible. Review other cases separately.";
    private static readonly Lazy<int[][]> Credits2025 = new(() =>
    {
        using var reader = new StreamReader(typeof(ReturnFile).Assembly.GetManifestResourceStream(
            "CSweet.Agent.Finance.TaxPrep.EarnedCredit2025.csv")!);
        string csv = reader.ReadToEnd().ReplaceLineEndings("\n");
        if (Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(csv))) != TaxEdition.For(2025).EarnedCredit.TableSha256)
            throw new InvalidDataException("Unexpected earned credit table.");
        var rows = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(row => row.Split(',').Select(c => int.Parse(c, CultureInfo.InvariantCulture)).ToArray()).ToArray();
        if (rows.Length != 1374 || rows.Any(row => row.Length != 8)) throw new InvalidDataException("Missing EIC rows.");
        return rows;
    });

    private bool WageCreditCase => Year == 2025 && !Business && Filing is "single" or "joint" or "head of household" or "surviving spouse" &&
        ConfirmedW2.Count > 0 && !WageMismatch && PendingW2 == null && Activities.Count == 0 && Interests.Count == 0 &&
        Flags.Length > 0 && !Flags.Intersect(["dependent","investments"]).Any() &&
        ReturnWages > 0 && Amounts.TryGetValue("interest", out var interest) &&
        (interest == 0 || ReviewedBankInterest != null && ReturnWages >= Edition.Bank.MinimumWages) && new[] { "other","profit","adjustments" }.All(k => Amounts.TryGetValue(k, out var a) && a == 0);
    private bool AskEarned => WageCreditCase && ReturnWages < (Filing == "joint" ? Edition.EarnedCredit.Joint : Edition.EarnedCredit.Single)[3];

    internal static int WageCredit2025(decimal wages, bool joint, int children)
    {
        if (children is < 0 or > 3) throw new ArgumentOutOfRangeException(nameof(children));
        var rules = TaxEdition.For(2025).EarnedCredit;
        if (wages < 1 || wages >= (joint ? rules.Joint : rules.Single)[children]) return 0;
        return Credits2025.Value[(int)(wages / 50)][(joint ? 4 : 0) + children];
    }

    private int ExpectedEic(decimal wage, int children)
    {
        int Lookup(int n) => WageCredit2025(n, Filing == "joint", children);
        return ReviewedBankInterest is { } bank
            ? BankInterest.Credit(Edition.Bank, checked((int)wage), bank, Lookup)
            : WageCredit2025(wage, Filing == "joint", children);
    }

    private int EarnedAmount => WageCreditCase && EarnedCreditChildren is >= 0 and <= 3
        ? ExpectedEic(ReturnWages, EarnedCreditChildren.Value) : 0;

    private string? AnswerEarned(string text)
    {
        if (!WageCreditCase) return EarnedHelp;
        if (text == "eic none") EarnedCreditChildren = -1;
        else if (text.Split(' ') is ["eic", "eligible", var count] && count is "0" or "1" or "2" or "3")
            EarnedCreditChildren = int.Parse(count, CultureInfo.InvariantCulture);
        else return EarnedHelp;
        RecordsChecked = false;
        return null;
    }
}
