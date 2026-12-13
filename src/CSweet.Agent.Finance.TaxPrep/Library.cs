using System.Security.Cryptography;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CSweet.Agent.SDK;
using HtmlAgilityPack;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace CSweet.Agent.Finance.TaxPrep;

internal static class Library
{
    internal static readonly Dictionary<string, string> Authorities = Load();
    private static Dictionary<string, string> Load()
    {
        using var stream = typeof(Library).Assembly.GetManifestResourceStream("CSweet.Agent.Finance.TaxPrep.Authorities.json")!;
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
    }
    internal static readonly Dictionary<string, string> Rates = new()
    {
        ["CA"] = "https://www.ftb.ca.gov/forms/2025/2025-540-tax-rate-schedules.pdf",
        ["IL"] = "https://tax.illinois.gov/forms/incometax/currentyear/individual/il-1040-instr/what-is-new.html",
        ["PA"] = "https://www.pa.gov/content/dam/copapwp-pagov/en/revenue/documents/formsandpublications/formsforindividuals/pit/documents/2025/2025_pa-40in.pdf",
        ["CO"] = "https://tax.colorado.gov/sites/default/files/documents/Book104_2025.pdf",
        ["LA"] = "https://revenue.louisiana.gov/tax-education-and-faqs/faqs/income-tax-reform/what-are-the-individual-income-tax-rates-and-brackets/",
        ["NC"] = "https://www.ncdor.gov/2025-d-401-individual-income-tax-instructions/download",
        ["IN"] = "https://www.in.gov/dor/files/2025-DOR-Corporate-Tax-Administrative-Highlights.pdf",
        ["KY"] = "https://revenue.ky.gov/Forms/740%20%282025%29.pdf",
        ["IA"] = "https://revenue.iowa.gov/press-release/2024-10-16/idr-announces-2025-individual-income-tax-brackets-and-interest-rates",
        ["AZ"] = "https://azdor.gov/sites/default/files/document/FORMS_INDIVIDUAL_2025_140i.pdf",
        ["MI"] = "https://www.michigan.gov/taxes/iit/tax-guidance/tax-year-info/tax-year-2025-guidance",
        ["GA"] = "https://dor.georgia.gov/document/document/2025-it-511-individual-income-tax-booklet/download",
        ["UT"] = "https://tax.utah.gov/forms-pubs-revisions/",
        ["MS"] = "https://www.dor.ms.gov/general-information"
    };
    internal static readonly Dictionary<string, (decimal Rate, string Url)> Corporate = new()
    {
        ["IL"] = (.07m, "https://tax.illinois.gov/research/taxrates/income.html"),
        ["LA"] = (.055m, "https://revenue.louisiana.gov/tax-education-and-faqs/faqs/income-tax-reform/what-is-the-corporation-income-tax-rate/"),
        ["CA"] = (.0884m, "https://www.ftb.ca.gov/forms/2025/2025-100-booklet.html"),
        ["NC"] = (.0225m, "https://www.ncdor.gov/taxes-forms/corporate-income-franchise-tax/corporate-income-and-franchise-tax-rates"),
        ["GA"] = (.0519m, "https://dor.georgia.gov/document/document/2025-it611-corporate-income-tax-instruction-booklet/download"),
        ["MI"] = (.06m, "https://www.michigan.gov/en/taxes/business-taxes/cit"),
        ["PA"] = (.0799m, "https://www.pa.gov/agencies/revenue/resources/tax-rates/corporation-tax-rates")
    };

    private sealed record Download(int StatusCode, string FinalUrl, string ContentType, byte[] Body, bool Truncated);
    private sealed record Source(string Url, string Digest, DateTimeOffset Fetched, bool Partial, byte[] Content, bool Instructions = false)
    {
        internal string ReadText()
        {
            using var stream = new BrotliStream(new MemoryStream(Content), CompressionMode.Decompress);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
    }
    private sealed record Index(string[] Keys);
    private const string Inventory = "tax.library.index";
    private static string Kind(ReturnFile file) => file.Form switch { "1040" => "1040gi", "" => "business", _ => file.Form };
    private static readonly Dictionary<string, (string Number, string Topic)> Subjects = new()
    {
        ["tables"] = ("1040", "tax table"),
        ["territories"] = ("570", "bona fide"),
        ["schedule1a"] = ("f1040s1a", "Additional Deductions"),
        ["tips"] = ("f1040s1a", "qualified tips"),
        ["overtime"] = ("f1040s1a", "qualified overtime"),
        ["senior"] = ("f1040s1a", "enhanced deduction"),
        ["carinterest"] = ("f1040s1a", "loan interest"),
        ["vehicle"] = ("463", "standard mileage rate"),
        ["office"] = ("587", "simplified method"),
        ["assets"] = ("946", "section 179"),
        ["rental"] = ("527", "rental income"),
        ["trade"] = ("334", "business expenses"),
        ["education"] = ("970", "American opportunity"),
        ["children"] = ("501", "qualifying child"),
        ["8812"] = ("f1040s8", "qualifying children"),
        ["schedulee"] = ("f1040se", "rents received"),
        ["schedulese"] = ("f1040sse", "self-employment"),
        ["partner"] = ("f1065sk1", "guaranteed payments"),
        ["partnership"] = ("f1065", "ordinary business income"),
        ["dependent"] = ("501", "dependent"),
        ["retirement"] = ("590a", "deduction"),
        ["health"] = ("969", "eligible individual"),
        ["charity"] = ("526", "contributions"),
        ["payroll"] = ("15", "withholding"),
        ["investments"] = ("550", "capital gains")
    };
    internal static string? Subject(string question)
    {
        foreach (var subject in Subjects.Keys)
            if (Regex.IsMatch(question, @"\b" + subject + @"\b")) return subject;
        if (Regex.IsMatch(question, @"\b(mileage|car|truck)\b")) return "vehicle";
        if (Regex.IsMatch(question, @"\b(tuition|college)\b")) return "education";
        if (Regex.IsMatch(question, @"\b(child|dependents)\b")) return "children";
        if (Regex.IsMatch(question, @"\b(hsa|medical savings)\b")) return "health";
        if (Regex.IsMatch(question, @"\b(depreciation|179)\b")) return "assets";
        return null;
    }
    private static string Id(string jurisdiction, int year, ReturnFile file) => $"{year}.{jurisdiction}.{Kind(file)}";
    private static string Key(string id) => "tax.library." + id;

    internal static async Task<(string Detail, bool Complete)> CheckEditionAsync(
        AgentRuntimeContext c, ReturnFile file, string area, DateTimeOffset now, CancellationToken ct)
    {
        var id = Id(area, file.Year, file);
        var stored = await c.Platform.ReadOperatingStateAsync<Source>(Key(id), ct);
        if (stored == null || !Allowed(stored.Payload.Url, area))
            return ($"Missing {id} instructions. Use “fetch {area}” and verify [official forms]({Authorities[area]}).", false);
        var s = stored.Payload;
        string? issue = !s.Instructions ? "Annual instructions unverified" :
            s.Partial ? "Only an excerpt is cached" :
            s.Fetched > now || now - s.Fetched > TimeSpan.FromDays(30) ? "Edition needs refreshing" : null;
        return (Cite(id, s) + (issue == null ? "" : $" · {issue}. Use “refresh {area}” and check the full publication."), issue == null);
    }
    private static readonly string Scope = "Federal planning tables for 2025 and 2026. 2026 ordinary rate or alternative-tax checks for 50 states and DC. 2026 territory comparisons for AS, GU, MP, PR and VI. Local checks for NYC, Philadelphia earnings, Maryland counties and Indiana withholding. Other local rates need review. 2025 resident checks · " + string.Join(", ", Rates.Keys) + " (CA above 100,000 and MS single only) · general C corporations " + string.Join(", ", Corporate.Keys) + ". Verify final editions and liability on official forms before filing. Downloads add evidence only.";

    internal static async Task<string> CoverageAsync(AgentRuntimeContext c, CancellationToken ct)
    {
        var index = await c.Platform.ReadOperatingStateAsync<Index>(Inventory, ct);
        return Scope + "\nCached editions (year, authority, filing track) · " + string.Join(", ", (index?.Payload.Keys ?? []).DefaultIfEmpty("none"));
    }

    internal static async Task<string> ReferencesAsync(AgentRuntimeContext c, ReturnFile file, CancellationToken ct)
    {
        var lines = new List<string> { "\n### Sources and limits", Scope };
        if (file.Year is 2025 or 2026)
        {
            if (!file.Business)
            {
                if (file.Year == 2025) lines.Add("[IRS Rev. Proc. 2024-40, §3.01](https://www.irs.gov/irb/2024-45_IRB)");
                lines.Add("[IRS Rev. Proc. 2025-32, standard deduction changes and 2026 rates](https://www.irs.gov/irb/2025-45_IRB)");
                lines.Add(file.Year == 2025 ? "[2025 Schedule SE](https://www.irs.gov/pub/irs-prior/f1040sse--2025.pdf)" :
                    "[Social Security wage base by year](https://www.ssa.gov/oact/cola/cbb.html) · verify the 2026 Schedule SE before filing.");
            }
            if (file.Form == "1120") lines.Add("[IRC §11, corporate rate](https://uscode.house.gov/view.xhtml?req=granuleid:USC-prelim-title26-section11&num=0&edition=prelim)");
        }
        var index = await c.Platform.ReadOperatingStateAsync<Index>(Inventory, ct);
        var topics = file.Flags.Select(t => !file.Business && t == "vehicle" ? "carinterest" : t).Where(Subjects.ContainsKey);
        if (!file.Business && file.Year is 2025 or 2026) topics = topics.Append("tables");
        if (file.States.Keys.Any(ReturnFile.Territory)) topics = topics.Append("territories");
        topics = topics.Concat(file.Activities.Keys.Select(k => k.Split(' ')[0]));
        if (file.Year == 2026)
        {
            if (file.Family != null || file.Flags.Contains("children")) topics = topics.Append("8812");
            if (file.Activities.Keys.Any(k => k.StartsWith("rental ")) || file.Interests.Count > 0) topics = topics.Append("schedulee");
            if (file.Form == "1065" || file.Interests.Values.Any(x => x.Form == "1065")) topics = topics.Append("partner").Append("partnership");
            if (file.Interests.Count > 0 || file.Amounts.GetValueOrDefault("profit") > 0) topics = topics.Append("schedulese");
        }
        foreach (var subject in topics.DistinctBy(s => Subjects[s].Number))
        {
            var number = Subjects[subject].Number;
            var id = SubjectId(file.Year, number);
            var label = FormTitles.TryGetValue(number, out var form) ? form.Label : "IRS Publication " + number;
            if (index?.Payload.Keys.Contains(id) == true && await c.Platform.ReadOperatingStateAsync<Source>(Key(id), ct) is { } s)
                lines.Add(Cite(id, s.Payload));
            else lines.Add($"Use “research {subject}” · {label} for {file.Year}.");
        }
        foreach (var area in file.States.Keys.Prepend("US"))
        {
            var id = Id(area, file.Year, file);
            if (index?.Payload.Keys.Contains(id) == true && await c.Platform.ReadOperatingStateAsync<Source>(Key(id), ct) is { } item)
                lines.Add(Cite(id, item.Payload));
            else lines.Add($"[{area} forms]({Authorities[area]}) · No local {file.Year} instructions for this track. Use “fetch {area}”.");
        }
        return string.Join("\n", lines);
    }

    private static readonly Dictionary<string, (string Label, string Pattern)> FormTitles = new()
    {
        ["f1040s1a"] = ("Schedule 1-A", @"\bschedule\s+1[-‑ ]?a\b.*\badditional\s+deductions\b"),
        ["f1040s8"] = ("Schedule 8812", @"\bschedule\s+8812\b.*qualifying children"),
        ["f1040se"] = ("Schedule E", @"\bschedule\s+e\b.*supplemental income"),
        ["f1040sse"] = ("Schedule SE", @"\bschedule\s+se\b.*self.employment tax"),
        ["f1065sk1"] = ("Schedule K-1 (Form 1065)", @"\bschedule\s+k[-‑ ]?1\b.*form\s+1065\b.*share of income"),
        ["f1065"] = ("Form 1065", @"\bform\s+1065\b.*return of partnership income")
    };

    private static string SubjectId(int year, string number) =>
        $"{year}.US." + (FormTitles.ContainsKey(number) ? number : "p" + number);

    private static string Cite(string id, Source source) =>
        $"[{id}]({source.Url}) · retrieved {source.Fetched:u} · SHA-256 {source.Digest[..16]} · {(source.Partial ? "excerpt" : "text")}";

    internal static bool Allowed(string url, string area)
    {
        if (url.Length > 600 || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
            !uri.IsDefaultPort || uri.UserInfo != "" || Regex.IsMatch(url, @"[\s()\[\]<>]") ||
            Regex.IsMatch(Uri.UnescapeDataString(uri.AbsolutePath), @"irs-dft|--dft|(?:^|[^a-z])draft(?:[^a-z]|$)", RegexOptions.IgnoreCase)) return false;
        if (uri.Host == new Uri(Authorities[area]).Host) return true;
        // A state can publish a booklet on another government host. Permit
        // only the government's exact registered URL for this jurisdiction.
        return uri.Host.EndsWith(".gov", StringComparison.Ordinal) &&
            ReturnFile.Sources2026.TryGetValue(area, out var source) &&
            (url == source.Individual || url == source.Corporate);
    }

    private static async Task<Source?> ReadAsync(AgentRuntimeContext c, string url, string area, int year, ReturnFile file, string? publication, DateTimeOffset now, CancellationToken ct)
    {
        if (!Allowed(url, area)) return null;
        var result = await c.Platform.InvokeAsync<object, Download>(WebCapabilities.Fetch, new { url, method = "GET" }, ct);
        if (result.StatusCode != 200 || result.Truncated || !Allowed(result.FinalUrl, area) ||
            result.Body.Length is < 64 or > 4194304) return null;
        string text;
        string title;
        if (result.Body.AsSpan().StartsWith("%PDF-"u8))
        {
            using var pdf = PdfDocument.Open(result.Body);
            if (pdf.NumberOfPages > 450) return null;
            var pages = new StringBuilder();
            foreach (var page in pdf.GetPages())
            {
                ct.ThrowIfCancellationRequested();
                pages.AppendLine(ContentOrderTextExtractor.GetText(page));
                if (pages.Length > 350000) break;
            }
            text = pages.ToString();
            title = text[..Math.Min(publication == null ? 350 : 3200, text.Length)];
        }
        else if (result.ContentType.StartsWith("text/html", StringComparison.OrdinalIgnoreCase))
        {
            var html = new HtmlDocument();
            html.LoadHtml(Encoding.UTF8.GetString(result.Body));
            title = html.DocumentNode.SelectSingleNode("//title")?.InnerText + " " + html.DocumentNode.SelectSingleNode("//h1")?.InnerText;
            foreach (var node in html.DocumentNode.SelectNodes("//script|//style|//nav|//footer|//header")?.ToArray() ?? []) node.Remove();
            text = HtmlEntity.DeEntitize((html.DocumentNode.SelectSingleNode("//main") ?? html.DocumentNode).InnerText);
        }
        else return null;
        text = Regex.Replace(text, @"\s+", " ").Trim();
        // Copyright footers, filing dates and search snippets are not evidence of an edition.
        if (text.Length < 90 || !Regex.IsMatch(title, $@"(?<!\d){year}(?!\d)") ||
            Regex.IsMatch(title, @"\b(draft|proposed|prior years|archive|preliminary)\b", RegexOptions.IgnoreCase) ||
            Regex.IsMatch(text[..Math.Min(2000, text.Length)], @"\b(do not file|draft as of|use only draft|draft for review)\b", RegexOptions.IgnoreCase) ||
            !Regex.IsMatch(title, @"tax|instructions|form |schedule |return|publication|1040|1065|1120", RegexOptions.IgnoreCase)) return null;
        // Reject mixed-year headings and conflicting archived URLs. A filing deadline in
        // an older booklet must not make it eligible for the following tax year.
        if (Regex.Match(result.FinalUrl, @"--(20\d{2})\.pdf").Groups[1] is { Success: true } archived &&
            archived.Value != year.ToString()) return null;
        if (area != "US" && Regex.Match(new Uri(result.FinalUrl).AbsolutePath,
                @"/(?:forms/)?(20\d{2})(?:-(?:individual|personal|corporate|business|540|income)-|/[^/]+(?:\.pdf|\.htm[l]?)$)",
                RegexOptions.IgnoreCase).Groups[1] is { Success: true } pathYear &&
            pathYear.Value != year.ToString()) return null;
        if (publication == null && Regex.Match(title, @"\b20\d{2}\b") is { Success: true } firstYear &&
            firstYear.Value != year.ToString()) return null;
        if (publication != null && FormTitles.TryGetValue(publication, out var sheet))
        {
            if (!Regex.IsMatch(Regex.Replace(title, @"\s+", " "), sheet.Pattern, RegexOptions.IgnoreCase) ||
                Regex.Match(title, @"\b20\d{2}\b").Value != year.ToString()) return null;
        }
        else if (publication != null)
        {
            var number = publication.Replace("a", "-?a");
            if (!Regex.IsMatch(title, @"\bPublication\s*" + number + @"\b", RegexOptions.IgnoreCase) ||
                !Regex.IsMatch(title, $@"\b{year}\s+(returns|tax year)|Publication\s*{number}\s*\({year}\)", RegexOptions.IgnoreCase))
                return null;
        }
        else if (area == "US")
        {
            var match = file.Form switch
            {
                "1120" => @"\b1120(?![-‑–][a-z]| S\b)\b",
                "1120s" => @"\b1120[- ]?S\b",
                "1065" => @"\b1065\b",
                "1040sc" => @"\bschedule C\b",
                _ => @"\b1040(?![-‑–][a-z]| (?:NR|SS|ES|X|PR)\b)\b"
            };
            // IRS HTML editions can have a title like "1040 (2025)" and
            // put the instruction identifier only in the canonical path.
            bool canonical = new Uri(result.FinalUrl).AbsolutePath == "/instructions/i" + Kind(file);
            if (!Regex.IsMatch(title, match, RegexOptions.IgnoreCase) ||
                !canonical && !Regex.IsMatch(title, @"\binstructions\b", RegexOptions.IgnoreCase)) return null;
        }
        else if (file.Business
            ? !Regex.IsMatch(title, @"corporat|business|franchise|partnership|pass.through|entity", RegexOptions.IgnoreCase)
            : Regex.IsMatch(title, @"corporat|franchise|partnership|pass.through", RegexOptions.IgnoreCase)) return null;
        // A research source can be useful without qualifying as annual instructions.
        // Leave older cache entries unverified until the next successful refresh.
        bool Has(string pattern) => Regex.IsMatch(title, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        bool instructions = publication == null &&
            !Has(@"\b(estimated|quarterly|vouchers?|withholding|extensions?|amended|updates?|supplement|nonresident|part.year)\b") &&
            (area == "US" || Has(@"\b(instructions?|booklet)\b") && (file.Form switch
            {
                "1040" => Has(@"\b(individual|personal|resident|540|IT-?201)\b") && !Has(@"\b1040\b"),
                "1120" => Has(@"corporat") && !Has(@"\bS[ -]corp|pass.through|partnership|1120-?S\b"),
                "1120s" => Has(@"\bS[ -]corp|1120-?S\b"),
                "1065" => Has(@"partnership|1065"),
                "1040sc" => Has(@"sole propriet|schedule C\b"),
                _ => false
            }));
        // The platform limits a serialized checkpoint to 128,000 characters, including base64 overhead.
        int length = Math.Min(340000, text.Length);
        while (length >= 100)
        {
            using var buffer = new MemoryStream();
            using (var stream = new BrotliStream(buffer, CompressionLevel.Optimal, true))
                stream.Write(Encoding.UTF8.GetBytes(text[..length]));
            if (buffer.Length < 85000)
                return new(result.FinalUrl, Convert.ToHexString(SHA256.HashData(result.Body)), now, length < text.Length, buffer.ToArray(), instructions);
            length = length * 3 / 4;
        }
        return null;
    }

    private static IEnumerable<string> Candidates(string area, int year, ReturnFile file, string? publication)
    {
        if (publication != null && FormTitles.ContainsKey(publication))
        {
            yield return $"https://www.irs.gov/pub/irs-prior/{publication}--{year}.pdf";
            yield return $"https://www.irs.gov/pub/irs-pdf/{publication}.pdf";
            yield break;
        }
        if (publication != null)
        {
            yield return $"https://www.irs.gov/pub/irs-prior/p{publication}--{year}.pdf";
            yield return $"https://www.irs.gov/publications/p{publication}";
            yield return $"https://www.irs.gov/pub/irs-pdf/p{publication}.pdf";
            yield break;
        }
        if (area == "US" && file.Form != "")
        {
            var name = "i" + Kind(file);
            yield return $"https://www.irs.gov/pub/irs-prior/{name}--{year}.pdf";
            yield return $"https://www.irs.gov/instructions/{name}";
            yield return $"https://www.irs.gov/pub/irs-pdf/{name}.pdf";
        }
        if (file.Form == "1120" && year == 2025 && Corporate.TryGetValue(area, out var corporation))
            yield return corporation.Url;
        if (!file.Business)
        {
            if (area == "CA") yield return $"https://www.ftb.ca.gov/forms/{year}/{year}-540-booklet.html";
            if (area == "NY") yield return $"https://www.tax.ny.gov/forms/html-instructions/{year}/it/it201i-{year}.htm";
            if (year == 2025 && Rates.TryGetValue(area, out var rate)) yield return rate;
        }
        if (year == 2026 && area != "US" && file.Form is "1040" or "1120")
        {
            var direct = ReturnFile.RegionalSource(area, file.Business);
            if (Allowed(direct, area) && direct.Contains("2026")) yield return direct;
        }
    }

    private static async Task<Source?> DiscoverAsync(AgentRuntimeContext c, string area, int year, ReturnFile file, string? publication, DateTimeOffset now, CancellationToken ct)
    {
        async Task<Source?> Try(string url)
        {
            try { return await ReadAsync(c, url, area, year, file, publication, now, ct); }
            catch (Exception e) when (!ct.IsCancellationRequested && e is not OutOfMemoryException) { return null; }
        }
        Source? background = null;
        var attempted = new HashSet<string>(StringComparer.Ordinal);
        foreach (var url in Candidates(area, year, file, publication))
        {
            if (!attempted.Add(url) || await Try(url) is not { } known) continue;
            if (publication != null || known.Instructions && !known.Partial) return known;
            if (background == null || known.Instructions) background = known;
        }
        var site = new Uri(Authorities[area]).Host;
        string track = file.Business ? file.Entity + " business" : "individual";
        try
        {
            var topic = publication != null && FormTitles.TryGetValue(publication, out var sheet) ? "IRS " + sheet.Label :
                publication != null ? $"IRS publication {publication}" : $"{track} income tax instructions " + (area == "US" ? file.Form : "");
            var result = await c.Platform.Research.SearchAsync(new($"site:{site} {year} {topic}", 6), ct);
            foreach (var url in result.Results.Select(x => x.Url).Where(x => Allowed(x, area) && attempted.Add(x)).Take(2))
            {
                if (await Try(url) is not { } found) continue;
                if (publication != null || found.Instructions && !found.Partial) return found;
                if (background == null || found.Instructions) background = found;
            }
        }
        catch (PlatformCapabilityException) { }
        return background;
    }

    internal static async Task<string> PrepareAsync(AgentRuntimeContext c, ReturnFile file, DateTimeOffset now, Guid turn, CancellationToken ct)
    {
        if (file.Form == "") return "Confirm entity before retrieving instructions.";
        // Keep the turn bounded even for a multistate return. Repeated requests progress
        // to the next missing state while preserving any prior, year-matched evidence.
        var notices = new List<string>();
        var areas = file.States.Where(p => p.Value.Scope != "exempt").Select(p => p.Key).Order(StringComparer.Ordinal).ToList();
        int next = areas.IndexOf(file.LastPublicationArea) + 1;
        foreach (var area in areas.Skip(next).Concat(areas.Take(next)).Prepend("US"))
        {
            var stored = await c.Platform.ReadOperatingStateAsync<Source>(Key(Id(area, file.Year, file)), ct);
            if (stored != null && now - stored.Payload.Fetched <= TimeSpan.FromDays(30)) continue;
            try
            {
                string result = await QueryAsync(c, file, "fetch " + area, now, turn, ct);
                if (result.StartsWith("No matching")) notices.Add(result);
            }
            catch (PlatformCapabilityException) { notices.Add($"Could not refresh {area}. Verify permissions and cached editions."); }
            if (area != "US")
            {
                file.LastPublicationArea = area;
                break;
            }
        }
        return string.Join("\n", notices);
    }

    internal static async Task<string> QueryAsync(AgentRuntimeContext c, ReturnFile file, string input, DateTimeOffset now, Guid turn, CancellationToken ct)
    {
        var words = input.TrimEnd('.', '?').Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        var action = words[0].ToLowerInvariant();
        if (action is "sources" or "library") return await ReferencesAsync(c, file, ct);
        string? publication = null;
        if (action == "research")
        {
            if (words.Length < 2 || !Subjects.TryGetValue(words[1].ToLowerInvariant(), out var match))
                return "Choose a publication topic · " + string.Join(", ", Subjects.Keys);
            publication = match.Number;
            words = ["lookup", "US", words.Length == 3 ? words[2] : match.Topic];
            action = "lookup";
        }
        if (words.Length < 2) return "Choose US or a state code.";
        var area = words[1].ToUpperInvariant();
        if (!Authorities.ContainsKey(area)) return "Use US, DC or a two-letter state or territory code.";
        if (file.Business && file.Form == "" && publication == null) return "Confirm the business entity first.";
        int year = action == "latest" ? now.Year : file.Year;
        if (action is "fetch" or "refresh" && words.Length == 3)
        {
            if (!int.TryParse(words[2], out year) || year < 2000 || year > now.Year)
                return "Use a four-digit publication year from 2000 through the current year.";
        }
        var id = publication == null ? Id(area, year, file) : SubjectId(year, publication);
        var stored = await c.Platform.ReadOperatingStateAsync<Source>(Key(id), ct);
        Source? source = stored?.Payload;
        string warning = "";
        if (source == null || action is "refresh" or "latest" || now - source.Fetched > TimeSpan.FromDays(30))
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(35));
            Source? fresh = null;
            try { fresh = await DiscoverAsync(c, area, year, file, publication, now, timeout.Token); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
            if (publication == null && source?.Instructions == true &&
                (fresh?.Instructions != true || !source.Partial && fresh.Partial))
                fresh = null;
            if (fresh == null)
            {
                warning = $"No matching {year} publication was confirmed. Check [{area} authority]({Authorities[area]}) and research grants. ";
                if (source == null) return warning + "No substitute year was used.";
                warning += "Using previously cached material. Verify currency.\n";
            }
            else
            {
                var saved = await c.Platform.WriteOperatingStateAsync(new WriteAgentOperatingStateRequest<Source>(
                    Key(id), "tax.source", 1, "Active", new Dictionary<string, string>(), [], fresh.Digest, [], Guid.Empty, fresh, stored?.Revision, $"pub:{id}:{turn:N}"), ct);
                source = saved.Payload;
            }
        }
        var index = await c.Platform.ReadOperatingStateAsync<Index>(Inventory, ct);
        if (index?.Payload.Keys.Contains(id) != true)
            await c.Platform.WriteOperatingStateAsync(new WriteAgentOperatingStateRequest<Index>(Inventory, "tax.index", 1, "Active",
                new Dictionary<string, string>(), [], id, [], Guid.Empty, new([.. index?.Payload.Keys ?? [], id]), index?.Revision, $"index:{id}:{turn:N}"), ct);
        var cite = warning + Cite(id, source);
        if (action != "lookup") return cite + "\nUse “lookup " + area + " deduction” to search the downloaded text.";
        if (words.Length != 3 || words[2].Length is 0 or > 64) return "Specify a short topic, for example “lookup US deduction”.";
        var material = source.ReadText();
        var pos = material.IndexOf(words[2], StringComparison.OrdinalIgnoreCase);
        if (pos < 0) return cite + "\nNo match in local text. Check the full publication before drawing a conclusion.";
        int start = Math.Max(0, pos - 115);
        var excerpt = Regex.Replace(material[start..Math.Min(material.Length, pos + 230)], @"[^\p{L}\p{N} $%.,'()/:;-]", " ");
        return cite + "\nPublication excerpt for review\n> …" + excerpt + "…";
    }
}
