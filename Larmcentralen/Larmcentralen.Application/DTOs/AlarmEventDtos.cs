namespace Larmcentralen.Application.DTOs;

/// <summary>An alarm that came in by SMS, as it was then. The apps show it as a notification.</summary>
public record AlarmEventDto(int Id, int AlarmId, DateTime ReceivedAt, string Severity, string EquipmentTitle, string AlarmCode,
    string Title, string? Description);

/// <summary>
/// New events, oldest first, and the highest event id there has been. An app that has seen nothing yet only gets
/// <see cref="LatestId"/>, so it starts from now. With more than a page waiting, it asks again from the last event.
/// </summary>
public record AlarmEventsDto(List<AlarmEventDto> Events, int LatestId);
