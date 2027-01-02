using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Import;
using ErpCore.Infrastructure.Records;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Parties.Contracts;
using ErpCore.Modules.Parties.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Wolverine.EntityFrameworkCore;

namespace ErpCore.Modules.Parties.Infrastructure;

/// <summary>
/// The <c>customer</c> and <c>supplier</c> record providers: one class, two registrations, one table. Both views of a party read the
/// same rows and differ only in the role they filter on, so a company that is a customer and then becomes a supplier keeps one party,
/// one tax ID and one address book.
/// </summary>
internal sealed partial class PartyRecordProvider(
    PartiesDbContext db,
    ITenantContext tenant,
    IClock clock,
    IDbContextOutbox<PartiesDbContext> outbox,
    ITenantAccessResolver access,
    TenantContext caller,
    bool customer) : IRecordProvider
{
    /// <summary>The base fields the definition owns; every other submitted key is a company's custom value.</summary>
    private static readonly HashSet<string> BaseFields =
        new(["name", "kind", "taxId", "country", "email", "phone", "creditLimit", "isActive", "group"], StringComparer.Ordinal);

    /// <summary>The party's group. The list filter on it reads the group and every subgroup below it.</summary>
    private const string GroupField = "group";

    private const string UniqueTaxIdIndex = "ux_parties_tenant_country_tax_id";

    /// <summary>The starter roles that hold <c>parties.write</c>, as a refusal names them.</summary>
    private const string WhoMayWrite = "A member with the role Sales, Shop manager, Accountant or Admin";

    /// <summary>The fields a new customer cannot fill without the write right, and what a refusal calls them.</summary>
    private static readonly (string Field, string Label)[] ClosedToAddFields = [("creditLimit", "credit limit"), (GroupField, "group")];

    public string Entity => customer ? "customer" : "supplier";

    public string ReadPermission => PartiesPermissions.Read;

    public string WritePermission => PartiesPermissions.Write;

    /// <summary>A customer can be added without the write right; a supplier cannot.</summary>
    public string? AddPermission => customer ? PartiesPermissions.AddCustomer : null;

    public async Task<Result<RecordSnapshot>> AddAsync(
        JsonObject data,
        IReadOnlyCollection<string> personalCustomFields,
        CancellationToken ct)
    {
        if (!customer)
        {
            throw new NotSupportedException("'supplier' has no right that only adds.");
        }

        if (ClosedToAdd(data) is { } closed)
        {
            return Result.Failure<RecordSnapshot>(closed);
        }

        var created = await CreateAsync(data, personalCustomFields, ct);
        return created.Error is { Code: "parties.tax_id_taken", Extensions: { } extensions }
            ? Result.Failure<RecordSnapshot>(await TakenForAddAsync((Guid)extensions["existingPartyId"]!, ct))
            : created;
    }

    /// <summary>The refusal of a filled value that only the write right may set, every such field at once.</summary>
    private static Error? ClosedToAdd(JsonObject data)
    {
        var fields = new Dictionary<string, IReadOnlyList<string>>();
        foreach (var (field, label) in ClosedToAddFields)
        {
            if (data[field] is not null)
            {
                fields[$"/{field}"] = [$"Your role adds a customer without a {label}: leave it empty. {WhoMayWrite} can set it."];
            }
        }

        return fields.Count == 0
            ? null
            : new Error(
                "parties.add_only_field",
                $"Your role adds a customer without a credit limit or a group: leave them empty. {WhoMayWrite} can set them.",
                fields);
    }

    /// <summary>
    /// A tax ID that another party holds, said to a caller who can neither add a role nor turn a record on: which party it is and
    /// what to do about it.
    /// </summary>
    private async Task<Error> TakenForAddAsync(Guid existingPartyId, CancellationToken ct)
    {
        var existing = await db.Parties.AsNoTracking()
            .Where(party => party.Id == new PartyId(existingPartyId))
            .Select(party => new { party.Name, party.IsCustomer, party.IsActive })
            .SingleAsync(ct);

        var (code, message) = existing switch
        {
            { IsCustomer: true, IsActive: true } => (
                "parties.tax_id_taken_customer",
                $"The customer \"{existing.Name}\" already has this tax ID: choose it instead of adding it again."),
            { IsCustomer: true } => (
                "parties.tax_id_taken_inactive_customer",
                $"The customer \"{existing.Name}\" already has this tax ID and is not active. {WhoMayWrite} can make it active again."),
            { IsActive: false } => (
                "parties.tax_id_taken_inactive_supplier",
                $"The supplier \"{existing.Name}\" already has this tax ID and is not active. {WhoMayWrite} can make it active again and a customer too."),
            _ => (
                "parties.tax_id_taken_supplier",
                $"The supplier \"{existing.Name}\" already has this tax ID. {WhoMayWrite} can make it a customer too."),
        };

        return new Error(
            code,
            message,
            new Dictionary<string, IReadOnlyList<string>> { ["/taxId"] = [message] },
            new Dictionary<string, object?> { ["existingPartyId"] = existingPartyId, ["party"] = existing.Name });
    }

    public async Task<RecordSnapshot?> GetAsync(Guid id, CancellationToken ct)
    {
        var party = await ForRole().FirstOrDefaultAsync(entity => entity.Id == new PartyId(id), ct);
        return party is null ? null : Snapshot(party);
    }

    public Task<bool> ExistsAsync(Guid id, CancellationToken ct) =>
        ForRole().AnyAsync(entity => entity.Id == new PartyId(id), ct);

    public async Task<string?> HeldCustomValueAsync(string field, IReadOnlyCollection<string> values, CancellationToken ct)
    {
        string[] wanted = [.. values];
        return await db.Database.SqlQuery<string>($"""
            SELECT custom ->> {field} AS "Value" FROM parties.parties
             WHERE ({customer} AND is_customer OR NOT {customer} AND is_supplier) AND custom ->> {field} = ANY({wanted})
            """).FirstOrDefaultAsync(ct);
    }

    public async Task<IReadOnlyList<RecordSnapshot>> QueryAsync(
        RecordQuerySpec spec,
        IReadOnlyDictionary<string, string> fieldTypes,
        int take,
        CancellationToken ct)
    {
        // The projection is the same jsonb document the generic API presents; the role filter is the only difference between the
        // customer and supplier views. The balance of a party is never here, only the party's own fields and its custom values.
        var source = $$"""
            SELECT id,
                   jsonb_strip_nulls(jsonb_build_object(
                       'name', name,
                       'kind', kind,
                       'taxId', tax_id,
                       'country', country,
                       'email', email,
                       'phone', phone,
                       'creditLimit', CASE WHEN credit_limit_amount IS NULL THEN NULL
                                          ELSE jsonb_build_object('amount', credit_limit_amount::text,
                                                                  'currency', credit_limit_currency) END,
                       'isActive', is_active,
                       'group', group_id::text)) || (custom - 'isActive') AS data,
                   version, created_at, updated_at
              FROM parties.parties
             WHERE {{(customer ? "is_customer" : "is_supplier")}}
            """;

        spec = await WithSubgroupsAsync(spec, ct);
        var (sql, parameters) = RecordSql.Build(source, [], spec, fieldTypes, take);
        var rows = await db.Database.SqlQueryRaw<PartyRow>(sql, parameters).ToListAsync(ct);
        return [.. rows.Select(row => new RecordSnapshot(
            row.Id,
            row.Version,
            JsonNode.Parse(row.Data) as JsonObject ?? [],
            row.CreatedAt,
            row.UpdatedAt))];
    }

    public async Task<Result<RecordSnapshot>> CreateAsync(
        JsonObject data,
        IReadOnlyCollection<string> personalCustomFields,
        CancellationToken ct)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<RecordSnapshot>(new Error("parties.tenant_required", "A party is created inside a company."));
        }

        var group = await GroupAsync(data, stored: null, ct);
        if (group.IsFailure)
        {
            return Result.Failure<RecordSnapshot>(group.Error!);
        }

        var created = Party.Create(
            tenantId,
            Kind(data),
            Text(data, "name") ?? string.Empty,
            Text(data, "taxId"),
            Text(data, "country") ?? string.Empty,
            Text(data, "email"),
            Text(data, "phone"),
            Money(data),
            customer,
            !customer,
            clock.UtcNow,
            tenant.UserId);

        if (created.IsFailure)
        {
            return Result.Failure<RecordSnapshot>(created.Error!);
        }

        var party = created.Value;
        party.SetGroup(group.Value);
        // isActive in the create data is ignored: the web form sends an unchecked box as false, and a new party is always active.
        // Archiving is an edit (Update), which bumps the version and is audited like any other change.
        party.PersonalFieldNames = PersonalFields(personalCustomFields);
        party.SetCustom(MergeCustom("{}", data));

        db.Parties.Add(party);
        await outbox.PublishAsync(new PartyCreated(party.Id.Value, tenantId, party.IsCustomer, party.IsSupplier, tenant.UserId));
        return await SaveAsync(party, ct);
    }

    public async Task<Result<RecordSnapshot>> UpdateAsync(
        Guid id,
        int version,
        JsonObject data,
        IReadOnlyCollection<string> personalCustomFields,
        CancellationToken ct)
    {
        var party = await ForRole().FirstOrDefaultAsync(entity => entity.Id == new PartyId(id), ct);
        if (party is null)
        {
            return Result.Failure<RecordSnapshot>(new Error("metadata.record_not_found", $"No {Entity} record has the id {id}."));
        }

        if (party.Version != version)
        {
            return Result.Failure<RecordSnapshot>(new Error(
                "metadata.record_stale",
                "The record changed since it was loaded; reload and save again."));
        }

        var group = await GroupAsync(data, party.GroupId, ct);
        if (group.IsFailure)
        {
            return Result.Failure<RecordSnapshot>(group.Error!);
        }

        var updated = party.Update(
            Kind(data),
            Text(data, "name") ?? string.Empty,
            Text(data, "taxId"),
            Text(data, "country") ?? string.Empty,
            Text(data, "email"),
            Text(data, "phone"),
            Money(data),
            clock.UtcNow,
            tenant.UserId,
            Flag(data, "isActive"));

        if (updated.IsFailure)
        {
            return Result.Failure<RecordSnapshot>(updated.Error!);
        }

        party.SetGroup(group.Value);
        party.PersonalFieldNames = PersonalFields(personalCustomFields);
        party.SetCustom(MergeCustom(party.Custom, data));
        return await SaveAsync(party, ct);
    }

    /// <summary>
    /// Saves the party and flushes PartyCreated through the outbox in one transaction. Two database failures are the caller's to act on:
    /// a duplicate tax ID, which names the existing party so the form can offer to add the missing role instead of a new party, and a
    /// group deleted after it was read (party saves do not take the tree lock, so the restricting key is what refuses the stale id).
    /// </summary>
    private async Task<Result<RecordSnapshot>> SaveAsync(Party party, CancellationToken ct)
    {
        try
        {
            await outbox.SaveChangesAndFlushMessagesAsync(ct);
            return Result.Success(Snapshot(party));
        }
        catch (DbUpdateException exception) when (UniqueTaxId(exception))
        {
            db.ChangeTracker.Clear();
            var existing = party.TaxId is null
                ? null
                : await db.Parties.AsNoTracking()
                    .Where(other => other.Country == party.Country && other.TaxId == party.TaxId)
                    .Select(other => new { Id = other.Id.Value, other.Name, other.IsActive })
                    .FirstOrDefaultAsync(ct);

            // The write right does not include the read right: only who may read parties is told which one it is.
            // The id is left out as well: adding a role by id needs the write right alone and answers the whole party.
            var named = existing is not null
                && await AuthorizationSetup.HasPermissionAsync(access, caller, PartiesPermissions.Read, ct);
            var who = !named ? "A party" : $"The party \"{existing!.Name}\"{(existing.IsActive ? string.Empty : " (not active)")}";
            var message = $"{who} already has the tax ID {party.TaxId}; add the missing role to it instead.";
            return Result.Failure<RecordSnapshot>(new Error(
                "parties.tax_id_taken",
                message,
                new Dictionary<string, IReadOnlyList<string>> { ["/taxId"] = [message] },
                !named
                    ? null
                    : new Dictionary<string, object?>
                    {
                        ["existingPartyId"] = existing!.Id,
                        ["party"] = existing.Name,
                        ["partyActive"] = existing.IsActive,
                        ["taxId"] = party.TaxId,
                    }));
        }
        catch (DbUpdateException exception) when (PartyGroupKeys.Violated(exception, PartyGroupKeys.PartyGroupForeignKey))
        {
            db.ChangeTracker.Clear();
            return Result.Failure<RecordSnapshot>(GroupNotFound("The counterparty group does not exist."));
        }
    }

    /// <summary>
    /// The group the saved party sits in. A form that does not send <c>group</c> (the field is hidden until the tree panel lands) keeps
    /// <paramref name="stored"/>; an explicit null takes the party out of every group. A sent id is read through the context, under
    /// row-level security, before it is used.
    /// </summary>
    private async Task<Result<PartyGroupId?>> GroupAsync(JsonObject data, PartyGroupId? stored, CancellationToken ct)
    {
        if (!data.TryGetPropertyValue(GroupField, out var node))
        {
            return Result.Success(stored);
        }

        if (node is null)
        {
            return Result.Success<PartyGroupId?>(null);
        }

        if (Text(data, GroupField) is not { } text || !Guid.TryParse(text, out var id))
        {
            return Result.Failure<PartyGroupId?>(GroupNotFound("'group' is not a counterparty group id."));
        }

        var groupId = new PartyGroupId(id);
        return await db.PartyGroups.AnyAsync(group => group.Id == groupId, ct)
            ? Result.Success<PartyGroupId?>(groupId)
            : Result.Failure<PartyGroupId?>(GroupNotFound("The counterparty group does not exist."));
    }

    /// <summary>
    /// The list query with every <c>group</c> condition widened to the group and its subgroups, so browsing a folder shows what is
    /// below it, and with <c>group</c> taken out of the free-text search, whose text is never a group id. The subtree is read under
    /// row-level security: another company's group widens to nothing and matches no party. The role filter of the source stays.
    /// </summary>
    private async Task<RecordQuerySpec> WithSubgroupsAsync(RecordQuerySpec spec, CancellationToken ct)
    {
        var conditions = new List<RecordCondition>(spec.Conditions.Count);
        foreach (var condition in spec.Conditions)
        {
            if (condition.Field != GroupField || condition.Op is not ("eq" or "in"))
            {
                conditions.Add(condition);
                continue;
            }

            var roots = condition.Op == "in"
                ? condition.Value!.AsArray().Select(value => value!.GetValue<string>())
                : [condition.Value!.GetValue<string>()];
            var ids = new HashSet<Guid>();
            foreach (var root in roots)
            {
                if (Guid.TryParse(root, out var rootId))
                {
                    ids.UnionWith(await SubtreeAsync(rootId, ct));
                }
            }

            // No group of this company: a condition no stored id can meet, so the page is empty rather than unfiltered.
            JsonArray values = ids.Count == 0
                ? [JsonValue.Create(Guid.Empty.ToString())]
                : [.. ids.Select(id => (JsonNode)JsonValue.Create(id.ToString())!)];
            conditions.Add(condition with { Op = "in", Value = values });
        }

        var search = spec.Search is { } text
            ? text with { Fields = [.. text.Fields.Where(field => field != GroupField)] }
            : null;
        return spec with { Conditions = conditions, Search = search };
    }

    private async Task<List<Guid>> SubtreeAsync(Guid root, CancellationToken ct) =>
        await db.Database.SqlQuery<Guid>($"""
            WITH RECURSIVE tree(id) AS (
                SELECT id FROM parties.party_groups WHERE id = {root}
                UNION
                SELECT child.id FROM parties.party_groups child JOIN tree ON child.parent_id = tree.id
            )
            SELECT id AS "Value" FROM tree
            """).ToListAsync(ct);

    private static Error GroupNotFound(string message) =>
        new("parties.group_not_found", message, new Dictionary<string, IReadOnlyList<string>> { ["/group"] = [message] });

    private IQueryable<Party> ForRole() => customer
        ? db.Parties.Where(entity => entity.IsCustomer)
        : db.Parties.Where(entity => entity.IsSupplier);

    private static bool UniqueTaxId(DbUpdateException exception) =>
        exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: UniqueTaxIdIndex,
        };

    /// <summary>The submitted custom values over the stored ones, so a key of an archived field survives an update.</summary>
    private static string MergeCustom(string storedJson, JsonObject submitted)
    {
        var merged = JsonNode.Parse(storedJson) as JsonObject ?? [];
        foreach (var (key, value) in submitted)
        {
            if (!BaseFields.Contains(key))
            {
                merged[key] = value?.DeepClone();
            }
        }

        return merged.ToJsonString();
    }

    private static IReadOnlyCollection<string> PersonalFields(IReadOnlyCollection<string> personalCustomFields) =>
        [.. personalCustomFields.Where(name => !BaseFields.Contains(name))];

    private static RecordSnapshot Snapshot(Party party)
    {
        var data = new JsonObject
        {
            ["name"] = party.Name,
            ["kind"] = party.Kind == PartyKind.Individual ? "individual" : "legal",
            ["taxId"] = party.TaxId,
            ["country"] = party.Country,
            ["email"] = party.Email,
            ["phone"] = party.Phone,
            ["isActive"] = party.IsActive,
        };

        if (party.GroupId is { } groupId)
        {
            data["group"] = groupId.Value.ToString();
        }

        if (party.CreditLimit is { } limit)
        {
            data["creditLimit"] = new JsonObject
            {
                ["amount"] = limit.Amount.ToString(CultureInfo.InvariantCulture),
                ["currency"] = limit.Currency.Code,
            };
        }

        foreach (var (key, value) in JsonNode.Parse(party.Custom) as JsonObject ?? [])
        {
            if (BaseFields.Contains(key))
            {
                continue;
            }

            data[key] = value?.DeepClone();
        }

        return new RecordSnapshot(party.Id.Value, party.Version, data, party.CreatedAt, party.UpdatedAt);
    }

    private static string? Text(JsonObject data, string name) =>
        data[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    /// <summary>The boolean the request sent for <paramref name="name"/>, or null when it sent none: an omitted flag changes nothing.</summary>
    private static bool? Flag(JsonObject data, string name) =>
        data[name] is JsonValue value && value.TryGetValue<bool>(out var flag) ? flag : null;

    private static PartyKind Kind(JsonObject data) =>
        Text(data, "kind") == "individual" ? PartyKind.Individual : PartyKind.Legal;

    private static Money? Money(JsonObject data)
    {
        if (data["creditLimit"] is not JsonObject money)
        {
            return null;
        }

        var amount = Text(money, "amount");
        var currency = Text(money, "currency");
        return amount is not null
            && currency is not null
            && DecimalText.TryParseAmount(amount, out var parsed)
            ? new Money(parsed, new Currency(currency))
            : null;
    }

    /// <summary>One row of the party list, as the generic query projects it: the jsonb document plus the row's own metadata.</summary>
    private sealed class PartyRow
    {
        public Guid Id { get; set; }

        public string Data { get; set; } = "{}";

        public int Version { get; set; }

        public DateTimeOffset CreatedAt { get; set; }

        public DateTimeOffset UpdatedAt { get; set; }
    }

    /// <summary>The group column of an export shows the group's name, not its id.</summary>
    public async Task<IReadOnlyDictionary<string, string>?> DisplayNamesAsync(string field, CancellationToken ct) =>
        field == GroupField
            ? await db.PartyGroups.AsNoTracking().ToDictionaryAsync(group => group.Id.Value.ToString(), group => group.Name, StringComparer.Ordinal, ct)
            : null;

    /// <summary>
    /// A row without a country is in the company's country, and one without a kind is a legal entity when it has a tax ID and an
    /// individual otherwise. The rules are the ones a save applies.
    /// </summary>
    public Task<RecordCheck> CheckAsync(JsonObject data, string country, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(data);
        var row = (JsonObject)data.DeepClone();
        row.TryAdd("country", country);
        row.TryAdd("kind", string.IsNullOrWhiteSpace(Text(row, "taxId")) ? "individual" : "legal");

        var draft = Party.Create(
            tenant.Current ?? throw new InvalidOperationException("A party row is checked inside a company."),
            Kind(row),
            Text(row, "name") ?? string.Empty,
            Text(row, "taxId"),
            Text(row, "country") ?? string.Empty,
            Text(row, "email"),
            Text(row, "phone"),
            Money(row),
            customer,
            !customer,
            clock.UtcNow,
            tenant.UserId);
        return Task.FromResult(new RecordCheck(row, draft.IsFailure ? [draft.Error!] : []));
    }

    public int? DigitsOf(string field, JsonObject data, string country)
    {
        ArgumentNullException.ThrowIfNull(data);

        // A row with a tax ID and no kind is a legal entity, as CheckAsync makes it.
        return field == "taxId"
            ? TaxIds.Digits(Text(data, "country") ?? country, Text(data, "kind") == "individual" ? PartyKind.Individual : PartyKind.Legal)
            : null;
    }

    /// <summary>
    /// A row with a tax ID is the party with that country and tax ID, whatever its role: one that lacks this role can be given it, and
    /// is no new party; a shop's retail buyer cannot. A row without one is told apart by name and phone among the parties of this role, with or without a tax ID; it is a
    /// problem when two parties fit. Two rows are the same when their tax IDs are, or when one has none and name and phone are equal:
    /// saved together, both would fit that row the next time the file is loaded. A row without a tax ID that is new here and has the name
    /// and phone of a party of the other role is told of that card: it stays a card of its own, and nothing is merged (decision 225).
    /// For the notices alone an Azerbaijani phone is the same with and without its country code: a row that is new only because a party
    /// of this role has its phone in the other form is told of that card, before any of the other role (decision 230).
    /// </summary>
    public async Task<IReadOnlyList<RecordMatch>> FindExistingAsync(IReadOnlyList<JsonObject> rows, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var keys = rows.Select(KeyOf).ToList();

        string[] taxIds = [.. keys.Select(key => key.TaxId).OfType<string>().Distinct(StringComparer.Ordinal)];
        var byTaxId = await db.Parties.AsNoTracking()
            .Where(party => party.TaxId != null && taxIds.Contains(party.TaxId))
            .Select(party => new { party.Id, party.Country, party.TaxId, party.Name, party.IsCustomer, party.IsSupplier, party.IsActive, IsRetailBuyer = party.RetailWarehouseId != null })
            .ToDictionaryAsync(party => (party.Country, party.TaxId!), ct);

        // The folding is the import's, in memory, not the database's: PostgreSQL would fold İ and i by its own collation.
        var named = keys.Where(key => key.TaxId is null && key.Person is not null)
            .Select(key => key.Person!.Value)
            .Distinct()
            .ToDictionary(person => person, _ => new List<ExistingRecord>());
        var noticed = named.Keys.Select(Dialled).ToHashSet();
        var others = new Dictionary<(string, string), OtherCard>();
        var writtenOtherwise = new Dictionary<(string, string), OtherCard>();
        var ownOtherwise = new Dictionary<(string, string), OtherCard>();
        if (named.Count > 0)
        {
            // A shop's retail buyer can never get the other role, so no row is sent to its card. Of two cards that fit, one in use is named.
            var parties = db.Parties.AsNoTracking()
                .Where(party => (customer ? party.IsCustomer : party.IsSupplier) || party.RetailWarehouseId == null)
                .OrderByDescending(party => party.IsActive)
                .ThenBy(party => party.Id)
                .Select(party => new { party.Id, party.Name, party.Phone, party.IsActive, Here = customer ? party.IsCustomer : party.IsSupplier })
                .AsAsyncEnumerable();
            await foreach (var party in parties.WithCancellation(ct))
            {
                var person = PersonOf(party.Name, party.Phone);
                if (!party.Here)
                {
                    var card = new OtherCard(party.Name, person.Phone.Length > 0 ? party.Phone : null, WrittenOtherwise: false);
                    var dialled = Dialled(person);
                    if (named.ContainsKey(person))
                    {
                        others.TryAdd(person, card);
                    }

                    // Beside the exact one: another row of the file may write the same phone in the other form.
                    if (noticed.Contains(dialled))
                    {
                        writtenOtherwise.TryAdd(dialled, card with { WrittenOtherwise = true });
                    }
                }
                else
                {
                    if (named.TryGetValue(person, out var found))
                    {
                        found.Add(new ExistingRecord(party.Id.Value, party.IsActive, MarkedForDeletion: false));
                    }

                    var dialled = Dialled(person);
                    if (noticed.Contains(dialled))
                    {
                        ownOtherwise.TryAdd(dialled, new OtherCard(party.Name, party.Phone, WrittenOtherwise: true));
                    }
                }
            }
        }

        var rowsByTaxId = Rows(key => key.TaxId is null ? null : (key.Country, key.TaxId));
        var rowsByPerson = Rows(key => key.Person);
        var matches = new List<RecordMatch>(rows.Count);
        for (var index = 0; index < keys.Count; index++)
        {
            var key = keys[index];
            var same = (key.TaxId is null ? [] : rowsByTaxId[(key.Country, key.TaxId)])
                .Concat(key.Person is { } person ? rowsByPerson[person].Where(other => key.TaxId is null || keys[other].TaxId is null) : [])
                .Where(other => other != index)
                .Distinct()
                .Order()
                .ToList();

            if (key.TaxId is not null)
            {
                if (!byTaxId.TryGetValue((key.Country, key.TaxId), out var party))
                {
                    matches.Add(new RecordMatch(null, null, same));
                    continue;
                }

                var record = new ExistingRecord(party.Id.Value, party.IsActive, MarkedForDeletion: false);
                matches.Add((customer ? party.IsCustomer : party.IsSupplier)
                    ? new RecordMatch(record, null, same)
                    : party.IsRetailBuyer
                        ? new RecordMatch(null, Party.RetailBuyerProtected, same)
                        : new RecordMatch(null, null, same) { Joins = new RecordJoin(record, party.Name, OtherRole(party.Id.Value)) });
                continue;
            }

            var found = key.Person is { } name ? named[name] : [];
            matches.Add(found.Count > 1
                ? new RecordMatch(null, Ambiguous(found.Count), same)
                : new RecordMatch(found.FirstOrDefault(), null, same)
                {
                    Notes = found.Count == 0 && key.Person is { } own ? NotesOf(own) : [],
                });
        }

        return matches;

        IReadOnlyList<RecordNote> NotesOf((string, string) person) =>
            ownOtherwise.TryGetValue(Dialled(person), out var card)
                ? [OwnCard(card)]
                : others.TryGetValue(person, out card) || writtenOtherwise.TryGetValue(Dialled(person), out card)
                    ? [SeparateCard(card)]
                    : [];

        ILookup<(string, string), int> Rows(Func<PartyKey, (string, string)?> select) =>
            keys.Select((key, index) => (Key: select(key), index))
                .Where(row => row.Key is not null)
                .ToLookup(row => row.Key!.Value, row => row.index);
    }

    private const int JoinAttempts = 3;

    /// <summary>Gives the party this role. A change someone saves at the same moment does not matter to it, so the party is read again.</summary>
    public async Task<Result<bool>> JoinAsync(Guid id, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            var party = await db.Parties.FirstOrDefaultAsync(entity => entity.Id == new PartyId(id), ct);
            if (party is null)
            {
                return Result.Failure<bool>(new Error("parties.not_found", $"No party has the id {id}."));
            }

            var granted = party.Grant(customer, clock.UtcNow, tenant.UserId);
            if (granted.IsFailure || !granted.Value)
            {
                return granted;
            }

            try
            {
                await db.SaveChangesAsync(ct);
                return granted;
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();
                if (attempt == JoinAttempts)
                {
                    return Result.Failure<bool>(new Error("parties.write_contended", "The party was changed at the same moment. Try again."));
                }
            }
        }
    }

    private Error OtherRole(Guid partyId)
    {
        var message = customer
            ? "This tax ID belongs to a supplier; add the customer role on its card."
            : "This tax ID belongs to a customer; add the supplier role on its card.";
        return new Error(
            customer ? "parties.exists_as_supplier" : "parties.exists_as_customer",
            message,
            new Dictionary<string, IReadOnlyList<string>> { ["/taxId"] = [message] },
            new Dictionary<string, object?> { ["existingPartyId"] = partyId });
    }

    private RecordNote OwnCard(OtherCard card)
    {
        var role = customer ? "customer" : "supplier";
        return CardNote(
            "parties.own_card_phone",
            $"\"{card.Name}\" is a {role} with the same name, and the same phone written in another form: {card.Phone}. The row has no tax ID, "
                + $"so a separate {role} card is made. To keep one card, write the phone in the file as it is on the card and check the file again.",
            card);
    }

    private RecordNote SeparateCard(OtherCard card)
    {
        var (has, gets) = customer ? ("supplier", "customer") : ("customer", "supplier");
        var message = $"\"{card.Name}\" is a {has} with the same name and phone. The row has no tax ID, so a separate {gets} card is made. "
            + $"To keep one card, add the {gets} role on that {has}'s card and check the file again."
            + (card.WrittenOtherwise ? $" Write the phone in the file as it is on the card, too: {card.Phone}." : string.Empty);
        return CardNote("parties.separate_card", message, card);
    }

    private static RecordNote CardNote(string code, string message, OtherCard card) =>
        new(
            new Error(
                code,
                message,
                new Dictionary<string, IReadOnlyList<string>> { ["/name"] = [message] },
                new Dictionary<string, object?> { ["card"] = card }),
            Refuses: false,
            Rows: []);

    private static Error Ambiguous(int count)
    {
        var message = $"{count} parties already have this name and phone; write the tax ID to tell them apart.";
        return new Error(
            "parties.match_ambiguous",
            message,
            new Dictionary<string, IReadOnlyList<string>> { ["/name"] = [message] });
    }

    /// <summary>What a row is told apart by; a tax ID the country refuses is no key, because the row is refused for it.</summary>
    private static PartyKey KeyOf(JsonObject row)
    {
        var country = Text(row, "country") ?? string.Empty;
        var raw = Text(row, "taxId");
        var taxId = TaxIds.Normalize(country, Kind(row), raw);
        if (taxId.IsFailure || Text(row, "name")?.Trim() is not { Length: > 0 } name)
        {
            return new PartyKey(country, taxId.IsSuccess ? taxId.Value : null, null);
        }

        return new PartyKey(country, taxId.Value, PersonOf(name, Text(row, "phone")));
    }

    private static (string Name, string Phone) PersonOf(string name, string? phone) =>
        (ImportText.Fold(name), new string([.. (phone ?? string.Empty).Where(char.IsAsciiDigit)]));

    /// <summary>The person with an Azerbaijani phone as it is dialled at home: 994 50 123 45 67 is 050 123 45 67.</summary>
    private static (string Name, string Phone) Dialled((string Name, string Phone) person) =>
        AzerbaijaniPhone().Match(person.Phone) is { Success: true } match ? (person.Name, "0" + match.Groups[1].Value) : person;

    [GeneratedRegex("^(?:00)?9940?([1-9][0-9]{8})$", RegexOptions.CultureInvariant)]
    private static partial Regex AzerbaijaniPhone();

    /// <summary>
    /// A card of the other role, as a row is told of it; no phone where it has none. One whose phone is written otherwise than in the
    /// row is found by the next check only when the file writes it as the card does.
    /// </summary>
    private sealed record OtherCard(string Name, string? Phone, bool WrittenOtherwise);

    private readonly record struct PartyKey(string Country, string? TaxId, (string Name, string Phone)? Person);
}
