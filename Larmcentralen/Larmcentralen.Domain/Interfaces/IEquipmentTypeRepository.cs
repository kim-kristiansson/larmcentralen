using Larmcentralen.Domain.Entities;

namespace Larmcentralen.Domain.Interfaces;

public interface IEquipmentTypeRepository : IRepository<EquipmentType>
{
    /// <summary>
    /// Every unit, those in the bin (Papperskorg) included, so renaming or removing a type also reaches units that are
    /// restored later. Tracked: changes are saved with <see cref="IRepository{T}.SaveChangesAsync"/>.
    /// </summary>
    Task<List<Equipment>> GetAllUnitsIncludingBinnedAsync();
}
