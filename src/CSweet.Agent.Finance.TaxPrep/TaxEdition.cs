using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

using CSweet.TaxEngine.Calculations;

namespace CSweet.Agent.Finance.TaxPrep;

// Rate data is declarative. No code, expressions or paths from the rulebook
// are executed. An edition only becomes visible after the whole file passes.
internal sealed record RateBands(ImmutableArray<decimal> Edges, ImmutableArray<decimal> Rates)
{
    internal void Validate()
    {
        if (Edges.IsDefault || Rates.IsDefault || Edges.Length > 64 || Rates.Length != Edges.Length + 1 ||
            Rates.Any(r => r is < 0 or > 100)) throw new InvalidDataException("Invalid marginal rates.");
        decimal prior = 0;
        foreach (var edge in Edges)
        {
            if (edge <= prior || edge > 100_000_000_000m) throw new InvalidDataException("Unordered tax bands.");
            prior = edge;
        }
    }

    internal decimal Compute(decimal amount)
    {
        decimal result = 0, floor = 0;
        for (int i = 0; i < Rates.Length && floor < amount; i++)
        {
            decimal top = i < Edges.Length ? Math.Min(Edges[i], amount) : amount;
            result += (top - floor) * Rates[i] / 100;
            floor = top;
        }
        return result;
    }
}

internal sealed record FilingBands(RateBands Default, RateBands? Joint = null, RateBands? Head = null,
    RateBands? Separate = null)
{
    internal RateBands For(string status) => status switch
    {
        "joint" or "surviving spouse" => Joint ?? Default,
        "head of household" => Head ?? Default,
        "separate" => Separate ?? Default,
        "single" => Default,
        _ => throw new ArgumentException("Unsupported filing status.")
    };
}

internal sealed record FederalStatus(decimal Standard, ImmutableArray<decimal> Edges);
internal sealed record PayrollRules(decimal WageCap, decimal EarningsFactor, decimal Minimum, decimal Social,
    decimal Medicare, decimal Additional, decimal RegularWithholding, decimal Threshold, decimal JointThreshold,
    decimal InvestmentRate);
internal sealed record FamilyRules(decimal Child, decimal Other, decimal Refundable, decimal EarnedFloor,
    decimal EarnedRate, decimal Threshold, decimal JointThreshold, decimal Step, decimal Reduction);
internal sealed record DeductionRules(decimal Extra, decimal ExtraMarried, decimal CashGifts, decimal Tips,
    decimal Overtime, decimal Vehicle, decimal Senior, decimal WorkThreshold, decimal VehicleThreshold,
    decimal SeniorThreshold, decimal Step, decimal WorkReduction, decimal VehicleReduction, decimal SeniorRate);
internal sealed record StateFees(decimal AnnualTax, ImmutableArray<decimal> Floors, ImmutableArray<decimal> Fees,
    decimal HealthThreshold, decimal HealthRate, string TableSha256, ImmutableArray<ImmutableArray<decimal>> FixedTax);
internal sealed record ResidentialRules(int RecoveryMonths);
internal sealed record PassiveRules(decimal Ceiling, decimal Maximum, decimal Rate);
internal sealed record QbiRules(decimal Threshold, decimal JointThreshold, decimal Rate);
internal sealed record EarnedCreditRules(string TableSha256, ImmutableArray<int> Single, ImmutableArray<int> Joint);
internal sealed record CaliforniaDefaults(decimal Single, decimal Household, decimal Personal, decimal Dependent,
    decimal SingleLimit, decimal JointLimit, decimal HeadLimit);
internal sealed record AnnualData(int Schema, int Year, int Revision, string Stage, string[] Sources,
    ImmutableArray<decimal> Rates, Dictionary<string, FederalStatus> Federal, PayrollRules Payroll,
    FamilyRules? Family, DeductionRules? Deductions, StateFees? California,
    Dictionary<string, FilingBands> Resident, Dictionary<string, FilingBands> Corporate, string? FederalTableSha256 = null, CaliforniaDefaults? ResidentDefaults = null, EarnedCreditRules? EarnedCredit = null, QbiRules? Qbi = null, PassiveRules? Passive = null, ResidentialRules? Residential = null, ItemizationRules? Itemization = null, InterestRules? Bank = null);

internal sealed class TaxEdition
{
    private static readonly JsonSerializerOptions Strict = new()
    {
        AllowDuplicateProperties = false, RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };
    private static readonly FrozenDictionary<int, Lazy<TaxEdition>> Editions =
        typeof(TaxEdition).Assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith("TaxEdition.", StringComparison.Ordinal) && n.EndsWith(".json", StringComparison.Ordinal))
            .ToFrozenDictionary(n => int.Parse(n.Split('.')[1], System.Globalization.CultureInfo.InvariantCulture),
                n => new Lazy<TaxEdition>(() =>
                {
                    using Stream stream = typeof(TaxEdition).Assembly.GetManifestResourceStream(n)!;
                    return Read(stream, int.Parse(n.Split('.')[1], System.Globalization.CultureInfo.InvariantCulture));
                }));

    internal static TaxEdition For(int year) => Editions.TryGetValue(year, out var edition)
        ? edition.Value : throw new ArgumentOutOfRangeException(nameof(year), "No reviewed tax edition.");
    internal static IEnumerable<int> Years => Editions.Keys.Order();
    internal int Year { get; }
    internal int Revision { get; }
    internal string Fingerprint { get; }
    internal PayrollRules Payroll { get; }
    internal FamilyRules Family => family ?? throw new InvalidOperationException("Unsupported family credit program.");
    internal DeductionRules Deductions => deductions ?? throw new InvalidOperationException("Unsupported deductions program.");
    private readonly InterestRules? bank;
    internal InterestRules Bank => bank ?? throw new InvalidOperationException("Unsupported interest edition.");
    private readonly ItemizationRules? itemization;
    internal ItemizationRules Itemization => itemization ?? throw new InvalidOperationException("Unsupported Schedule A edition.");
    internal int ResidentialMonths { get; }
    private readonly PassiveRules? passive;
    internal PassiveRules Passive => passive ?? throw new InvalidOperationException("No passive loss rules for this year.");
    private readonly QbiRules? qbi;
    internal bool SupportsSimplifiedQbi => qbi != null;
    internal QbiRules Qbi => qbi ?? throw new InvalidOperationException("No simplified QBI rules for this year.");
    private readonly EarnedCreditRules? earnedCredit;
    internal EarnedCreditRules EarnedCredit => earnedCredit ?? throw new InvalidOperationException("No EIC table.");
    private readonly CaliforniaDefaults? residentDefaults;
    internal CaliforniaDefaults ResidentDefaults => residentDefaults ?? throw new InvalidOperationException("No standard resident profile.");
    internal string? FederalTableSha256 { get; }
    internal StateFees California => california ?? throw new InvalidOperationException("Unsupported state computation.");
    private readonly FamilyRules? family;
    private readonly DeductionRules? deductions;
    private readonly StateFees? california;
    private readonly FrozenDictionary<string, FederalStatus> federal;
    internal ImmutableArray<decimal> Rates { get; }
    internal FrozenDictionary<string, FilingBands> Resident { get; }
    internal FrozenDictionary<string, FilingBands> Corporate { get; }
    internal (decimal Standard, decimal[] Edges) Ordinary(string status)
    {
        if (!federal.TryGetValue(status == "surviving spouse" ? "joint" : status, out var row))
            throw new ArgumentOutOfRangeException(nameof(status));
        return (row.Standard, row.Edges.ToArray());
    }

    private TaxEdition(AnnualData data, string fingerprint)
    {
        Fingerprint = fingerprint;
        Year = data.Year;
        Revision = data.Revision;
        Payroll = data.Payroll;
        family = data.Family;
        deductions = data.Deductions;
        california = data.California;
        FederalTableSha256 = data.FederalTableSha256;
        residentDefaults = data.ResidentDefaults;
        earnedCredit = data.EarnedCredit;
        bank = data.Bank;
        itemization = data.Itemization;
        ResidentialMonths = data.Residential?.RecoveryMonths ?? 330;
        passive = data.Passive;
        qbi = data.Qbi;
        Rates = data.Rates;
        federal = data.Federal.ToFrozenDictionary();
        Resident = data.Resident.ToFrozenDictionary();
        Corporate = data.Corporate.ToFrozenDictionary();
    }

    internal static TaxEdition Read(Stream stream, int year)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
        string json = reader.ReadToEnd().ReplaceLineEndings("\n");
        var data = JsonSerializer.Deserialize<AnnualData>(json, Strict) ?? throw new InvalidDataException();
        if (data.Schema != 1 || data.Year != year || data.Revision < 1 || data.Stage != "review" ||
            data.Sources.Length == 0 || data.Sources.Any(s => !Uri.TryCreate(s, UriKind.Absolute, out var uri) ||
                uri.Scheme != "https" || !uri.Host.EndsWith(".gov", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Unknown, unreviewed or mismatched edition.");
        if (!new HashSet<string>(["single","joint","separate","head of household"]).SetEquals(data.Federal.Keys))
            throw new InvalidDataException("Missing federal filing status.");
        foreach (var federal in data.Federal.Values)
        {
            if (federal == null || federal.Standard <= 0) throw new InvalidDataException("Invalid deduction.");
            new RateBands(federal.Edges, data.Rates).Validate();
        }
        foreach (var (code, bands) in data.Resident.Concat(data.Corporate))
        {
            if (code.Length != 2 || !code.All(char.IsAsciiLetterUpper) || bands?.Default == null)
                throw new InvalidDataException("Invalid jurisdiction.");
            bands.Default.Validate();
            bands.Joint?.Validate();
            bands.Head?.Validate();
            bands.Separate?.Validate();
        }
        static void RequirePositive(params decimal[] n)
        {
            if (n.Any(x => x <= 0 || x > 1_000_000_000)) throw new InvalidDataException("Invalid program limit.");
        }
        static void Fractions(params decimal[] n)
        {
            if (n.Any(x => x <= 0 || x > 1)) throw new InvalidDataException("Invalid fractional rate.");
        }
        var p = data.Payroll;
        RequirePositive(p.WageCap, p.Minimum, p.Threshold, p.JointThreshold);
        Fractions(p.EarningsFactor, p.Social, p.Medicare, p.Additional, p.RegularWithholding, p.InvestmentRate);
        if (year == 2025 && data.Bank == null || data.Bank is { Valid: false })
            throw new InvalidDataException("Missing or invalid bank interest rules.");
        if (year == 2025 && data.Itemization == null || data.Itemization is { Valid: false })
            throw new InvalidDataException("Missing or invalid Schedule A rules.");
        if ((year == 2025) != (data.Residential != null) ||
            data.Residential is { RecoveryMonths: < 12 or > 600 })
            throw new InvalidDataException("Invalid residential recovery period.");
        if ((year == 2025) != (data.Passive != null))
            throw new InvalidDataException("Unexpected passive loss edition.");
        if (data.Passive is { } pal)
        {
            RequirePositive(pal.Ceiling, pal.Maximum, pal.Rate);
            Fractions(pal.Rate);
            if (pal.Ceiling * pal.Rate <= pal.Maximum) throw new InvalidDataException("Invalid special allowance.");
        }
        if (year == 2025 && data.Qbi == null || year != 2025 && data.Qbi != null)
            throw new InvalidDataException("Unexpected QBI edition.");
        if (data.Qbi is { } q)
        {
            RequirePositive(q.Threshold, q.JointThreshold, q.Rate);
            Fractions(q.Rate);
            if (q.JointThreshold < q.Threshold) throw new InvalidDataException("Invalid QBI thresholds.");
        }
        if (year == 2025 && (data.EarnedCredit is not { } e || e.TableSha256.Length != 64 ||
            !e.TableSha256.All(char.IsAsciiHexDigit) || e.Single.Length != 4 || e.Joint.Length != 4 ||
            e.Single.Concat(e.Joint).Any(n => n <= 0 || n > 68700)))
            throw new InvalidDataException("Invalid EIC edition.");
        if (data.ResidentDefaults is { } resident)
            RequirePositive(resident.Single, resident.Household, resident.Personal, resident.Dependent,
                resident.SingleLimit, resident.JointLimit, resident.HeadLimit);
        if (year == 2025 && (data.ResidentDefaults == null || data.Family == null || data.Deductions == null || data.California == null ||
            data.Deductions.CashGifts != 0 || data.FederalTableSha256 is not { Length: 64 } pin || !pin.All(char.IsAsciiHexDigit)))
            throw new InvalidDataException("Missing 2025 programs.");
        if (year == 2026 && (data.Family == null || data.Deductions == null || data.California == null ||
            data.Resident.Count != 38 || data.Corporate.Count != 43))
            throw new InvalidDataException("Missing 2026 programs.");
        if (data.Family is { } f)
        {
            RequirePositive(f.Child, f.Other, f.Refundable, f.EarnedFloor, f.Threshold, f.JointThreshold, f.Step, f.Reduction);
            Fractions(f.EarnedRate);
            if (f.Refundable > f.Child) throw new InvalidDataException("Refund cap exceeds credit.");
        }
        if (data.Deductions is { } d)
        {
            if (year != 2025) RequirePositive(d.CashGifts);
            RequirePositive(d.Extra, d.ExtraMarried, d.Tips, d.Overtime, d.Vehicle, d.Senior, d.WorkThreshold,
                d.VehicleThreshold, d.SeniorThreshold, d.Step, d.WorkReduction, d.VehicleReduction);
            Fractions(d.SeniorRate);
        }
        if (data.California is { } c)
        {
            if (!data.Resident.TryGetValue("CA", out var ca) || c.FixedTax.Length != 3 ||
                c.TableSha256.Length != 64 || !c.TableSha256.All(char.IsAsciiHexDigit))
                throw new InvalidDataException("Invalid California table metadata.");
            int column = 0;
            foreach (var status in new[] { "single", "joint", "head of household" })
            {
                var fixedTax = c.FixedTax[column++];
                if (fixedTax.Length != ca.For(status).Rates.Length || fixedTax[0] != 0 ||
                    !fixedTax.SequenceEqual(fixedTax.Order())) throw new InvalidDataException("Invalid California schedule.");
            }
            RequirePositive(c.AnnualTax, c.HealthThreshold);
            Fractions(c.HealthRate);
            if (c.Floors.Length == 0 || c.Floors.Length != c.Fees.Length ||
                !c.Floors.SequenceEqual(c.Floors.Distinct().Order()) || c.Fees.Any(x => x < 0) || c.Floors[0] <= 0)
                throw new InvalidDataException("Invalid fee schedule.");
        }
        return new(data, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json))));
    }
}
