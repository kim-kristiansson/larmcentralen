using Larmcentralen.Domain.Entities;

namespace Larmcentralen.Domain.Interfaces;

public interface IAlarmEventRepository
{
    /// <summary>Adds the event and drops those received before <paramref name="keepFrom"/>.</summary>
    Task AddAsync(AlarmEvent alarmEvent, DateTime keepFrom);

    /// <summary>Events with an id above <paramref name="afterId"/>, oldest first, at most <paramref name="max"/>.</summary>
    Task<List<AlarmEvent>> GetAfterAsync(int afterId, int max);

    /// <summary>The latest <paramref name="count"/> events, newest first.</summary>
    Task<List<AlarmEvent>> GetLatestAsync(int count);

    /// <summary>The highest id there has been, 0 when none.</summary>
    Task<int> GetLatestIdAsync();
}
