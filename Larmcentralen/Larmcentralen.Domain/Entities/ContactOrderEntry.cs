namespace Larmcentralen.Domain.Entities;

/// <summary>Where a "Vem ringer man?" order belongs. The most specific one that has people wins: Alarm, then Equipment, then Area.</summary>
public enum ContactScope
{
    /// <summary>An avdelning: the default order for everything on it.</summary>
    Area,
    /// <summary>A unit: its own order instead of the avdelning's.</summary>
    Equipment,
    /// <summary>One unit's alarm: its own order instead of the unit's or avdelning's.</summary>
    Alarm
}

/// <summary>
/// One person's place in a "Vem ringer man?" order. Exactly one of <see cref="AreaId"/>, <see cref="EquipmentId"/> and
/// <see cref="AlarmId"/> is set (a check constraint holds it). Each is a real foreign key with cascade delete, so an
/// erased avdelning, unit or alarm takes its order with it; moving one to the bin (Papperskorg) leaves the rows, so
/// restoring brings the order back. Removing the contact removes all its places. <see cref="Position"/> is 0 for the
/// person called first.
/// </summary>
public class ContactOrderEntry
{
    public int Id { get; set; }
    public int ContactId { get; set; }
    public Contact Contact { get; set; } = null!;
    public int? AreaId { get; set; }
    public int? EquipmentId { get; set; }
    public int? AlarmId { get; set; }
    public int Position { get; set; }

    public ContactScope Scope => AlarmId is not null ? ContactScope.Alarm : EquipmentId is not null ? ContactScope.Equipment : ContactScope.Area;
    public int ScopeId => AlarmId ?? EquipmentId ?? AreaId ?? 0;

    public static ContactOrderEntry For(ContactScope scope, int scopeId, int contactId, int position) => scope switch
    {
        ContactScope.Area => new() { AreaId = scopeId, ContactId = contactId, Position = position },
        ContactScope.Equipment => new() { EquipmentId = scopeId, ContactId = contactId, Position = position },
        _ => new() { AlarmId = scopeId, ContactId = contactId, Position = position }
    };
}
