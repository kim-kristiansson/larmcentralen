namespace Larmcentralen.Application.DTOs;

/// <summary>
/// A unit type and how many units have it (units in the bin not counted). <see cref="IsBuiltIn"/> is true for Övrigt,
/// which can't be renamed, removed or given a prefix; its count includes units with no type.
/// </summary>
public record EquipmentTypeDto(int Id, string Name, string? PluralName, string? Prefix, int UnitCount, bool IsBuiltIn);

/// <summary>Create or change a type. Empty <see cref="PluralName"/> or <see cref="Prefix"/> means none.</summary>
public record SaveEquipmentTypeDto(string Name, string? PluralName = null, string? Prefix = null);
