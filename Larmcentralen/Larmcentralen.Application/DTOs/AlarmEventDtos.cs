namespace Larmcentralen.Application.DTOs;

/// <summary>An alarm that came in by SMS, as it was then. Listed under Aviseringar in the apps.</summary>
public record AlarmEventDto(int Id, int AlarmId, DateTime ReceivedAt, string Severity, string EquipmentTitle, string AlarmCode,
    string Title, string? Description);

/// <summary>
/// Events and the highest event id there has been. After an id they come oldest first; as the latest, newest first.
/// An app that has seen nothing yet asks without an id and only gets <see cref="LatestId"/>, so it starts from now.
/// </summary>
public record AlarmEventsDto(List<AlarmEventDto> Events, int LatestId);
