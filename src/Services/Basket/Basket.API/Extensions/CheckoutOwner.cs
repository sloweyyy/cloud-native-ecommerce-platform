using System.Security.Claims;
using Common.Api;

namespace Basket.API.Extensions;

public static class CheckoutOwner
{
    /// <summary>
    /// The owner of a checkout is always the caller, also for an admin. The result is null when
    /// the body names someone else. Return 403 then.
    /// </summary>
    public static string? Find(ClaimsPrincipal user, string? nameInBody)
    {
        var owner = user.OwnerId();
        if (string.IsNullOrEmpty(owner)) return null;
        return string.IsNullOrEmpty(nameInBody) || string.Equals(nameInBody, owner, StringComparison.Ordinal)
            ? owner
            : null;
    }
}
