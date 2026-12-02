using Larmcentralen.Application.DTOs;

namespace Larmcentralen.Application.Interfaces;

public interface IAreaService
{
    Task<List<AreaDto>> GetAllAsync();
    Task<AreaDto?> GetByIdAsync(int id);
    Task<WriteResult<AreaDto>> CreateAsync(CreateAreaDto dto);
    Task<WriteResult<AreaDto>> UpdateAsync(int id, UpdateAreaDto dto);
}

public interface IEquipmentService
{
    Task<List<EquipmentDto>> GetAllAsync(int? areaId);
    Task<EquipmentDto?> GetByIdAsync(int id);
    Task<WriteResult<EquipmentDto>> CreateAsync(CreateEquipmentDto dto);
    Task<WriteResult<EquipmentDto>> UpdateAsync(int id, UpdateEquipmentDto dto);
    Task<WriteResult<EquipmentDto>> DeleteAsync(int id);
}

public interface IAlarmService
{
    Task<List<AlarmListDto>> SearchAsync(string? search, int? equipmentId, int? areaId, string? severity, int skip = 0, int take = 10);
    Task<AlarmDto?> GetByIdAsync(int id);
    Task<AlarmWriteResult> CreateAsync(CreateAlarmDto dto);
    Task<AlarmWriteResult> UpdateAsync(int id, UpdateAlarmDto dto);
    Task<bool> DeleteAsync(int id);
    Task<List<AlarmListDto>> GetByIdsAsync(List<int> ids);

    /// <summary>
    /// "Ändra även på": copies the given fields once to the same code on other units of the same type. Every target is
    /// checked first (NotFound for an unknown source, Invalid when any target fails); nothing is copied unless all pass.
    /// Returns the ids of the alarms changed.
    /// </summary>
    Task<WriteResult<List<int>>> CopyToAsync(int sourceId, CopyAlarmFieldsDto dto);
}

public interface ISolutionService
{
    Task<List<SolutionDto>> GetByAlarmIdAsync(int alarmId);
    Task<SolutionDto?> GetByIdAsync(int id);
    Task<SolutionWriteResult> CreateAsync(CreateSolutionDto dto);
    Task<SolutionWriteResult> UpdateAsync(int id, UpdateSolutionDto dto);
    Task<SolutionWriteResult> DeleteAsync(int id);
    Task<SolutionWriteResult> UnlinkAsync(int alarmId, int solutionId);
    Task<SolutionWriteResult> DetachAsync(int alarmId, int solutionId);
}
/// <summary>The bin (Papperskorg) for removed avdelningar and units. See TrashService.</summary>
public interface ITrashService
{
    /// <summary>What removing it would take with it. Null when it does not exist.</summary>
    Task<TrashPreviewDto?> PreviewAsync(int? areaId, int? equipmentId);

    /// <summary>Moves an avdelning (areaId) or a unit (equipmentId) to the bin with everything below it.</summary>
    Task<WriteResult<TrashItemDto>> MoveToTrashAsync(int? areaId, int? equipmentId, DateTime? now = null);

    Task<List<TrashItemDto>> GetAllAsync();

    /// <summary>Brings a removal back. 409 when its avdelning is in the bin too, or a unit with its name was added since.</summary>
    Task<WriteResult<TrashItemDto>> RestoreAsync(int batchId);

    /// <summary>Erases a removal for good, now. False when it does not exist.</summary>
    Task<bool> EraseAsync(int batchId);

    /// <summary>Erases every removal older than the retention period. Returns how many.</summary>
    Task<int> EraseExpiredAsync(DateTime now);
}

public interface ISyncService
{
    Task<SyncSnapshotDto> GetSnapshotAsync();
}

public interface IAlarmCodeService
{
    Task<List<AlarmCodeDto>> GetAllAsync();
    Task<(WriteStatus Status, AlarmCodeDto? Code, string? Error)> CreateAsync(CreateAlarmCodeDto dto);
}

public interface ISmsSettingsService
{
    Task<SmsSettingsDto> GetAsync();

    /// <summary>Normalises and saves the numbers. Invalid (with a Swedish reason) for a number that isn't Swedish.</summary>
    Task<WriteResult<SmsSettingsDto>> UpdateAsync(UpdateSmsSettingsDto dto, DateTime? now = null);

    /// <summary>Accepted only from a configured sender to the configured 46elks number.</summary>
    Task<SmsCheck> CheckIncomingAsync(string? from, string? to);

    /// <summary>Keeps the result of "Testa anslutningen", shown until the login or the 46elks number changes.</summary>
    Task RecordTestAsync(bool ok, List<string> messages, DateTime? now = null);

    /// <summary>Keeps what happened to the SMS: as the last SMS, and in the incoming log (Inkomna SMS).</summary>
    Task RecordAsync(SmsReceived sms, DateTime? now = null);

    /// <summary>
    /// The latest <paramref name="latest"/> incoming SMS (1 to <c>IncomingPageSize</c>), newest first, optionally of one result
    /// ("Accepted", "Unrecognised", "Rejected"); null when <paramref name="result"/> is none of them.
    /// </summary>
    Task<IncomingSmsListDto?> GetIncomingAsync(int latest, string? result = null);

    /// <summary>The 46elks number and where fetching from 46elks' SMS history stopped last time.</summary>
    /// <summary>
    /// The company's own 46elks login saved under SMS-larm, decrypted; null when none is saved. Throws
    /// InvalidOperationException (Swedish message) when the saved password can't be decrypted.
    /// </summary>
    Task<ElksLogin?> GetElksLoginAsync();

    Task<SmsFetchState> GetFetchStateAsync();

    /// <summary>Keeps when 46elks was last asked and how it went; moves the fetch mark forward (never back).</summary>
    Task RecordFetchAsync(DateTime at, DateTime? fetchedUntil, string? error);

    /// <summary>The kept SMS that didn't match, newest first.</summary>
    Task<List<UnrecognisedSmsDto>> GetUnrecognisedAsync();

    /// <summary>Removes one or, when <paramref name="id"/> is null, all. False when the one wasn't there.</summary>
    Task<bool> DeleteUnrecognisedAsync(int? id);

    /// <summary>Removes one turned-away SMS from the log or, when <paramref name="id"/> is null, all. False when the one wasn't there.</summary>
    Task<bool> DeleteRejectedAsync(int? id);
}

/// <summary>Encrypts secrets kept in the database (the 46elks password). Implemented by the API.</summary>
public interface ISecretProtector
{
    string Protect(string secret);

    /// <summary>Null when it can't be decrypted (for example the server's keys were lost).</summary>
    string? Unprotect(string protectedSecret);
}

/// <summary>Contact people and their roles. Admin only.</summary>
public interface IContactService
{
    Task<List<ContactRoleDto>> GetRolesAsync();
    Task<WriteResult<ContactRoleDto>> CreateRoleAsync(SaveContactRoleDto dto);
    Task<WriteResult<ContactRoleDto>> UpdateRoleAsync(int id, SaveContactRoleDto dto);

    /// <summary>Conflict (value: the names of the people who have it) while any contact has the role.</summary>
    Task<WriteResult<List<string>>> DeleteRoleAsync(int id);

    Task<List<ContactDto>> GetContactsAsync();
    Task<ContactDto?> GetContactAsync(int id);
    Task<WriteResult<ContactDto>> CreateContactAsync(SaveContactDto dto);
    Task<WriteResult<ContactDto>> UpdateContactAsync(int id, SaveContactDto dto);
    Task<bool> DeleteContactAsync(int id);
}

/// <summary>Unit types (Enhetstyper) and the prefix rules that pick a new unit's type. Writes are admin only.</summary>
public interface IEquipmentTypeService
{
    Task<List<EquipmentTypeDto>> GetAllAsync();
    Task<EquipmentTypeDto?> GetByIdAsync(int id);
    Task<WriteResult<EquipmentTypeDto>> CreateAsync(SaveEquipmentTypeDto dto);

    /// <summary>A new name is given to the type's units in the same save.</summary>
    Task<WriteResult<EquipmentTypeDto>> UpdateAsync(int id, SaveEquipmentTypeDto dto);

    /// <summary>Moves the type's units to Övrigt; the value is how many. Övrigt itself can't be removed.</summary>
    Task<WriteResult<int>> DeleteAsync(int id);
}

/// <summary>Alarms that came in by SMS, kept a year for Aviseringar and Statistik in the apps.</summary>
public interface IAlarmEventService
{
    /// <summary>Keeps a new event and prunes those older than a year. Returns the kept event.</summary>
    Task<AlarmEventDto> RecordAsync(int alarmId, string severity, string equipmentTitle, string alarmCode, string title, string? description,
        DateTime? now = null);

    /// <summary>
    /// Events after <paramref name="afterId"/>, oldest first, at most <see cref="Services.AlarmEventService.PageSize"/>.
    /// Null gives no events, only the latest id.
    /// </summary>
    Task<AlarmEventsDto> GetAsync(int? afterId);

    /// <summary>The latest <paramref name="count"/> events (1 to 100), newest first.</summary>
    Task<AlarmEventsDto> GetLatestAsync(int count);
}

/// <summary>Statistik counted from the alarm events (kept a year). Read only.</summary>
public interface IStatisticsService
{
    /// <summary>
    /// The last <paramref name="days"/> days (1 to 365) up to <paramref name="now"/> (default: now), compared with the
    /// days before. <paramref name="areaId"/> keeps one avdelning, <paramref name="equipmentTypeId"/> one unit type
    /// (Övrigt also takes units without a type). Null when the unit type does not exist.
    /// </summary>
    Task<StatisticsDto?> GetAsync(int days, int? areaId, int? equipmentTypeId, DateTime? now = null);

    /// <summary>
    /// One unit over the last <paramref name="days"/> days, with the other units of its type. Null when the unit does not
    /// exist or is in the bin.
    /// </summary>
    Task<UnitStatisticsDto?> GetUnitAsync(int equipmentId, int days, DateTime? now = null);
}

/// <summary>"Vem ringer man?" orders per avdelning, unit and alarm. Admin only.</summary>
public interface IContactOrderService
{
    /// <summary>The place's own order and what it would inherit; null when the place doesn't exist (or is in the bin).</summary>
    Task<ContactOrderDto?> GetAsync(Domain.Entities.ContactScope scope, int scopeId);

    /// <summary>Replaces the order. Empty removes a unit's or alarm's own order, so it inherits again.</summary>
    Task<WriteResult<ContactOrderDto>> SetAsync(Domain.Entities.ContactScope scope, int scopeId, IReadOnlyList<int> contactIds);

    /// <summary>Puts the contact last; nothing changes when the contact is already there.</summary>
    Task<WriteResult<ContactOrderDto>> AddAsync(Domain.Entities.ContactScope scope, int scopeId, int contactId);

    Task<WriteResult<ContactOrderDto>> RemoveAsync(Domain.Entities.ContactScope scope, int scopeId, int contactId);

    /// <summary>
    /// Copies the alarm's own order once to the same code on other units of the same type, replacing their own orders.
    /// Invalid when the alarm has no own order or any target fails the check. Returns the ids of the alarms changed.
    /// </summary>
    Task<WriteResult<List<int>>> CopyAlarmOrderAsync(int alarmId, IReadOnlyList<int>? targetAlarmIds);

    /// <summary>Every place the contact has (not in the bin), for "Kontakt för" and the delete confirmation; null for no such contact.</summary>
    Task<List<ContactUsageDto>?> GetUsageAsync(int contactId);

    /// <summary>Who to call for the alarm: its own order, else its unit's, else its avdelning's. Null for no such alarm.</summary>
    Task<ResolvedContactsDto?> ResolveForAlarmAsync(int alarmId);
}

/// <summary>Votes, synpunkter and förslag from operators, and the admin's review of them. See FeedbackService.</summary>
public interface IFeedbackService
{
    Task<(WriteStatus Status, string? Error)> VoteAsync(int solutionId, CreateVoteDto dto, DateTime? now = null);
    Task<(WriteStatus Status, string? Error)> AddFeedbackAsync(int solutionId, CreateFeedbackDto dto, DateTime? now = null);
    Task<WriteResult<SuggestionDto>> SuggestAsync(CreateSuggestionDto dto, DateTime? now = null);

    /// <summary>Newest first. <paramref name="status"/>: Pending, Approved, Rejected, or null for all.</summary>
    Task<List<SuggestionDto>> GetSuggestionsAsync(string? status);
    Task<SuggestionDto?> GetSuggestionAsync(int id);

    /// <summary>New: creates the instruktion for the larm. Change: replaces the instruktion's text (on every larm it is shared with).</summary>
    Task<SolutionWriteResult> ApproveAsync(int id, ApproveSuggestionDto dto, DateTime? now = null);
    Task<WriteResult<SuggestionDto>> RejectAsync(int id, RejectSuggestionDto dto, DateTime? now = null);

    Task<List<SolutionReviewDto>> GetReviewsAsync(bool onlyNeedsReview);
    Task<SolutionReviewDetailDto?> GetReviewAsync(int solutionId);
    Task<bool> MarkReadAsync(int solutionId, int? alarmId = null, DateTime? now = null);
    Task<FeedbackCountsDto> GetCountsAsync();
}
