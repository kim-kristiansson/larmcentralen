using Microsoft.AspNetCore.Authorization;

namespace Larmcentralen.Api.Security;

/// <summary>
/// Marks one of the few writes the read key may make: "Hjälpte instruktionen?", a synpunkt and a förslag
/// (<see cref="Policies.Contribute"/>). <see cref="RequireAdminForWritesConvention"/> leaves these actions to this
/// policy instead of Edit. They are size checked by the service and rate limited (<see cref="RateLimitName"/>).
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class ContributeAttribute : AuthorizeAttribute
{
    public const string RateLimitName = "contribute";

    public ContributeAttribute() => Policy = Policies.Contribute;
}
