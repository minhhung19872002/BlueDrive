using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BlueDrive.Application.Abstractions;
using BlueDrive.Application.Common;
using BlueDrive.Application.Features.Libraries;
using BlueDrive.Domain.Entities;
using BlueDrive.Domain.Enums;
using BlueDrive.Domain.Permissions;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueDrive.Application.Features.Lists;

// Spec 6.4.2–6.4.5, 6.4.7: columns, views, the item form and the rules of a list, on the shared column engine (Z2).

public sealed record ListColumnsQuery(Guid ListId) : IRequest<IReadOnlyList<ListColumnDto>>;

public sealed record SaveListColumnCommand(Guid ListId, Guid? Id, string Name, ColumnType Type, bool Required, bool Unique, JsonElement? DefaultValue, string? Validation,
    string? ValidationMessage, IReadOnlyList<string>? Choices, Guid? CatalogId, string? Description, JsonElement? Format, bool IsIndexed, JsonElement? TitleTranslations,
    string? Formula, ColumnType? ResultType, Guid? LookupListId, string? LookupColumn, IReadOnlyList<string>? LookupExtra, LookupDeleteBehavior LookupDelete,
    Guid? TermSetId, bool Multi, string? Currency, bool Hidden, int SortOrder = 0) : IRequest<Guid>;

public sealed class SaveListColumnValidator : AbstractValidator<SaveListColumnCommand>
{
    public SaveListColumnValidator()
    {
        RuleFor(x => x.Name).NotEmpty().WithMessage("Vui lòng nhập tên cột.").MaximumLength(255);
        RuleFor(x => x.Description).MaximumLength(1000);
        RuleFor(x => x.ValidationMessage).MaximumLength(500);
        RuleFor(x => x.Choices).NotEmpty().When(x => x.Type is ColumnType.Choice or ColumnType.MultiChoice).WithMessage("Cột lựa chọn cần ít nhất một lựa chọn.");
        RuleFor(x => x.Choices!.Count).LessThanOrEqualTo(500).When(x => x.Choices is not null).WithMessage("Tối đa 500 lựa chọn.");
        RuleFor(x => x.CatalogId).NotNull().When(x => x.Type == ColumnType.Catalog).WithMessage("Vui lòng chọn danh mục.");
        RuleFor(x => x.TermSetId).NotNull().When(x => x.Type == ColumnType.Term).WithMessage("Vui lòng chọn tập thuật ngữ.");
        RuleFor(x => x.LookupListId).NotNull().When(x => x.Type == ColumnType.Lookup).WithMessage("Vui lòng chọn danh sách tra cứu.");
        RuleFor(x => x.Formula).NotEmpty().When(x => x.Type == ColumnType.Calculated).WithMessage("Vui lòng nhập công thức.");
        RuleFor(x => x.ResultType).Must(t => t is ColumnType.Text or ColumnType.Number or ColumnType.Currency or ColumnType.DateTime or ColumnType.Boolean)
            .When(x => x.Type == ColumnType.Calculated).WithMessage("Kiểu kết quả của cột tính toán là Văn bản, Số, Tiền tệ, Ngày giờ hoặc Có/Không.");
        RuleFor(x => x.Currency).Matches("^[A-Z]{3}$").When(x => x.Type == ColumnType.Currency).WithMessage("Mã tiền tệ gồm 3 chữ in hoa (ISO 4217), ví dụ VND, USD.");
        RuleFor(x => x.Multi).Must(m => !m).When(x => x.Type is not (ColumnType.Person or ColumnType.Lookup or ColumnType.Term or ColumnType.Catalog))
            .WithMessage("Chỉ cột Người, Tra cứu, Thuật ngữ, Danh mục cho chọn nhiều giá trị.");
        RuleFor(x => x.Validation).Must(r =>
        {
            if (string.IsNullOrWhiteSpace(r) || r.Contains("..")) return true;
            try { _ = new Regex(r, RegexOptions.None, TimeSpan.FromMilliseconds(200)); return true; }
            catch (ArgumentException) { return false; }
        }).WithMessage("Biểu thức kiểm tra không hợp lệ.");
    }
}

public sealed record DeleteListColumnCommand(Guid ListId, Guid Id) : IRequest<Unit>;

public sealed record ReorderListColumnsCommand(Guid ListId, IReadOnlyList<Guid> Order) : IRequest<Unit>;

public sealed record ListViewsQuery(Guid ListId) : IRequest<IReadOnlyList<ListViewDto>>;

public sealed record SaveListViewCommand(Guid ListId, Guid? Id, string Name, ViewKind Kind, bool Personal, bool IsDefault, IReadOnlyList<string> Columns, string? SortBy,
    bool SortDescending, IReadOnlyList<ListFilter>? Filters, string? GroupBy, string? GroupBy2, bool GroupDescending, string? BoardColumn, string? CalendarStart,
    string? CalendarEnd, JsonElement? Card, JsonElement? Totals, JsonElement? Format, string? SortBy2 = null, bool SortDescending2 = false) : IRequest<Guid>;

public sealed class SaveListViewValidator : AbstractValidator<SaveListViewCommand>
{
    public SaveListViewValidator()
    {
        RuleFor(x => x.Name).NotEmpty().WithMessage("Vui lòng nhập tên dạng xem.").MaximumLength(255);
        RuleFor(x => x.Columns.Count).InclusiveBetween(1, 100).WithMessage("Dạng xem có từ 1 đến 100 cột.");
        RuleFor(x => x.Filters!.Count).LessThanOrEqualTo(20).When(x => x.Filters is not null).WithMessage("Tối đa 20 bộ lọc.");
    }
}

public sealed record DeleteListViewCommand(Guid ListId, Guid Id) : IRequest<Unit>;

public sealed record GetListFormQuery(Guid ListId) : IRequest<ListFormDto>;

public sealed record SaveListFormCommand(Guid ListId, JsonElement Layout) : IRequest<Unit>;

/// <summary>Form logic while typing: which columns show (conditional formulas) and the calculated values, from the same engine as the save.</summary>
public sealed record EvaluateListFormCommand(Guid ListId, IReadOnlyDictionary<string, JsonElement> Values) : IRequest<FormEvaluation>;

public sealed record FormEvaluation(IReadOnlyDictionary<string, bool> Visible, IReadOnlyDictionary<string, JsonElement?> Calculated);

public sealed record ListRulesQuery(Guid ListId) : IRequest<IReadOnlyList<ListRuleDto>>;

public sealed record SaveListRuleCommand(Guid ListId, Guid? Id, string? Name, ListRuleTrigger Trigger, JsonElement Condition, ListRuleAction Action, JsonElement Recipients,
    bool Enabled, bool Personal) : IRequest<Guid>;

public sealed record DeleteListRuleCommand(Guid ListId, Guid Id) : IRequest<Unit>;

public sealed class ListSchemaHandlers(IAppDbContext db, ListAccess access, ListSchema schema, ListItemStore store, IAuditLogger audit)
    : IRequestHandler<ListColumnsQuery, IReadOnlyList<ListColumnDto>>, IRequestHandler<SaveListColumnCommand, Guid>, IRequestHandler<DeleteListColumnCommand, Unit>,
      IRequestHandler<ReorderListColumnsCommand, Unit>, IRequestHandler<ListViewsQuery, IReadOnlyList<ListViewDto>>, IRequestHandler<SaveListViewCommand, Guid>,
      IRequestHandler<DeleteListViewCommand, Unit>, IRequestHandler<GetListFormQuery, ListFormDto>, IRequestHandler<SaveListFormCommand, Unit>,
      IRequestHandler<EvaluateListFormCommand, FormEvaluation>, IRequestHandler<ListRulesQuery, IReadOnlyList<ListRuleDto>>, IRequestHandler<SaveListRuleCommand, Guid>,
      IRequestHandler<DeleteListRuleCommand, Unit>
{
    public const int MaxColumns = 500, MaxIndexes = 20;

    public static ListColumnDto ToDto(LibraryColumn c) => new(c.Id, c.Name, c.Key, c.Type, c.Required, c.Unique, ColumnValues.Parse(c.DefaultValue), c.Validation,
        c.ValidationMessage, c.Choices, c.CatalogId, c.SortOrder, c.Description, ColumnValues.Parse(c.Format), c.IsIndexed, ColumnValues.Parse(c.TitleTranslations), c.Formula,
        c.ResultType, c.LookupListId, c.LookupColumn, string.IsNullOrWhiteSpace(c.LookupExtra) ? [] : JsonSerializer.Deserialize<List<string>>(c.LookupExtra) ?? [],
        c.LookupDelete, c.TermSetId, c.Multi, c.Currency, c.Hidden, c.Key == ListTemplates.TitleKey);

    public static ListViewDto ToDto(LibraryView v) => new(v.Id, v.Name, v.Kind, v.OwnerUserId is not null, v.IsDefault, v.Columns, v.SortBy, v.SortDescending,
        JsonSerializer.Deserialize<List<ListFilter>>(string.IsNullOrWhiteSpace(v.Filters) ? "[]" : v.Filters, ListFormat.Web) ?? [], v.GroupBy, v.GroupBy2, v.GroupDescending,
        v.BoardColumn, v.CalendarStart, v.CalendarEnd, ColumnValues.Parse(v.Card), ColumnValues.Parse(v.Totals), ColumnValues.Parse(v.Format), v.SortOrder,
        v.SortBy2, v.SortDescending2);

    // ------------------------------------------------------------------ columns

    public async Task<IReadOnlyList<ListColumnDto>> Handle(ListColumnsQuery q, CancellationToken ct)
    {
        var (list, _) = await access.LoadAsync(q.ListId, ct);
        await access.RightsAsync(list, ct);
        return (await access.ColumnsAsync(list.Id, ct)).Select(ToDto).ToList();
    }

    public async Task<Guid> Handle(SaveListColumnCommand cmd, CancellationToken ct)
    {
        var (list, site) = await access.LoadAsync(cmd.ListId, ct);
        await access.DemandManageAsync(list, ct);
        var all = await db.LibraryColumns.Where(c => c.LibraryId == list.Id && c.OwnerKind == ColumnOwnerKind.List).ToListAsync(ct);
        var column = cmd.Id is { } id ? all.FirstOrDefault(c => c.Id == id) ?? throw new NotFoundException("Không tìm thấy cột.") : null;
        var isNew = column is null;
        if (column is null)
        {
            if (all.Count >= MaxColumns) throw new AppException($"Danh sách có tối đa {MaxColumns} cột.");
            var baseKey = ColumnValues.KeyOf(cmd.Name);
            if (ListValues.IsSystem(baseKey) || baseKey == ListTemplates.TitleKey) baseKey = "cot_" + baseKey;
            var key = baseKey;
            for (var i = 2; all.Any(c => c.Key == key); i++) key = $"{baseKey}_{i}";
            column = schema.NewColumn(list, site, key, cmd.Name.Trim(), cmd.Type, (all.Count == 0 ? 0 : all.Max(c => c.SortOrder)) + 1);
            db.LibraryColumns.Add(column);
        }
        else if (column.Type != cmd.Type || column.Multi != cmd.Multi)
        {
            if (column.Key == ListTemplates.TitleKey) throw new AppException("Không đổi kiểu được cột Tiêu đề.");
            var hasData = await db.Database.SqlQueryRaw<bool>(
                $"SELECT EXISTS (SELECT 1 FROM lists.list_items WHERE tenant_id = {{1}} AND list_id = {{0}} AND values->'{column.Key}' IS NOT NULL) AS \"Value\"", list.Id, db.TenantId).FirstAsync(ct);
            if (hasData && column.Type != ColumnType.Calculated) throw new AppException("Cột đã có dữ liệu, không đổi kiểu được.");
        }
        var wasIndexed = column.IsIndexed && !isNew;
        var formulaChanged = column.Formula != cmd.Formula?.Trim() || column.ResultType != cmd.ResultType;
        column.Name = cmd.Name.Trim();
        column.Type = cmd.Type;
        column.Required = cmd.Required && cmd.Type != ColumnType.Calculated;
        column.Unique = cmd.Unique && cmd.Type is not (ColumnType.Calculated or ColumnType.MultiChoice or ColumnType.Tags or ColumnType.MultilineText) && !cmd.Multi;
        column.Validation = string.IsNullOrWhiteSpace(cmd.Validation) ? null : cmd.Validation.Trim();
        column.ValidationMessage = string.IsNullOrWhiteSpace(cmd.ValidationMessage) ? null : cmd.ValidationMessage.Trim();
        column.Choices = (cmd.Choices ?? []).Select(c => c.Trim()).Where(c => c.Length > 0).Distinct().ToList();
        column.CatalogId = cmd.Type == ColumnType.Catalog ? cmd.CatalogId : null;
        column.Description = string.IsNullOrWhiteSpace(cmd.Description) ? null : cmd.Description.Trim();
        column.Format = cmd.Format is { } f && f.ValueKind == JsonValueKind.Object ? ListFormat.CheckColumn(f) : null;
        column.TitleTranslations = cmd.TitleTranslations is { } tt && tt.ValueKind == JsonValueKind.Object ? ListFormat.CheckTranslations(tt) : null;
        column.Formula = string.IsNullOrWhiteSpace(cmd.Formula) ? null : cmd.Formula.Trim();
        column.ResultType = cmd.Type == ColumnType.Calculated ? cmd.ResultType : null;
        column.Multi = cmd.Multi;
        column.Currency = cmd.Type == ColumnType.Currency ? cmd.Currency : null;
        column.Hidden = cmd.Hidden && !column.Required;
        column.TermSetId = cmd.Type == ColumnType.Term ? cmd.TermSetId : null;
        if (cmd.SortOrder > 0) column.SortOrder = cmd.SortOrder;
        if (column.Key == ListTemplates.TitleKey) { column.Required = true; column.Hidden = false; }

        if (column.Type == ColumnType.Term && !await db.Catalogs.AnyAsync(c => c.Id == column.TermSetId, ct)) throw new AppException("Không tìm thấy tập thuật ngữ.");
        if (column.Type == ColumnType.Catalog && !await db.Catalogs.AnyAsync(c => c.Id == column.CatalogId, ct)) throw new AppException("Không tìm thấy danh mục.");
        if (column.Type == ColumnType.Lookup)
        {
            // A lookup reads a list of the same site the person can open (SharePoint: lists of the same site).
            var target = await db.Lists.AsNoTracking().FirstOrDefaultAsync(l => l.Id == cmd.LookupListId && l.SiteId == list.SiteId && l.DeletedAt == null, ct)
                         ?? throw new AppException("Danh sách tra cứu phải là danh sách của cùng site.");
            await access.RightsAsync(target, ct);
            var targetColumns = target.Id == list.Id ? all : await access.ColumnsAsync(target.Id, ct);
            var shown = string.IsNullOrWhiteSpace(cmd.LookupColumn) ? ListTemplates.TitleKey : cmd.LookupColumn;
            bool Lookable(string k) => k == "id" || targetColumns.Any(c => c.Key == k && c.Type is not (ColumnType.MultilineText or ColumnType.Lookup or ColumnType.MultiChoice or ColumnType.Tags) && !c.Multi);
            if (!Lookable(shown)) throw new AppException("Cột hiển thị của tra cứu không hợp lệ.");
            var extra = (cmd.LookupExtra ?? []).Distinct().Where(k => k != shown).ToList();
            if (extra.Count > 10 || extra.Any(k => !Lookable(k))) throw new AppException("Cột thêm của tra cứu không hợp lệ (tối đa 10).");
            column.LookupListId = target.Id;
            column.LookupColumn = shown;
            column.LookupExtra = JsonSerializer.Serialize(extra);
            column.LookupDelete = cmd.LookupDelete;
        }
        else { column.LookupListId = null; column.LookupColumn = null; column.LookupExtra = null; }

        var others = all.Where(c => c != column).ToList();
        if (column.Formula is not null)
            ListValues.CheckFormula(column.Formula, [.. others, column], calculated: column.Type == ColumnType.Calculated, ownKey: column.Type == ColumnType.Calculated ? column.Key : null);
        if (column.Type == ColumnType.Calculated) ListValues.CalculationOrder([.. others, column]); // refuses cycles
        column.DefaultValue = ListValues.CheckDefault(column, cmd.DefaultValue);

        // Unique columns are indexed (SharePoint requires it too); at most 20 indexes per list.
        column.IsIndexed = cmd.IsIndexed || column.Unique;
        if (column.IsIndexed && !wasIndexed && others.Count(c => c.IsIndexed) >= MaxIndexes) throw new AppException($"Danh sách có tối đa {MaxIndexes} cột được đánh chỉ mục.");
        if (column.Unique)
        {
            var duplicates = await db.Database.SqlQueryRaw<bool>(
                $"SELECT EXISTS (SELECT 1 FROM lists.list_items WHERE tenant_id = {{1}} AND list_id = {{0}} AND deleted_at IS NULL AND values->>'{column.Key}' IS NOT NULL GROUP BY lower(values->>'{column.Key}') HAVING count(*) > 1) AS \"Value\"",
                list.Id, db.TenantId).FirstAsync(ct);
            if (duplicates) throw new AppException("Cột đang có giá trị trùng nhau, không bật \"không cho trùng\" được.");
        }
        await db.SaveChangesAsync(ct);
        if (wasIndexed && !column.IsIndexed) await schema.DropIndexAsync(list, column, ct);
        if (column.IsIndexed) { if (wasIndexed) await schema.DropIndexAsync(list, column, ct); await schema.CreateIndexAsync(list, column, ct); }
        if (column.Type == ColumnType.Calculated && (formulaChanged || isNew))
            await store.RecalculateAllAsync(list, await access.ColumnsAsync(list.Id, ct), await access.ClockAsync(site, ct), ct);
        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceType.List, list.Id, list.Title, site.SpaceId, new { column = column.Key, type = column.Type, isNew }), ct);
        return column.Id;
    }

    public async Task<Unit> Handle(DeleteListColumnCommand cmd, CancellationToken ct)
    {
        var (list, site) = await access.LoadAsync(cmd.ListId, ct);
        await access.DemandManageAsync(list, ct);
        var all = await db.LibraryColumns.Where(c => c.LibraryId == list.Id && c.OwnerKind == ColumnOwnerKind.List).ToListAsync(ct);
        var column = all.FirstOrDefault(c => c.Id == cmd.Id) ?? throw new NotFoundException("Không tìm thấy cột.");
        if (column.Key == ListTemplates.TitleKey) throw new AppException("Không xoá được cột Tiêu đề.");
        // Formulas that use it would break: SharePoint refuses too.
        var users = all.Where(c => c != column && c.Formula is not null && FormulaUses(c.Formula, column)).Select(c => c.Name).ToList();
        if (ListSettings.Parse(list.Settings).Validation is { } v && FormulaUses(v, column)) users.Add("kiểm hợp lệ của danh sách");
        if (users.Count > 0) throw new ConflictException($"Cột đang được dùng trong công thức: {string.Join(", ", users)}.");
        if (column.IsIndexed) await schema.DropIndexAsync(list, column, ct);
        db.LibraryColumns.Remove(column);
        await db.SaveChangesAsync(ct);
        if (ListValues.SafeKey().IsMatch(column.Key))
            await db.Database.ExecuteSqlRawAsync($"UPDATE lists.list_items SET values = values - '{column.Key}' WHERE tenant_id = {{1}} AND list_id = {{0}} AND values ? '{column.Key}'", [list.Id, db.TenantId], ct);
        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceType.List, list.Id, list.Title, site.SpaceId, new { deletedColumn = column.Key }), ct);
        return Unit.Value;
    }

    private static bool FormulaUses(string formula, LibraryColumn c)
    {
        try
        {
            var refs = Formulas.FormulaParser.Columns(Formulas.FormulaParser.Parse(formula));
            return refs.Contains(c.Key) || refs.Contains(c.Name);
        }
        catch (Formulas.FormulaException) { return false; }
    }

    public async Task<Unit> Handle(ReorderListColumnsCommand cmd, CancellationToken ct)
    {
        var (list, _) = await access.LoadAsync(cmd.ListId, ct);
        await access.DemandManageAsync(list, ct);
        var columns = await db.LibraryColumns.Where(c => c.LibraryId == list.Id && c.OwnerKind == ColumnOwnerKind.List).ToListAsync(ct);
        var order = 1;
        foreach (var id in cmd.Order)
            if (columns.FirstOrDefault(c => c.Id == id) is { } c && c.Key != ListTemplates.TitleKey) c.SortOrder = order++;
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }

    // ------------------------------------------------------------------ views

    public async Task<IReadOnlyList<ListViewDto>> Handle(ListViewsQuery q, CancellationToken ct)
    {
        var (list, _) = await access.LoadAsync(q.ListId, ct);
        await access.RightsAsync(list, ct);
        var uid = access.UserId;
        return (await db.LibraryViews.AsNoTracking().Where(v => v.LibraryId == list.Id && (v.OwnerUserId == null || v.OwnerUserId == uid))
            .OrderBy(v => v.OwnerUserId != null).ThenBy(v => v.SortOrder).ThenBy(v => v.Name).ToListAsync(ct)).Select(ToDto).ToList();
    }

    public async Task<Guid> Handle(SaveListViewCommand cmd, CancellationToken ct)
    {
        var (list, site) = await access.LoadAsync(cmd.ListId, ct);
        var (rights, locked) = await access.RightsAsync(list, ct);
        if (!cmd.Personal && !rights.Has(AccessRight.ManageLists)) throw new ForbiddenException("Bạn chỉ tạo được dạng xem cá nhân.");
        if (locked) throw new AppException("Site đang ở chế độ chỉ đọc.", 423);
        var columns = (await access.ColumnsAsync(list.Id, ct)).ToDictionary(c => c.Key);
        bool Known(string? k) => k is null || ListValues.IsSystem(k) || columns.ContainsKey(k);
        var unknown = cmd.Columns.Concat([cmd.SortBy, cmd.SortBy2, cmd.GroupBy, cmd.GroupBy2, cmd.BoardColumn, cmd.CalendarStart, cmd.CalendarEnd]).Concat((cmd.Filters ?? []).Select(f => f.Column))
            .Where(k => !Known(k)).ToList();
        if (unknown.Count > 0) throw new AppException($"Dạng xem dùng cột không có: {string.Join(", ", unknown)}.");
        if (cmd.Kind == ViewKind.Board && (cmd.BoardColumn is null || columns.GetValueOrDefault(cmd.BoardColumn) is not { Type: ColumnType.Choice }))
            throw new AppException("Bảng Kanban cần một cột lựa chọn (một giá trị) làm cột chia.");
        if (cmd.Kind == ViewKind.Calendar && (cmd.CalendarStart is null || !IsDate(cmd.CalendarStart, columns) || (cmd.CalendarEnd is not null && !IsDate(cmd.CalendarEnd, columns))))
            throw new AppException("Dạng lịch cần cột ngày bắt đầu (và kết thúc) kiểu Ngày giờ.");
        var view = cmd.Id is { } id
            ? await db.LibraryViews.FirstOrDefaultAsync(v => v.Id == id && v.LibraryId == list.Id, ct) ?? throw new NotFoundException("Không tìm thấy dạng xem.")
            : null;
        if (view is not null && view.OwnerUserId is { } owner && owner != access.UserId) throw new NotFoundException("Không tìm thấy dạng xem.");
        if (view is not null && view.OwnerUserId is null && !rights.Has(AccessRight.ManageLists)) throw new ForbiddenException("Bạn không có quyền sửa dạng xem chung.");
        if (view is null)
        {
            view = new LibraryView { LibraryId = list.Id, WorkspaceId = site.SpaceId, CreatedAt = DateTime.UtcNow };
            db.LibraryViews.Add(view);
        }
        view.Name = cmd.Name.Trim();
        view.Kind = cmd.Kind;
        view.OwnerUserId = cmd.Personal ? access.UserId : null;
        view.Columns = cmd.Columns.Distinct().ToList();
        view.SortBy = cmd.SortBy;
        view.SortDescending = cmd.SortDescending;
        // "Then by" only after a first sort, on another column.
        view.SortBy2 = cmd.SortBy is null || cmd.SortBy2 == cmd.SortBy ? null : cmd.SortBy2;
        view.SortDescending2 = view.SortBy2 is not null && cmd.SortDescending2;
        view.Filters = JsonSerializer.Serialize(cmd.Filters ?? [], ListFormat.Web);
        view.GroupBy = cmd.GroupBy;
        view.GroupBy2 = cmd.GroupBy is null ? null : cmd.GroupBy2;
        view.GroupDescending = cmd.GroupDescending;
        view.BoardColumn = cmd.Kind == ViewKind.Board ? cmd.BoardColumn : null;
        view.CalendarStart = cmd.Kind == ViewKind.Calendar ? cmd.CalendarStart : null;
        view.CalendarEnd = cmd.Kind == ViewKind.Calendar ? cmd.CalendarEnd : null;
        view.Card = cmd.Card is { ValueKind: JsonValueKind.Object } card ? ListFormat.CheckCard(card, columns.Keys) : null;
        view.Totals = cmd.Totals is { ValueKind: JsonValueKind.Object } totals ? ListFormat.CheckTotals(totals, k => Known(k)) : null;
        view.Format = cmd.Format is { ValueKind: JsonValueKind.Object } format ? ListFormat.CheckView(format, k => Known(k)) : null;
        if (cmd.IsDefault && !cmd.Personal)
        {
            await db.LibraryViews.Where(v => v.LibraryId == list.Id && v.Id != view.Id && v.IsDefault).ExecuteUpdateAsync(u => u.SetProperty(v => v.IsDefault, false), ct);
            view.IsDefault = true;
        }
        else view.IsDefault = false;
        // The filters are checked by building the query once (unknown operators, bad values).
        var probe = new ListQuery(list, columns.Values, new ListQuery.Reader(access.UserId, [], false, false, true), await access.ClockAsync(site, ct));
        foreach (var f in cmd.Filters ?? []) probe.Filter(f);
        probe.SortOrder(cmd.SortBy, cmd.SortDescending);
        if (view.SortBy2 is not null) probe.SortOrder(view.SortBy2, view.SortDescending2);
        if (cmd.GroupBy is not null) probe.GroupExpr(cmd.GroupBy);
        if (view.GroupBy2 is not null) probe.GroupExpr(view.GroupBy2);
        await db.SaveChangesAsync(ct);
        if (!await db.LibraryViews.AnyAsync(v => v.LibraryId == list.Id && v.OwnerUserId == null && v.IsDefault, ct)
            && await db.LibraryViews.FirstOrDefaultAsync(v => v.LibraryId == list.Id && v.OwnerUserId == null, ct) is { } first)
        {
            first.IsDefault = true;
            await db.SaveChangesAsync(ct);
        }
        return view.Id;
    }

    private static bool IsDate(string key, IReadOnlyDictionary<string, LibraryColumn> columns) =>
        key is "createdAt" or "updatedAt" || columns.GetValueOrDefault(key) is { } c && (c.Type == ColumnType.DateTime || c is { Type: ColumnType.Calculated, ResultType: ColumnType.DateTime });

    public async Task<Unit> Handle(DeleteListViewCommand cmd, CancellationToken ct)
    {
        var (list, _) = await access.LoadAsync(cmd.ListId, ct);
        var (rights, _) = await access.RightsAsync(list, ct);
        var view = await db.LibraryViews.FirstOrDefaultAsync(v => v.Id == cmd.Id && v.LibraryId == list.Id, ct) ?? throw new NotFoundException("Không tìm thấy dạng xem.");
        if (view.OwnerUserId is { } owner ? owner != access.UserId : !rights.Has(AccessRight.ManageLists)) throw new ForbiddenException("Bạn không có quyền xoá dạng xem này.");
        if (view.OwnerUserId is null && await db.LibraryViews.CountAsync(v => v.LibraryId == list.Id && v.OwnerUserId == null, ct) <= 1)
            throw new AppException("Danh sách cần ít nhất một dạng xem chung.");
        db.LibraryViews.Remove(view);
        await db.SaveChangesAsync(ct);
        if (view.IsDefault && await db.LibraryViews.FirstOrDefaultAsync(v => v.LibraryId == list.Id && v.OwnerUserId == null, ct) is { } next)
        {
            next.IsDefault = true;
            await db.SaveChangesAsync(ct);
        }
        return Unit.Value;
    }

    // ------------------------------------------------------------------ form

    public async Task<ListFormDto> Handle(GetListFormQuery q, CancellationToken ct)
    {
        var (list, _) = await access.LoadAsync(q.ListId, ct);
        await access.RightsAsync(list, ct);
        var form = await db.ListForms.AsNoTracking().FirstOrDefaultAsync(f => f.ListId == list.Id && f.ContentTypeId == null && f.DeletedAt == null, ct);
        return new ListFormDto(ColumnValues.Parse(form?.Layout ?? "{}") ?? default, (await access.ColumnsAsync(list.Id, ct)).Select(ToDto).ToList(), list.Title);
    }

    public async Task<Unit> Handle(SaveListFormCommand cmd, CancellationToken ct)
    {
        var (list, site) = await access.LoadAsync(cmd.ListId, ct);
        await access.DemandManageAsync(list, ct);
        var columns = await access.ColumnsAsync(list.Id, ct);
        var layout = ListFormat.CheckForm(cmd.Layout, columns);
        var form = await db.ListForms.FirstOrDefaultAsync(f => f.ListId == list.Id && f.ContentTypeId == null && f.DeletedAt == null, ct);
        if (form is null) db.ListForms.Add(form = new ListForm { ListId = list.Id, TenantId = list.TenantId });
        form.Layout = layout;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceType.List, list.Id, list.Title, site.SpaceId, new { form = true }), ct);
        return Unit.Value;
    }

    public async Task<FormEvaluation> Handle(EvaluateListFormCommand cmd, CancellationToken ct)
    {
        var (list, site) = await access.LoadAsync(cmd.ListId, ct);
        await access.RightsAsync(list, ct);
        return await EvaluateAsync(db, access, list, site, cmd.Values, ct);
    }

    /// <summary>Shared with the public form: conditions and calculated values on what was typed so far (invalid values count as blank).</summary>
    public static async Task<FormEvaluation> EvaluateAsync(IAppDbContext db, ListAccess access, SiteList list, Site site, IReadOnlyDictionary<string, JsonElement> input, CancellationToken ct)
    {
        var columns = await access.ColumnsAsync(list.Id, ct);
        var clock = await access.ClockAsync(site, ct);
        var values = new JsonObject();
        foreach (var c in columns.Where(c => c.Type != ColumnType.Calculated && input.ContainsKey(c.Key)))
        {
            try
            {
                var copy = new LibraryColumn { Name = c.Name, Type = c.Type, Choices = c.Choices, Multi = c.Multi };
                var (json, _, _, _) = ColumnValues.Normalize(copy, input[c.Key]);
                if (json != "null") values[c.Key] = JsonNode.Parse(json);
            }
            catch (AppException) { }
        }
        var fields = new ListValues.ItemFields(0, clock.UtcNow, clock.UtcNow, null, null);
        ListValues.Calculate(columns, values, fields, clock);
        var map = ListValues.FormulaColumns(columns, values, fields, clock);
        var form = await db.ListForms.AsNoTracking().FirstOrDefaultAsync(f => f.ListId == list.Id && f.ContentTypeId == null && f.DeletedAt == null, ct);
        var visible = new Dictionary<string, bool>();
        if (form is not null && JsonNode.Parse(form.Layout)?["conditions"] is JsonObject conditions)
            foreach (var (key, formula) in conditions)
                if (formula?.GetValueKind() == JsonValueKind.String)
                    visible[key] = ListValues.Passes(formula.GetValue<string>(), map, clock, null);
        var calculated = columns.Where(c => c.Type == ColumnType.Calculated)
            .ToDictionary(c => c.Key, c => values[c.Key] is { } v ? (JsonElement?)JsonSerializer.SerializeToElement(v) : null);
        return new FormEvaluation(visible, calculated);
    }

    // ------------------------------------------------------------------ rules

    public async Task<IReadOnlyList<ListRuleDto>> Handle(ListRulesQuery q, CancellationToken ct)
    {
        var (list, _) = await access.LoadAsync(q.ListId, ct);
        var (rights, _) = await access.RightsAsync(list, ct);
        var uid = access.UserId;
        var manage = rights.Has(AccessRight.ManageLists);
        // People see their own alerts; list managers also see (and manage) the list's rules.
        return (await db.ListRules.AsNoTracking().Where(r => r.ListId == list.Id && r.DeletedAt == null && (r.OwnerUserId == uid || (manage && r.OwnerUserId == null)))
                .OrderBy(r => r.CreatedAt).ToListAsync(ct))
            .Select(r => new ListRuleDto(r.Id, r.Name, r.Trigger, ColumnValues.Parse(r.Condition) ?? default, r.Action, ColumnValues.Parse(r.Recipients) ?? default, r.Enabled, r.OwnerUserId is not null))
            .ToList();
    }

    public async Task<Guid> Handle(SaveListRuleCommand cmd, CancellationToken ct)
    {
        var (list, site) = await access.LoadAsync(cmd.ListId, ct);
        var (rights, locked) = await access.RightsAsync(list, ct);
        if (locked) throw new AppException("Site đang ở chế độ chỉ đọc.", 423);
        if (!cmd.Personal && !rights.Has(AccessRight.ManageLists)) throw new ForbiddenException("Bạn chỉ đặt được thông báo cho chính mình.");
        if (cmd.Personal && cmd.Action != ListRuleAction.Notify) throw new AppException("Thông báo cá nhân chỉ gửi cho chính bạn.");
        var columns = (await access.ColumnsAsync(list.Id, ct)).ToDictionary(c => c.Key);
        var cond = RuleCondition.Parse(cmd.Condition.ValueKind == JsonValueKind.Object ? cmd.Condition.GetRawText() : "{}");
        var target = RuleTarget.Parse(cmd.Recipients.ValueKind == JsonValueKind.Object ? cmd.Recipients.GetRawText() : "{}");
        if (cond.Column is not null && !columns.ContainsKey(cond.Column)) throw new AppException($"Quy tắc dùng cột không có: {cond.Column}.");
        if (cmd.Trigger == ListRuleTrigger.DateReached && (cond.Column is null || columns[cond.Column].Type != ColumnType.DateTime))
            throw new AppException("Quy tắc \"tới ngày\" cần một cột Ngày giờ.");
        if (Math.Abs(cond.OffsetDays) > 365) throw new AppException("Số ngày trước/sau tối đa 365.");
        if (cmd.Action == ListRuleAction.SetValue)
        {
            if (target.Column is null || !columns.TryGetValue(target.Column, out var col) || col.Type == ColumnType.Calculated)
                throw new AppException("Chọn cột được đặt giá trị.");
            if (cmd.Trigger is ListRuleTrigger.ItemDeleted or ListRuleTrigger.DateReached) throw new AppException("Đặt giá trị chỉ dùng khi mục được tạo hoặc cột đổi.");
            ColumnValues.Normalize(new LibraryColumn { Name = col.Name, Type = col.Type, Choices = col.Choices, Multi = col.Multi }, target.Value ?? default);
        }
        else if (!cmd.Personal && target.UserIds.Count == 0 && target.PersonColumn is null) throw new AppException("Chọn người nhận thông báo.");
        if (target.PersonColumn is not null && columns.GetValueOrDefault(target.PersonColumn) is not { Type: ColumnType.Person }) throw new AppException("Cột người nhận phải là cột Người.");
        if (target.UserIds.Count > 50) throw new AppException("Tối đa 50 người nhận.");
        var rule = cmd.Id is { } id
            ? await db.ListRules.FirstOrDefaultAsync(r => r.Id == id && r.ListId == list.Id && r.DeletedAt == null, ct) ?? throw new NotFoundException("Không tìm thấy quy tắc.")
            : null;
        if (rule is not null && (rule.OwnerUserId is { } owner ? owner != access.UserId : !rights.Has(AccessRight.ManageLists))) throw new NotFoundException("Không tìm thấy quy tắc.");
        if (rule is null)
        {
            if (await db.ListRules.CountAsync(r => r.ListId == list.Id && r.DeletedAt == null, ct) >= 200) throw new AppException("Danh sách có tối đa 200 quy tắc.");
            db.ListRules.Add(rule = new ListRule { ListId = list.Id, TenantId = list.TenantId });
        }
        rule.Name = string.IsNullOrWhiteSpace(cmd.Name) ? null : cmd.Name.Trim();
        rule.Trigger = cmd.Trigger;
        rule.Condition = cmd.Condition.ValueKind == JsonValueKind.Object ? cmd.Condition.GetRawText() : "{}";
        rule.Action = cmd.Action;
        // A personal alert is about its owner only.
        rule.Recipients = cmd.Personal ? JsonSerializer.Serialize(new { email = target.Email }) : cmd.Recipients.GetRawText();
        rule.Enabled = cmd.Enabled;
        rule.OwnerUserId = cmd.Personal ? access.UserId : null;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditAction.ConfigChange, ResourceType.List, list.Id, list.Title, site.SpaceId, new { rule = rule.Id, rule.Trigger, rule.Action, personal = cmd.Personal }), ct);
        return rule.Id;
    }

    public async Task<Unit> Handle(DeleteListRuleCommand cmd, CancellationToken ct)
    {
        var (list, _) = await access.LoadAsync(cmd.ListId, ct);
        var (rights, _) = await access.RightsAsync(list, ct);
        var rule = await db.ListRules.FirstOrDefaultAsync(r => r.Id == cmd.Id && r.ListId == list.Id && r.DeletedAt == null, ct) ?? throw new NotFoundException("Không tìm thấy quy tắc.");
        if (rule.OwnerUserId is { } owner ? owner != access.UserId : !rights.Has(AccessRight.ManageLists)) throw new NotFoundException("Không tìm thấy quy tắc.");
        rule.DeletedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }
}
