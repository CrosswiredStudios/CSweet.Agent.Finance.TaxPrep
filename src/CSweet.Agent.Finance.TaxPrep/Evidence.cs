using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using CSweet.Agent.SDK;

namespace CSweet.Agent.Finance.TaxPrep;

public sealed partial class TaxPreparer
{
    private sealed record Balance(string Key, string Currency);
    private sealed record Entry(string Account, DateTimeOffset Posted, decimal Amount, string? Description = null, string? Reference = null);
    private sealed record Page(string Status, Guid Revision, DateTimeOffset SyncedAt, DateTimeOffset Since,
        Balance[] Accounts, Entry[] Entries, int? NextOffset);

    private const string Grant = "To use bank evidence the CEO must grant the current CFO and select me as reviewer in Approvals → Bank accounts.";
    private static Task<string> BankAsync(int year, Contacts access, Guid self, AgentRuntimeContext c, CancellationToken ct) =>
        access.ReviewerId != self || access.OfficerId == null ? Task.FromResult(Grant) :
            ReviewActivityAsync(year, null, 0, c, ct);

    private static async Task<ArtifactRevision?> ReadAsync(Guid id, Guid? revision, AgentRuntimeContext c, CancellationToken ct)
    {
        try
        {
            var doc = await c.Platform.Artifacts.GetAsync(id, ct);
            if (doc.Id != id || doc.Status == "Archived") return null;
            var wanted = doc.AcceptedRevisionId ?? doc.LatestRevisionId;
            if (revision != null && revision != wanted) return null;
            var row = doc.Revisions.SingleOrDefault(x => x.Id == wanted);
            if (row == null || row.Content.Length > 1_000_000 ||
               !Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(row.Content))).Equals(row.ContentSha256, StringComparison.OrdinalIgnoreCase))
                return null;
            return row;
        }
        catch (PlatformCapabilityException) { return null; }
    }

    private static string Review(ArtifactRevision row, int year)
    {
        // Extract only the bounded cash summaries. Never execute, echo or classify document prose.
        var lines = row.Content.Split('\n', StringSplitOptions.TrimEntries);
        var period = lines.FirstOrDefault(x => Regex.IsMatch(x, $@"^{year}-\d\d-\d\d \d\d:\d\d to \d{{4}}-\d\d-\d\d \d\d:\d\d \([A-Za-z0-9_ /+-]+\)$"));
        if (period == null) return "No matching dated bank summary. Review manually against the tax year.";
        var totals = lines.Where(x => x.Length < 180 && Regex.IsMatch(x, @"^\d+ posted · In [\d.,]+ [A-Z]{3} · Out [\d.,]+ [A-Z]{3} · \*\*Net -?[\d.,]+ [A-Z]{3}\*\*$")).Take(8);
        return period + "\n" + string.Join("\n", totals.DefaultIfEmpty("No recognizable totals. Review manually.")) +
            "\nFor reconciliation only. Never add these totals to the feed.";
    }

    private static async Task<string> EvidenceAsync(ReturnFile file, Contacts access, Guid self, AgentRuntimeContext c, CancellationToken ct)
    {
        var lines = new List<string> { "### Business evidence" };
        if (file.Alias != "") lines.Add("Organization-wide bank totals excluded. Verify each attached report belongs to this entity.");
        else try { lines.Add(await BankAsync(file.Year, access, self, c, ct)); }
        catch (PlatformCapabilityException) { lines.Add("Bank read unavailable. Totals withheld."); }
        foreach (var (id, revision) in file.Documents)
        {
            var row = await ReadAsync(id, revision, c, ct);
            lines.Add(row == null ? $"Document {id} unavailable or changed. Check access and attach again." :
                $"Document {id} · revision {row.Number} · {row.Status}\n" + Review(row, file.Year));
        }
        return string.Join("\n", lines);
    }

    private static async Task<string> CollaborateAsync(ReturnFile f, string text, Contacts access, Guid self,
        Guid turn, AgentRuntimeContext c, CancellationToken ct)
    {
        if (text == "bank") return await BankAsync(f.Year, access, self, c, ct);
        if (text == "ask cfo")
        {
            if (access.OfficerId == null || access.ReviewerId != self) return Grant;
            f.Request = turn;
            f.FromOfficer = access.OfficerId;
            f.Offered = null;
            return "Request recorded.";
        }
        if (text == "documents")
        {
            var visible = await c.Platform.Artifacts.ListAsync(false, ct);
            var docs = visible.Where(x => x.DocumentType == "Report").Take(12)
                .Select(x => $"{x.UpdatedAt:yyyy-MM-dd} · {x.Id}" + (f.Documents.ContainsKey(x.Id) ? " (attached)" : ""));
            return (f.Offered is Guid id && id != Guid.Empty ? $"CFO offered {id}. Use “request access {id}” if needed.\n" : "") +
                "Visible reports · use “attach <ID>”\n" + string.Join("\n", docs.DefaultIfEmpty("None yet."));
        }
        if (!Guid.TryParse(text.Split(' ').Last(), out var doc) || doc == Guid.Empty) return "Use the document ID from Documents.";
        if (text.StartsWith("detach ")) return f.Documents.Remove(doc) ? "Removed reference." : "No matching reference.";
        if (text.StartsWith("request access "))
        {
            var request = await c.Platform.Artifacts.RequestAccessAsync(new(doc, ["artifact.read"],
                $"Reconcile business tax records for {f.Year}.", $"tax-read:{turn:N}"), ct);
            return $"Read access request {request.Status}. After approval use “attach {doc}”.";
        }
        if (f.Documents.Count >= 8 && !f.Documents.ContainsKey(doc)) return "Detach an old document before adding another.";
        var row = await ReadAsync(doc, null, c, ct);
        if (row == null) return $"Could not verify a readable revision. Check “request access {doc}”.";
        f.Documents[doc] = row.Id;
        return $"Attached revision {row.Number} · {row.Status}. " + Review(row, f.Year);
    }

    private static Task DispatchAsync(ReturnFile f, Guid officer, Guid owner, AgentRuntimeContext c, CancellationToken ct) =>
        c.Platform.Communication.SendDirectAgentMessageAsync(officer, $"finance.evidence.v1 {f.Request:N} {owner:N} {f.Year}",
            $"tax-ask:{f.Request:N}", ct);

    private static async Task<string> ReceiveAsync(string input, Guid sender, Guid self, CommunicationHub hub, AgentRuntimeContext c, CancellationToken ct)
    {
        const string declined = "No matching authorized evidence request.";
        if (input.Split(' ') is not ["finance.evidence.ready.v1", var ticket, var who, var year, var document] ||
           !Guid.TryParseExact(ticket, "N", out var request) || !Guid.TryParseExact(who, "N", out var owner) ||
           !Guid.TryParseExact(document, "N", out var id)) return declined;
        var a = await ContactsAsync(c, ct);
        if (a.OfficerId != sender || a.ReviewerId != self || !a.ExecutiveIds.Contains(owner)) return declined;
        foreach (var chat in hub.Chats.Where(x => Pair(x, self, owner)))
        {
            var key = Key(owner, chat.Id);
            var state = await c.Platform.ReadOperatingStateAsync<FileSet>(key, ct);
            if (state == null || !state.Payload.Cases.TryGetValue($"business-{year}", out var file) ||
               file.Request != request || file.FromOfficer != sender || file.Offered != null && file.Offered != id) continue;
            if (file.Offered == null)
            {
                file.Offered = id;
                await SaveAsync(key, state.Payload, state.Revision, request, ct, c, "offer");
            }
            await c.Platform.Communication.SendMessageAsync(chat.Id, id == Guid.Empty ?
                $"CFO has no bank evidence for {year}. Please provide the annual ledger." :
                $"CFO offered a partial {year} report. In “business {year}” use “attach {id}” or “request access {id}”.",
                $"tax-offer:{request:N}", ct);
            return "The requester was notified.";
        }
        return declined;
    }
}
