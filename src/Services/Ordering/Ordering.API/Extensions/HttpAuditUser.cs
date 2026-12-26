using Common.Api;
using Ordering.Core.Common;

namespace Ordering.API.Extensions;

/// <summary>The <c>sub</c> of the caller. Outside of a request, for example for a message, it is the service.</summary>
public class HttpAuditUser(IHttpContextAccessor accessor) : IAuditUser
{
    // A request always has a caller. If the token has no "sub", do not write that it was the service.
    public string Name => accessor.HttpContext is { } context ? context.User.OwnerId() ?? "unknown" : IAuditUser.Service;
}
