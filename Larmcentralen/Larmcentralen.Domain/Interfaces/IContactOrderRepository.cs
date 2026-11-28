using Larmcentralen.Domain.Entities;

namespace Larmcentralen.Domain.Interfaces;

public interface IContactOrderRepository
{
    /// <summary>The order for one avdelning, unit or alarm, first called first, with each contact and its role.</summary>
    Task<List<ContactOrderEntry>> GetAsync(ContactScope scope, int scopeId);

    /// <summary>Replaces that order with <paramref name="contactIds"/>, in that order. Empty removes it.</summary>
    Task ReplaceAsync(ContactScope scope, int scopeId, IReadOnlyList<int> contactIds);

    /// <summary>Every place the contact has, in avdelningar, units and alarms that are not in the bin.</summary>
    Task<List<ContactOrderEntry>> GetForContactAsync(int contactId);
}
