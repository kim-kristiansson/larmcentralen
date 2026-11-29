namespace Larmcentralen.Application.DTOs;

/// <summary>A person in a "Vem ringer man?" order. <see cref="Phone"/> is in +46 form.</summary>
public record ContactInOrderDto(int ContactId, string Name, string RoleName, string Phone, string? Note);

/// <summary>
/// The order for one avdelning, unit or alarm. <see cref="Scope"/> is "Area", "Equipment" or "Alarm".
/// <see cref="Contacts"/> is this place's own order (empty: it inherits). <see cref="Inherited"/> is what it inherits
/// otherwise: for a unit its avdelning's order, for an alarm its unit's own order or else the avdelning's; null for an
/// avdelning, which is the default itself.
/// </summary>
public record ContactOrderDto(string Scope, int ScopeId, string Title, List<ContactInOrderDto> Contacts, ContactOrderSourceDto? Inherited);

/// <summary>Where an inherited order comes from, and the people in it (may be empty).</summary>
public record ContactOrderSourceDto(string Scope, int ScopeId, string Title, List<ContactInOrderDto> Contacts);

/// <summary>A new order: the contacts, first called first. Empty removes a unit's or alarm's own order (it inherits).</summary>
public record SetContactOrderDto(List<int> ContactIds);

/// <summary>
/// One place a contact has: <see cref="Position"/> is 1 for the person called first. <see cref="NextName"/> is the
/// person right after, who moves up when this one goes. For a unit or alarm <see cref="UnitTitle"/> is the unit.
/// </summary>
public record ContactUsageDto(string Scope, int ScopeId, string Title, int Position, string? NextName, string? UnitTitle = null);

/// <summary>
/// Who to call for an alarm, most specific order first: the alarm's own, else its unit's, else its avdelning's.
/// <see cref="Scope"/> is null (and the list empty) when none of them has anyone.
/// </summary>
public record ResolvedContactsDto(string? Scope, int? ScopeId, string? Title, List<ContactInOrderDto> Contacts);

/// <summary>Copies an alarm's own order once to the same code on other units of the same type (their own order is replaced).</summary>
public record CopyContactOrderDto(List<int>? AlarmIds);
