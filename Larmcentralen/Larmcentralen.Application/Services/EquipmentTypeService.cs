using Larmcentralen.Application.DTOs;
using Larmcentralen.Application.Interfaces;
using Larmcentralen.Domain.Entities;
using Larmcentralen.Domain.Interfaces;

namespace Larmcentralen.Application.Services;

/// <summary>
/// Unit types (Enhetstyper). A type's prefix picks the type for new units (see <see cref="EquipmentService.CreateAsync"/>);
/// changing a rule never changes units that already exist. Units store the type's name, so a rename is written to them
/// in the same save, and removing a type moves its units to Övrigt. Units in the bin are included, so they come back
/// with a type that exists. Messages are in Swedish: the app shows them as they are.
/// </summary>
public class EquipmentTypeService(IEquipmentTypeRepository types) : IEquipmentTypeService
{
    public async Task<List<EquipmentTypeDto>> GetAllAsync()
    {
        var all = await types.GetAllAsync();
        var counts = CountUnits(all, await types.GetAllUnitsIncludingBinnedAsync());
        return Order(all).Select(t => ToDto(t, counts)).ToList();
    }

    public async Task<EquipmentTypeDto?> GetByIdAsync(int id)
    {
        var all = await types.GetAllAsync();
        if (all.FirstOrDefault(t => t.Id == id) is not { } type) return null;
        return ToDto(type, CountUnits(all, await types.GetAllUnitsIncludingBinnedAsync()));
    }

    public async Task<WriteResult<EquipmentTypeDto>> CreateAsync(SaveEquipmentTypeDto dto)
    {
        var all = await types.GetAllAsync();
        var (values, invalid) = Validate(dto, null, all);
        if (invalid is not null) return invalid;

        var type = new EquipmentType { Name = values.Name, PluralName = values.Plural, Prefix = values.Prefix };
        await types.AddAsync(type);
        await types.SaveChangesAsync();
        return WriteResult<EquipmentTypeDto>.Ok(ToDto(type, new Dictionary<int, int>()));
    }

    public async Task<WriteResult<EquipmentTypeDto>> UpdateAsync(int id, SaveEquipmentTypeDto dto)
    {
        var all = await types.GetAllAsync();
        if (all.FirstOrDefault(t => t.Id == id) is not { } type) return WriteResult<EquipmentTypeDto>.NotFound();
        var (values, invalid) = Validate(dto, type, all);
        if (invalid is not null) return invalid;

        var units = await types.GetAllUnitsIncludingBinnedAsync();
        if (values.Name != type.Name)
        {
            var now = DateTime.UtcNow;
            foreach (var unit in units.Where(u => SameName(u.EquipmentType, type.Name)))
            {
                unit.EquipmentType = values.Name;
                unit.UpdatedAt = now;
            }
        }

        type.Name = values.Name;
        type.PluralName = values.Plural;
        type.Prefix = values.Prefix;
        type.UpdatedAt = DateTime.UtcNow;
        await types.SaveChangesAsync();
        return WriteResult<EquipmentTypeDto>.Ok(ToDto(type, CountUnits(all, units)));
    }

    public async Task<WriteResult<int>> DeleteAsync(int id)
    {
        if (await types.GetByIdAsync(id) is not { } type) return WriteResult<int>.NotFound();
        if (type.IsOther)
            return WriteResult<int>.Invalid($"{EquipmentType.OtherName} är inbyggd och kan inte tas bort. Enheter som ingen regel passar får den typen.");

        var moved = 0;
        var now = DateTime.UtcNow;
        foreach (var unit in (await types.GetAllUnitsIncludingBinnedAsync()).Where(u => SameName(u.EquipmentType, type.Name)))
        {
            unit.EquipmentType = EquipmentType.OtherName;
            unit.UpdatedAt = now;
            if (unit.TrashBatchId is null) moved++;
        }
        types.Remove(type);
        await types.SaveChangesAsync();
        return WriteResult<int>.Ok(moved);
    }

    /// <summary>
    /// The type name to store for a unit. An explicit type wins and must exist (written as the list has it); "" or
    /// whitespace is Övrigt. Null resolves the type from <paramref name="title"/> with the prefix rules.
    /// </summary>
    internal static (string? Name, string? Error) ResolveForUnit(string? requested, string title, IReadOnlyList<EquipmentType> all)
    {
        if (requested is null) return (EquipmentType.Resolve(title, all)?.Name ?? EquipmentType.OtherName, null);
        if (string.IsNullOrWhiteSpace(requested) || EquipmentType.IsOtherName(requested)) return (EquipmentType.OtherName, null);
        if (all.FirstOrDefault(t => SameName(t.Name, requested)) is { } type) return (type.Name, null);
        return (null, $"Typen {ContactService.Clean(requested)} finns inte. Lägg till den under Inställningar → Enhetstyper först.");
    }

    private static ((string Name, string? Plural, string? Prefix) Values, WriteResult<EquipmentTypeDto>? Error) Validate(
        SaveEquipmentTypeDto dto, EquipmentType? existing, List<EquipmentType> all)
    {
        static WriteResult<EquipmentTypeDto> Invalid(string error) => WriteResult<EquipmentTypeDto>.Invalid(error);

        var name = ContactService.Clean(dto.Name);
        var plural = ContactService.Clean(dto.PluralName) is { Length: > 0 } p ? p : null;
        var prefix = (dto.Prefix ?? "").Trim() is { Length: > 0 } x ? x.ToUpperInvariant() : null;

        if (existing is { IsOther: true })
        {
            if (!SameName(name, existing.Name))
                return (default, Invalid($"{EquipmentType.OtherName} är inbyggd och kan inte byta namn."));
            name = existing.Name;
            if (prefix is not null)
                return (default, Invalid($"{EquipmentType.OtherName} kan inte ha någon bokstavsregel: den gäller enheter som ingen regel passar."));
        }

        if (name.Length == 0) return (default, Invalid("Ange typens namn, t.ex. Härdugn."));
        if (name.Length > EquipmentType.NameMaxLength) return (default, Invalid($"Namnet får vara högst {EquipmentType.NameMaxLength} tecken."));
        if (plural?.Length > EquipmentType.PluralNameMaxLength)
            return (default, Invalid($"Flertalet får vara högst {EquipmentType.PluralNameMaxLength} tecken."));
        if (prefix is not null && !EquipmentType.IsValidPrefix(prefix))
            return (default, Invalid("Skriv bara bokstäver i början av beteckningen, t.ex. T, utan siffror eller mellanslag."));
        if (prefix?.Length > EquipmentType.PrefixMaxLength)
            return (default, Invalid($"Bokstäverna får vara högst {EquipmentType.PrefixMaxLength}."));

        var others = all.Where(t => t.Id != existing?.Id).ToList();
        if (others.FirstOrDefault(t => SameName(t.Name, name)) is { } sameName)
            return (default, WriteResult<EquipmentTypeDto>.Conflict($"Det finns redan en typ som heter {sameName.Name}."));
        if (prefix is not null && others.FirstOrDefault(t => SameName(t.Prefix, prefix)) is { } samePrefix)
            return (default, WriteResult<EquipmentTypeDto>.Conflict($"{samePrefix.Name} har redan regeln att beteckningen börjar med {samePrefix.Prefix}."));

        return ((name, plural, prefix), null);
    }

    /// <summary>Units out of the bin per type id. Units with no type, or a type not in the list, count as Övrigt.</summary>
    private static Dictionary<int, int> CountUnits(List<EquipmentType> all, List<Equipment> units)
    {
        var other = all.FirstOrDefault(t => t.IsOther);
        var counts = new Dictionary<int, int>();
        foreach (var unit in units.Where(u => u.TrashBatchId is null))
        {
            var type = all.FirstOrDefault(t => SameName(t.Name, unit.EquipmentType)) ?? other;
            if (type is not null) counts[type.Id] = counts.GetValueOrDefault(type.Id) + 1;
        }
        return counts;
    }

    /// <summary>Alphabetically, Övrigt last.</summary>
    internal static IEnumerable<EquipmentType> Order(IEnumerable<EquipmentType> all)
        => all.OrderBy(t => t.IsOther ? 1 : 0).ThenBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase);

    private static bool SameName(string? a, string? b) => ContactService.SameName(a, b) && !string.IsNullOrWhiteSpace(a);

    private static EquipmentTypeDto ToDto(EquipmentType t, Dictionary<int, int> counts)
        => new(t.Id, t.Name, t.PluralName, t.Prefix, counts.GetValueOrDefault(t.Id), t.IsOther);
}
