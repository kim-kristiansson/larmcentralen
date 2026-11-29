using Larmcentralen.Application.DTOs;
using Larmcentralen.Application.Interfaces;
using Larmcentralen.Domain.Entities;
using Larmcentralen.Domain.Interfaces;

namespace Larmcentralen.Application.Services;

/// <summary>
/// "Vem ringer man?": the order contacts are called in. Three levels, and the most specific one with people wins: an
/// alarm's own order, else its unit's, else its avdelning's (the default). Admin only for now; operators get the
/// resolved list later (<see cref="ResolveForAlarmAsync"/>).
/// </summary>
public class ContactOrderService(
    IContactOrderRepository orders,
    IContactRepository contacts,
    IAreaRepository areas,
    IEquipmentRepository equipment,
    IAlarmRepository alarms) : IContactOrderService
{
    public async Task<ContactOrderDto?> GetAsync(ContactScope scope, int scopeId)
    {
        var place = await FindAsync(scope, scopeId);
        if (place is null) return null;
        var own = ToDtos(await orders.GetAsync(scope, scopeId));
        return new ContactOrderDto(scope.ToString(), scopeId, place.Title, own, await InheritedAsync(place));
    }

    public async Task<WriteResult<ContactOrderDto>> SetAsync(ContactScope scope, int scopeId, IReadOnlyList<int> contactIds)
    {
        if (await FindAsync(scope, scopeId) is null) return WriteResult<ContactOrderDto>.NotFound();
        if (contactIds.Distinct().Count() != contactIds.Count)
            return WriteResult<ContactOrderDto>.Invalid("Samma person kan bara stå en gång i ordningen.");
        var known = (await contacts.GetAllAsync()).Select(c => c.Id).ToHashSet();
        if (contactIds.Any(id => !known.Contains(id)))
            return WriteResult<ContactOrderDto>.Invalid("En av kontakterna finns inte längre. Ladda om sidan.");

        await orders.ReplaceAsync(scope, scopeId, contactIds);
        return WriteResult<ContactOrderDto>.Ok((await GetAsync(scope, scopeId))!);
    }

    public async Task<WriteResult<ContactOrderDto>> AddAsync(ContactScope scope, int scopeId, int contactId)
    {
        if (await FindAsync(scope, scopeId) is null) return WriteResult<ContactOrderDto>.NotFound();
        if (await contacts.GetByIdAsync(contactId) is null)
            return WriteResult<ContactOrderDto>.Invalid("Kontakten finns inte längre. Ladda om sidan.");
        await orders.ChangeAsync(scope, scopeId, ids => ids.Contains(contactId) ? ids : [.. ids, contactId]);
        return WriteResult<ContactOrderDto>.Ok((await GetAsync(scope, scopeId))!);
    }

    public async Task<WriteResult<ContactOrderDto>> RemoveAsync(ContactScope scope, int scopeId, int contactId)
    {
        if (await FindAsync(scope, scopeId) is null) return WriteResult<ContactOrderDto>.NotFound();
        await orders.ChangeAsync(scope, scopeId, ids => ids.Where(id => id != contactId).ToList());
        return WriteResult<ContactOrderDto>.Ok((await GetAsync(scope, scopeId))!);
    }

    public async Task<WriteResult<List<int>>> CopyAlarmOrderAsync(int alarmId, IReadOnlyList<int>? targetAlarmIds)
    {
        var (source, targets, error) = await SameCodeTargets.ResolveAsync(alarms, alarmId, targetAlarmIds);
        if (source is null) return WriteResult<List<int>>.NotFound();
        if (error is not null) return WriteResult<List<int>>.Invalid(error);

        var own = (await orders.GetAsync(ContactScope.Alarm, alarmId)).OrderBy(e => e.Position).ThenBy(e => e.Id)
            .Select(e => e.ContactId).ToList();
        if (own.Count == 0)
            return WriteResult<List<int>>.Invalid("Larmet har ingen egen ordning att kopiera. Det ärver sin ordning.");

        foreach (var target in targets)
        {
            var result = await SetAsync(ContactScope.Alarm, target.Id, own);
            if (result.Status != WriteStatus.Ok) return new WriteResult<List<int>>(result.Status, Error: result.Error);
        }
        return WriteResult<List<int>>.Ok(targets.Select(t => t.Id).Order().ToList());
    }

    public async Task<List<ContactUsageDto>?> GetUsageAsync(int contactId)
    {
        if (await contacts.GetByIdAsync(contactId) is null) return null;

        var result = new List<(ContactScope Scope, ContactUsageDto Usage)>();
        foreach (var entry in await orders.GetForContactAsync(contactId))
        {
            var place = await FindAsync(entry.Scope, entry.ScopeId);
            if (place is null) continue;
            var list = await orders.GetAsync(entry.Scope, entry.ScopeId);
            var index = list.FindIndex(e => e.ContactId == contactId);
            var next = index + 1 < list.Count ? list[index + 1].Contact.Name : null;
            result.Add((entry.Scope, new ContactUsageDto(entry.Scope.ToString(), entry.ScopeId, place.Title, index + 1, next, place.UnitTitle)));
        }
        return result
            .OrderBy(r => r.Scope)
            .ThenBy(r => r.Usage.Position)
            .ThenBy(r => r.Usage.Title, StringComparer.CurrentCultureIgnoreCase)
            .Select(r => r.Usage)
            .ToList();
    }

    public async Task<ResolvedContactsDto?> ResolveForAlarmAsync(int alarmId)
    {
        var alarm = await alarms.GetByIdWithDetailsAsync(alarmId);
        if (alarm is null) return null;
        var unit = alarm.Equipment;
        return Resolve(
        [
            (ContactScope.Alarm, alarm.Id, AlarmTitle(alarm), await orders.GetAsync(ContactScope.Alarm, alarm.Id)),
            (ContactScope.Equipment, unit.Id, unit.Title, await orders.GetAsync(ContactScope.Equipment, unit.Id)),
            (ContactScope.Area, unit.AreaId, AreaTitle(unit.Area), await orders.GetAsync(ContactScope.Area, unit.AreaId)),
        ]);
    }

    /// <summary>
    /// The first level with anyone in it wins, in the order given (most specific first). An empty level is no order of
    /// its own: it falls through to the next. Nobody anywhere gives an empty list with no scope.
    /// </summary>
    public static ResolvedContactsDto Resolve(IEnumerable<(ContactScope Scope, int Id, string Title, List<ContactOrderEntry> Entries)> levels)
    {
        foreach (var (scope, id, title, entries) in levels)
            if (entries.Count > 0)
                return new ResolvedContactsDto(scope.ToString(), id, title, ToDtos(entries));
        return new ResolvedContactsDto(null, null, null, []);
    }

    /// <summary>What a unit or alarm inherits: the nearest level above it that applies (a unit's order only if it has people).</summary>
    private async Task<ContactOrderSourceDto?> InheritedAsync(Place place)
    {
        if (place.Scope == ContactScope.Area) return null;
        if (place.Scope == ContactScope.Alarm)
        {
            var unitOrder = await orders.GetAsync(ContactScope.Equipment, place.UnitId);
            if (unitOrder.Count > 0)
                return new ContactOrderSourceDto(nameof(ContactScope.Equipment), place.UnitId, place.UnitTitle!, ToDtos(unitOrder));
        }
        return new ContactOrderSourceDto(nameof(ContactScope.Area), place.AreaId, place.AreaTitle,
            ToDtos(await orders.GetAsync(ContactScope.Area, place.AreaId)));
    }

    private sealed record Place(ContactScope Scope, string Title, int AreaId, string AreaTitle, int UnitId = 0, string? UnitTitle = null);

    /// <summary>The avdelning, unit or alarm (not in the bin), with what is above it; null when there is none.</summary>
    private async Task<Place?> FindAsync(ContactScope scope, int id)
    {
        switch (scope)
        {
            case ContactScope.Area:
                return await areas.GetByIdWithEquipmentAsync(id) is { } area
                    ? new Place(scope, AreaTitle(area), area.Id, AreaTitle(area))
                    : null;
            case ContactScope.Equipment:
                return await equipment.GetByIdWithDetailsAsync(id) is { } unit
                    ? new Place(scope, unit.Title, unit.AreaId, AreaTitle(unit.Area), unit.Id, unit.Title)
                    : null;
            default:
                return await alarms.GetByIdWithDetailsAsync(id) is { } alarm
                    ? new Place(scope, AlarmTitle(alarm), alarm.Equipment.AreaId, AreaTitle(alarm.Equipment.Area), alarm.EquipmentId, alarm.Equipment.Title)
                    : null;
        }
    }

    private static string AreaTitle(Area area) => string.IsNullOrWhiteSpace(area.DisplayName) ? area.Title : area.DisplayName;

    /// <summary>"M200.4 Temperatur för hög", or the text alone for an alarm without a code.</summary>
    private static string AlarmTitle(Alarm alarm) => alarm.AlarmCode?.Code is { } code ? $"{code} {alarm.Title}" : alarm.Title;

    private static List<ContactInOrderDto> ToDtos(IEnumerable<ContactOrderEntry> entries)
        => entries.OrderBy(e => e.Position).ThenBy(e => e.Id)
            .Select(e => new ContactInOrderDto(e.ContactId, e.Contact.Name, e.Contact.Role?.Name ?? "", e.Contact.Phone, e.Contact.Note))
            .ToList();
}
