using Larmcentralen.Domain.Entities;
using Larmcentralen.Domain.Interfaces;
using Larmcentralen.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Larmcentralen.Infrastructure.Repositories;

public class EquipmentTypeRepository(AppDbContext db) : Repository<EquipmentType>(db), IEquipmentTypeRepository
{
    public Task<List<Equipment>> GetAllUnitsIncludingBinnedAsync()
        => Db.Equipment.IgnoreQueryFilters().ToListAsync();
}
