using Larmcentralen.Domain.Entities;

namespace Larmcentralen.Domain.Interfaces;

public interface IAlarmEventRepository
{
    /// <summary>
    /// Adds the event and drops those received before <paramref name="keepFrom"/>, and the oldest beyond
    /// <see cref="AlarmEvent.MaxKept"/>.
    /// </summary>
    Task AddAsync(AlarmEvent alarmEvent, DateTime keepFrom);

    /// <summary>Events with an id above <paramref name="afterId"/>, oldest first, at most <paramref name="max"/>.</summary>
    Task<List<AlarmEvent>> GetAfterAsync(int afterId, int max);

    /// <summary>The highest id there has been, 0 when none.</summary>
    Task<int> GetLatestIdAsync();
}
