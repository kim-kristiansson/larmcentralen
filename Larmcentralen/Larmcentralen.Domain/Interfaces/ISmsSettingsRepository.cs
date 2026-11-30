using Larmcentralen.Domain.Entities;

namespace Larmcentralen.Domain.Interfaces;

public interface ISmsSettingsRepository
{
    /// <summary>The settings row, tracked. Created (empty) the first time.</summary>
    Task<SmsSettings> GetAsync();

    Task SaveChangesAsync();

    /// <summary>
    /// Logs an incoming SMS. Drops what is older than <paramref name="keepFrom"/>, and the oldest unrecognised ones
    /// beyond <see cref="IncomingSms.MaxUnrecognised"/>.
    /// </summary>
    Task AddIncomingAsync(IncomingSms sms, DateTime keepFrom);

    /// <summary>The latest <paramref name="max"/>, newest first, optionally of one result only.</summary>
    Task<List<IncomingSms>> GetIncomingAsync(int max, IncomingSmsResult? result);

    /// <summary>How many there are of each result.</summary>
    Task<Dictionary<IncomingSmsResult, int>> CountIncomingAsync();

    /// <summary>Removes one logged SMS with this result (by id) or, when null, all of them. False when the one wasn't there.</summary>
    Task<bool> DeleteIncomingAsync(IncomingSmsResult result, int? id);
}
