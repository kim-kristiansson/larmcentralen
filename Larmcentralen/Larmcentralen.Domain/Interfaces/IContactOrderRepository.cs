using Larmcentralen.Domain.Entities;

namespace Larmcentralen.Domain.Interfaces;

public interface IContactOrderRepository
{
    /// <summary>The order for one avdelning, unit or alarm, first called first, with each contact and its role.</summary>
    Task<List<ContactOrderEntry>> GetAsync(ContactScope scope, int scopeId);

    /// <summary>Replaces that order with <paramref name="contactIds"/>, in that order. Empty removes it.</summary>
    Task ReplaceAsync(ContactScope scope, int scopeId, IReadOnlyList<int> contactIds);

    /// <summary>
    /// Reads the order's contact ids and replaces them with what <paramref name="change"/> makes of them, in one
    /// transaction. Returns the new list.
    /// </summary>
    Task<IReadOnlyList<int>> ChangeAsync(ContactScope scope, int scopeId, Func<List<int>, List<int>> change);

    /// <summary>Every order entry whose avdelning, unit or alarm is not in the bin, for the sync to the apps.</summary>
    Task<List<ContactOrderEntry>> GetAllInUseAsync();

    /// <summary>Every place the contact has, in avdelningar, units and alarms that are not in the bin.</summary>
    Task<List<ContactOrderEntry>> GetForContactAsync(int contactId);
}
