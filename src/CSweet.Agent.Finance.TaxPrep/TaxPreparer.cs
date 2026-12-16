using System.Globalization;
using System.Text.RegularExpressions;
using CSweet.Agent.SDK;

namespace CSweet.Agent.Finance.TaxPrep;

public sealed partial class TaxPreparer : CSweetAgentBase
{
    public override string AgentId => "com.csweet.finance.tax-prep";
    public override string Version => "0.48.0";
    private const string Help = "For a prior return start with “personal 2025” or “business 2025”. Start with “personal 2026” or “business 2026”. Include the tax year. Use “status”, “questions”, “savings”, “draft”, “sources” or “help”. Keep SSNs, EINs, credentials, addresses and bank numbers out of chat.";
    private const string Commands = """
        Answer one question at a time or use the field names from “questions”. Repeat a field to correct it. Enter 0 only when verified.
        • “check return” checks the current case against its year-specific sources and worksheets. Use “check return PA” for one jurisdiction. Verify any official worksheet differences before relying on a draft.
        • “filing options” shows how to look for free filing for the active year and return type. “filing options PA” narrows the search. No data is sent to a filing service.
        • For 2025 or 2026 send “interview” for one question at a time. Use “questions” for the checklist. “leave interview” keeps all answers and outstanding items.
        • “1040 worksheet” prepares a local draft handoff for eligible personal 2026 W-2-only cases. Verify the originals in Finance → Tax prep.
        • “filing packet” reviews schedules, open items and filing routes. Use “form drafts” for 2025 or 2026 individual or partnership review PDFs in Finance after checking records. Never paste a full return.
        • After “records checked” request “official forms” for supported 2025 California returns. Complete remaining entries and check filing mandates. No transmission or payment.
        • For a full-year 2025 California resident ask for “resident” before choosing the standard calculation. For a residential rental use “rental cabin building” to check eligibility for the depreciation calculation.
        • For 2025 or 2026 use “family” for dependent credits or “k1” for a partner's share.
        • To review one member from your own checked 2025 California LLC, send “k1 north primary preview alpha” in the personal case. Use aliases only.
        • Use “payments” for withholding and estimates or “deductions” for itemized partnership expenses.
        • For 2025 employee tips or overtime, include the topics in “review” and use “workpay” to check payroll eligibility.
        • Use “bankinterest” for 2025 domestic interest and 1099-INT backup withholding.
        • Use “schedulea” to compare 2025 federal and California personal deductions after reviewing W-2s and income.
        • For 2025 or 2026 use “surtaxes” for Medicare and investment income, “resident” for state reconciliation and “llctax” for a regular California LLC.
        • “business 2026 north” opens a separate case for one entity using an alias. “business 2026” selects the original business case. Use “cases” to list your cases.
        • “states CA NV”, “filing single”, “wages 50000”, “paid 4300”
        • “w2” explains photo review and typing boxes from an original. Redact identifiers before uploading. Follow the confirmation instructions or use “discard w2”. “review w2s” compares confirmed totals by jurisdiction. “clear w2s” removes confirmed forms, wages and paid.
        • “bank” shows personal connection settings or the company summary. “review bank” examines selected transactions. “review bank 2” opens another page.
        • “rental cabin” or “trade design” opens a personal worksheet. Use an alias. Try “rental cabin rent 24000”, then “questions”. Use “rental cabin confirm” after review or “rental cabin remove” to remove the worksheet.
        • “entity s corp”, “receipts 95000”, “expenses 46000”
        • “state CA resident”, “state CA base 42000”, “state CA tax 850”, “state CA paid 900”
        • “guide CA”, “state CA filing joint”, “state TX activity retail”, “state TX revenue 4000000”
        • “local NY nyc base 45000”, “local MD 02 base 60000”, “local IN 01 base 60000”, “local PA philly-resident first 30000” then “local PA philly-resident second 28000”
        • “local OH school-1234 base 50000”, “local OH school-1234 rate 1.5”, “local OH school-1234 tax 750”, “local OH school-1234 paid 700”
        • US territories AS, GU, MP, PR, VI require residence and source review. Use “questions” for the separate inputs.
        • “state XX bracket <floor> <tax at floor> <percent>”, “state XX credits 0”, “state XX additional 0”
        • “use prior profile” on a new year to bring forward last year’s classification, topics and state suggestions
        • “sources”, “fetch US”, “fetch CA”, “lookup CA credit”, “refresh US”, “latest US”, “years”
        • “prepare” checks federal and one state edition before drafting. “draft” uses locally available evidence.
        • “research tables”, “research schedule1a”, “research territories”, “research vehicle”, “research education tuition” or “research office”
        • For 2026 personal deductions try “review tips overtime senior charity vehicle” then “questions”. Exclude separate Schedule 1-A amounts from “extra”.
        • Business only — “bank”, “ask CFO”, “documents”, “attach <document ID>”, “request access <document ID>”, “document”
        • “pause”, “resume”, “forget this case”. Forgetting clears active facts. Platform history and existing documents remain.
        """;
    private sealed record Contacts(Guid[] ExecutiveIds, Guid? OfficerId, Guid? ReviewerId);
    private sealed class FileSet
    {
        public string Active { get; set; } = "";
        public Dictionary<string, ReturnFile> Cases { get; set; } = [];
        public List<Guid> Processed { get; set; } = [];
    }

    private static string Key(Guid owner, Guid chat) => $"tax.v1.{owner:N}.{chat:N}";
    private static Task<Contacts> ContactsAsync(AgentRuntimeContext c, CancellationToken ct) =>
        c.Platform.InvokeAsync<object, Contacts>(PlatformCapabilities.FinanceProfileRead, new { financeContacts = true }, ct);
    private static bool Pair(CommunicationChat chat, Guid self, Guid other) =>
        chat.IsDirect && chat.IsPrivate && chat.Participants.Count == 2 && self != other &&
        chat.Participants.Any(p => p.OrganizationUserId == self) && chat.Participants.Any(p => p.OrganizationUserId == other);

    protected override Task<AgentWorkResult> ExecuteCapabilityCoreAsync(AgentCapabilityRequest request, AgentRuntimeContext c, CancellationToken ct) =>
        Task.FromResult(request.Capability == "assistant.converse.v1" ? AgentWorkResult.Success(new { message = Help }) :
            AgentWorkResult.Failure("Unsupported capability."));

    public override async Task HandleEventAsync(AgentEventEnvelope message, AgentRuntimeContext c, CancellationToken ct)
    {
        if (message.EventType != CommunicationEvents.MessageReceived)
        {
            await base.HandleEventAsync(message, c, ct);
            return;
        }
        var turn = DeserializePayload<CommunicationMessageReceivedEvent>(message.Data);
        if (turn == null || turn.TurnId == Guid.Empty || !Guid.TryParse(turn.ConversationId, out var chatId) ||
            !Guid.TryParse(c.Identity?.EmployeeId, out var self)) return;
        await using var writer = c.CreateTurnStream(turn.ConversationId, turn.TurnId, turn.Attempt, "Restricted");
        var hub = await c.Platform.Communication.ReadHubAsync(ct);
        var chat = hub.Chats.FirstOrDefault(x => x.Id == chatId);
        if (hub.CurrentOrganizationUserId != self || chat == null ||
            turn.Context?.TryGetValue(CommunicationMessageContextKeys.SenderOrganizationUserId, out var raw) != true ||
            !Guid.TryParse(raw, out var owner) || !Pair(chat, self, owner))
        {
            await writer.CommitAsync("Use a private direct chat for tax preparation.", ct);
            return;
        }
        string input = message.Data.TryGetProperty("currentMessageContent", out var current) && current.ValueKind == System.Text.Json.JsonValueKind.String
            ? current.GetString()! : turn.Message;
        input = input.Trim();
        string reply;
        try
        {
            if (input.Length > 1000 || Regex.IsMatch(input, @"\b(ssn|ein|itin|password|token|routing)\b|\b\d{3}-\d{2}-\d{4}\b|\b\d{2}-\d{7}\b|\b\d{9,}\b", RegexOptions.IgnoreCase) &&
                !Regex.IsMatch(input, @"^(?:(?:\[(?:personal|business) 20\d{2}\] )?(?:(?:attach|detach|request access) [a-f0-9-]{32,36}|review posting [a-f0-9]{32} [a-f0-9]{64})|finance\.evidence\.ready\.v1 [a-f0-9 ]+)$", RegexOptions.IgnoreCase))
                reply = "Keep identifiers and secrets offline. I only need categories and totals.";
            else if (chat.Participants.Single(x => x.OrganizationUserId == owner).EmployeeType == "Agent")
                reply = await ReceiveAsync(input, owner, self, hub, c, ct);
            else if (chat.Participants.Single(x => x.OrganizationUserId == owner).EmployeeType == "Human")
                reply = await RespondAsync(input, owner, chatId, self, turn, message.OccurredAt, c, ct);
            else reply = "I could not verify the taxpayer.";
        }
        catch (PlatformCapabilityException)
        {
            reply = "The platform could not confirm that action. Check grants and “status” before retrying.";
        }
        await writer.CommitAsync(reply, ct);
    }

    private static async Task<string> RespondAsync(string input, Guid owner, Guid chat, Guid self, CommunicationMessageReceivedEvent received,
        DateTimeOffset now, AgentRuntimeContext c, CancellationToken ct)
    {
        var turn = received.TurnId;
        // A scoped message always addresses the requested file, even when another
        // tab changed the active case. Authorization still comes from the direct chat.
        var scoped = Regex.Match(input, @"^\[(personal|business) (20[0-9]{2})(?: (?<alias>[a-z][a-z-]{0,19}))?\] (.+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (input.StartsWith('[') && !scoped.Success) return Help;
        if (scoped.Success) input = scoped.Groups[3].Value.Trim();
        string text = input.TrimEnd('.', '!', '?').ToLowerInvariant();
        text = Regex.Replace(text, @"\bw[-‑]2\b", "w2");
        if (text == "help") return Help + "\n" + Commands + "\nUse “rule years” to check installed calculations.";
        if (text == "rule years") return "Installed calculation editions · " + string.Join(", ", TaxEdition.Years.Select(year =>
            $"{year} revision {TaxEdition.For(year).Revision}")) + ". Only supported programs apply. Downloaded publications do not activate calculations or authorize filing.";
        if (text is "years" or "coverage") return await Library.CoverageAsync(c, ct);
        var key = Key(owner, chat);
        var state = await c.Platform.ReadOperatingStateAsync<FileSet>(key, ct);
        var files = state?.Payload ?? new FileSet();
        if (text == "cases")
        {
            bool business = files.Cases.Values.Any(f => f.Business) && (await ContactsAsync(c, ct)).ExecutiveIds.Contains(owner);
            return string.Join("\n", files.Cases.Values.Where(f => !f.Business || business)
                .Select(f => f.Label).Order().DefaultIfEmpty("No visible cases. " + Help));
        }
        if (files.Processed.Contains(turn))
        {
            var pending = files.Cases.Values.SingleOrDefault(f => f.Request == turn && f.Offered == null);
            if (pending != null && text == "ask cfo")
            {
                var a = await ContactsAsync(c, ct);
                if (a.ReviewerId == self && a.ExecutiveIds.Contains(owner) && a.OfficerId is Guid officerId && officerId == pending.FromOfficer)
                    await DispatchAsync(pending, officerId, owner, c, ct);
            }
            return "That turn was recorded. Use “status” for the current case.";
        }
        var start = Regex.Match(text, @"\b(personal|individual|business|company)\b");
        var year = Regex.Match(text, @"\b20[0-9]{2}\b");
        bool opening = !scoped.Success && start.Success && year.Success && !Regex.IsMatch(text, @"^(fetch|refresh|latest|lookup|research|local|state|rental|trade|family|k1|partner|allocation) ");
        if (opening || scoped.Success)
        {
            if (scoped.Success && start.Success && year.Success) return Help;
            if (opening && (Regex.Matches(text, @"\b20[0-9]{2}\b").Count != 1 || Regex.IsMatch(text, @"\b(personal|individual)\b") && Regex.IsMatch(text, @"\b(business|company)\b")))
                return Help;
            var kind = scoped.Success ? scoped.Groups[1].Value.ToLowerInvariant() :
                start.Value is "personal" or "individual" ? "personal" : "business";
            int y = int.Parse(scoped.Success ? scoped.Groups[2].Value : year.Value, CultureInfo.InvariantCulture);
            if (y > now.Year || y < 2000) return "Choose a tax year from 2000 through the current year.";
            var alias = scoped.Groups["alias"].Value.ToLowerInvariant();
            if (opening && Regex.Match(text, @"^(?:business|company) 20[0-9]{2} (.+)$") is { Success: true } named)
            {
                alias = named.Groups[1].Value;
                if (!ReturnFile.ValidAlias(alias)) return "Use one short entity alias with letters and hyphens only.";
            }
            if (alias != "" && (kind != "business" || !ReturnFile.ValidAlias(alias))) return Help;
            files.Active = ReturnFile.CaseKey(kind, y, alias);
            if (!files.Cases.ContainsKey(files.Active) && files.Cases.Count >= 12) return "Close an old case with “forget this case” before starting another.";
            files.Cases.TryAdd(files.Active, new ReturnFile { Year = y, Business = kind == "business", Alias = alias });
        }
        else if (start.Success && text == start.Value)
            return Help;
        if (!files.Cases.TryGetValue(files.Active, out var file)) return Help;
        Contacts? access = null;
        if (file.Business)
        {
            access = await ContactsAsync(c, ct);
            if (!access.ExecutiveIds.Contains(owner)) return "Business records require the current CEO in a private chat. Personal intake is available separately.";
            if (file.Alias != "" && (text is "ask cfo" or "bank" || text.StartsWith("review bank") || text.StartsWith("review posting")))
                return "Bank and CFO summaries cover the organization. Use “documents” and attach only a report verified for this entity.";
        }
        string result;
        if (!opening && (received.Attachments.Count > 0 || ReturnFile.WageCommand(text)))
        {
            var (changed, reply) = await file.WageIntake(text, received, c, ct);
            if (!changed) return reply;
            result = file.Guided ? file.InterviewStep(file.PendingW2 == null ? reply : null) : reply;
        }
        else if (opening && file.Guided) result = file.InterviewStep();
        else if (opening) result = file.Status() + "\nUse “help” for commands. Keep identifiers and credentials offline." +
            (file.Business ? " For a separate entity use “business " + file.Year + " north” with an alias." : " Send “w2” for redacted image instructions or “bank” to connect personal accounts. Use “rental cabin” or “trade design” with an alias.") +
            (file.HasReturnEdition ? file.Business ? " For member allocations use “partner”." : " Use “family” for dependents and “k1” for partnerships or S corporations." : "") +
            (file.Paused ? "" : " I will check in weekly until intake is complete. Say “pause” to stop.");
        else if (file.HasReturnEdition && text is "interview" or "start interview" or "resume interview")
            result = file.StartInterview();
        else if (text == "leave interview" && file.Interview != null)
        {
            file.Interview.Active = false;
            result = "Guided view closed. Your answers and checklist are saved. Send “interview” to resume.\n" + file.Status();
        }
        else if (text == "allocation" || text.StartsWith("allocation ", StringComparison.Ordinal))
        {
            if (!file.Guided) return "Open the partnership interview to calculate or review fixed shares.";
            if (file.ReviewSplit(text, turn) is { } error) return error;
            result = file.InterviewStep(text == "allocation cancel" ? "Allocation preview cleared. Recorded members are unchanged." :
                file.PendingSplit == null ? file.OrganizerStatus() : null);
        }
        else if (text == "k1 cancel" && file.CanImportMember)
        {
            file.PendingMember = null;
            result = "K-1 preview cleared. Any previously imported entries are unchanged.";
            if (file.Guided) result = file.InterviewStep(result);
        }
        else if (ReturnFile.MemberRequest.Match(text) is { Success: true } request)
        {
            if (!file.CanImportMember) return "Open the personal 2025 case in this private chat to preview an LLC member.";
            if (!(await ContactsAsync(c, ct)).ExecutiveIds.Contains(owner))
                return "Only the current CEO can preview or import from a business case. Use the final K-1 for manual entry.";
            var sourceKey = ReturnFile.CaseKey("business", file.Year, request.Groups["company"].Value);
            var change = file.TransferMember(request, files.Cases.GetValueOrDefault(sourceKey), turn);
            if (!change.Changed) return change.Reply;
            result = change.Reply;
        }
        else if (text == "use prior profile")
        {
            string priorKey = ReturnFile.CaseKey(file.Business ? "business" : "personal", file.Year - 1, file.Alias);
            if (!files.Cases.TryGetValue(priorKey, out var prior)) return "No matching prior-year case in this direct chat.";
            if (file.PriorProfile(prior) is { } warning) return warning;
            result = "Verify prior-year classification, topics and state suggestions. All amounts require fresh answers.\n" + file.Status();
        }
        else if (text == "forget this case")
        {
            files.Cases.Remove(files.Active);
            files.Active = "";
            result = "Removed the active case from working memory. Existing chat history, platform revisions and documents remain.";
        }
        else if (text is "pause" or "resume")
        {
            file.Paused = text == "pause";
            result = file.Paused ? "Follow-ups paused." : "Follow-ups resumed.";
        }
        else if (text.StartsWith("guide ") && file.Year == 2026) return file.RegionalGuide(text[6..].Trim().ToUpperInvariant());
        else if (!file.Business && text is "bank" or "connect bank") return PersonalLink(c, file.Year);
        else if (Regex.Match(text, @"^review bank(?: ([1-9][0-9]{0,3}))?$") is { Success: true } match)
        {
            if (file.Business && (access!.ReviewerId != self || access.OfficerId == null)) return Grant;
            var number = match.Groups[1].Success ? int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) : 1;
            return await ReviewActivityAsync(file.Year, file.Business ? null : turn, number, c, ct);
        }
        else if (Regex.Match(text, @"^review posting ([a-f0-9]{32}) ([a-f0-9]{64})$") is { Success: true } posting)
        {
            if (file.Business && (access!.ReviewerId != self || access.OfficerId == null)) return Grant;
            return await ReviewActivityAsync(file.Year, file.Business ? null : turn, 1, c, ct,
                Guid.ParseExact(posting.Groups[1].Value, "N"), posting.Groups[2].Value.ToUpperInvariant());
        }
        else if (text == "1040 worksheet") return file.Year == 2025 && !file.Business ? file.FormDrafts() : file.WageWorksheet();
        else if (text == "filing packet") return file.FilingPacket(now);
        else if (text == "official forms" && file.Year == 2025) return file.FormDrafts(originals: true);
        else if (text == "form drafts") return file.FormDrafts();
        else if (text == "passive") return file.PassivePreview();
        else if (text == "workpay") return ReturnFile.WorkPayHelp;
        else if (text == "bankinterest") return ReturnFile.BankHelp;
        else if (text == "schedulea") return ReturnFile.ScheduleAHelp;
        else if (text == "qbi") return ReturnFile.QbiHelp;
        else if (text is "deductions" or "payments") return ReturnFile.DetailHelp(text);
        else if (text is "medicare" or "niit" or "surtaxes") return ReturnFile.SurtaxHelp;
        else if (text is "resident" or "llctax") return ReturnFile.StateCalculationHelp;
        else if (text is "family" or "k1" or "partner") return file.OrganizerHelp(text);
        else if (text == "filing options" || text.StartsWith("filing options ", StringComparison.Ordinal))
            return file.FilingOptions(now, text["filing options".Length..].Trim().ToUpperInvariant());
        else if (text == "check return" || text.StartsWith("check return ", StringComparison.Ordinal))
            return await file.CheckReturnAsync(c, now, text["check return".Length..].Trim().ToUpperInvariant(), ct);
        else if (text is "questions" or "checklist") return file.Questions();
        else if (text is "status" or "progress") return file.Status();
        else if (text is "sources" or "library" or "research" || Regex.IsMatch(text, @"^(fetch|refresh|latest|lookup|research) "))
            return await Library.QueryAsync(c, file, input, now, turn, ct);
        else if (Regex.IsMatch(text, @"^(what|can|how|should|do|am|are|which|is|tell|explain)\b") && Library.Subject(text) is string topic)
            return await Library.QueryAsync(c, file, "research " + topic, now, turn, ct);
        else if (text is "savings" or "draft" or "return" or "estimate" or "report" or "document" or "prepare" ||
                 !text.StartsWith("deductions ", StringComparison.Ordinal) &&
                 Regex.IsMatch(text, @"\b(refund|deductions|save money|tax savings|workpapers)\b"))
        {
            if (!file.Business && text == "document") return "For privacy, use “draft” here. Personal cases do not create company documents.";
            string previous = file.LastPublicationArea;
            string notice = text == "prepare" ? await Library.PrepareAsync(c, file, now, turn, ct) : "";
            if (file.LastPublicationArea != previous)
            {
                files.Processed = files.Processed.TakeLast(63).Append(turn).ToList();
                await SaveAsync(key, files, state?.Revision, turn, ct, c);
            }
            var body = file.Draft() + "\n" + notice + "\n" + await Library.ReferencesAsync(c, file, ct);
            if (file.Business)
            {
                body += "\n" + await EvidenceAsync(file, access!, self, c, ct);
                if (text == "document")
                {
                    var doc = await c.Platform.Artifacts.CreateAsync(new($"Tax workpapers {file.Year}{file.AliasSuffix}", body, "Report",
                        $"tax-doc:{turn:N}", OriginConversationId: chat, StewardOrganizationUserId: owner), ct);
                    // Only acknowledge after the platform accepts the artifact. Its stable key
                    // covers recovery if the process stops before our checkpoint is written.
                    files.Processed = files.Processed.TakeLast(63).Append(turn).ToList();
                    await SaveAsync(key, files, state?.Revision, turn, ct, c);
                    return $"[Open draft workpapers](/organizations/{c.BusinessId}/documents?artifact={doc.Id})";
                }
            }
            return body;
        }
        else if (text is "bank" or "documents" or "ask cfo" || Regex.IsMatch(text, @"^(attach|detach|request access) "))
        {
            if (!file.Business) return "Company accounts and documents stay out of personal cases.";
            result = await CollaborateAsync(file, text, access!, self, turn, c, ct);
        }
        else
        {
            if (Regex.IsMatch(text, @"^(?:\d{4}|[a-z]+) (?:personal|business)$")) return Help;
            var error = file.Answer(text);
            if (error != null) return file.Guided ? file.InterviewStep(error == ReturnFile.QbiHelp ? null : error) : error;
            result = file.Guided ? "" : file.Status();
            if (text.StartsWith("bankinterest ") && (file.BankStatements?.Confirmed != false || !file.Guided)) result += "\n" + file.BankSummary();
            if (text.StartsWith("schedulea ") && (file.ItemizationReview?.Confirmed != false || !file.Guided)) result += "\n" + file.DeductionComparison();
            if (text.StartsWith("resident ") || text.StartsWith("llctax "))
                result += "\n" + file.CalculationSummary(text.StartsWith("llctax ") ? "CA" : text.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1].ToUpperInvariant());
            if (text.StartsWith("family ") || text.StartsWith("k1 ") || text.StartsWith("partner "))
                result += "\n" + file.OrganizerStatus();
            if (file.Guided) result = file.InterviewStep(result.Trim());
        }
        if (file.Business && files.Cases.TryGetValue(ReturnFile.CaseKey("personal", file.Year, ""), out var household))
            household.RecheckMemberLinks(file, text == "forget this case");
        file.NextContact = now.AddDays(7);
        files.Processed = files.Processed.TakeLast(63).Append(turn).ToList();
        await SaveAsync(key, files, state?.Revision, turn, ct, c);
        if (text == "ask cfo" && file.Request == turn && access?.OfficerId is Guid officer)
        {
            await DispatchAsync(file, officer, owner, c, ct);
            result = "Asked the appointed CFO for a dated bank report. Use “documents” to review the handoff.";
        }
        return result;
    }

    private static Task SaveAsync(string key, FileSet files, long? revision, Guid mutation, CancellationToken ct, AgentRuntimeContext c, string action = "save") =>
        c.Platform.WriteOperatingStateAsync(new WriteAgentOperatingStateRequest<FileSet>(key, "tax.files", 1, "Active",
            new Dictionary<string, string>(), [], mutation.ToString("N"), [], Guid.Empty, files, revision, $"tax:{action}:{key}:{mutation:N}"), ct);

    public override async Task HandleAttentionReviewAsync(AgentAttentionReviewContext review, AgentRuntimeContext c, CancellationToken ct)
    {
        if (!Guid.TryParse(c.Identity?.EmployeeId, out var self)) return;
        var hub = await c.Platform.Communication.ReadHubAsync(ct);
        if (hub.CurrentOrganizationUserId != self) return;
        foreach (var chat in hub.Chats.Where(x => x.IsDirect && x.Participants.Count == 2))
        {
            var owner = chat.Participants.FirstOrDefault(x => x.EmployeeType == "Human")?.OrganizationUserId;
            if (owner == null || !Pair(chat, self, owner.Value)) continue;
            var key = Key(owner.Value, chat.Id);
            var state = await c.Platform.ReadOperatingStateAsync<FileSet>(key, ct);
            if (state == null) continue;
            bool changed = false;
            foreach (var f in state.Payload.Cases.Values.Where(f => !f.Paused && review.OccurredAt >= f.NextContact))
            {
                if (f.Business && !(await ContactsAsync(c, ct)).ExecutiveIds.Contains(owner.Value)) continue;
                var question = f.Next();
                if (question == null) continue;
                await c.Platform.Communication.SendMessageAsync(chat.Id,
                    $"Tax follow-up for {f.Label}. {question} Open “{f.Label}” first if another case is active. Say “pause” to stop.",
                    $"tax-check:{chat.Id:N}:{f.Business}:{f.Year}:{f.NextContact.UtcTicks}{f.AliasSuffix.Replace(' ', ':')}", ct);
                f.NextContact = review.OccurredAt.AddDays(7);
                changed = true;
            }
            if (changed) await SaveAsync(key, state.Payload, state.Revision, review.ReviewId, ct, c);
        }
    }
}
