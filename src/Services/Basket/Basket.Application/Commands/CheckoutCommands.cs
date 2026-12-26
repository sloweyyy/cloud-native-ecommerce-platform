using Common.Mediator;

namespace Basket.Application.Commands;

/// <summary>
/// Reads the basket once and checks its prices. The result is null for an empty basket. A price
/// that changed, a product that is gone or a missing answer is an error, and nothing is ordered.
/// </summary>
public record CheckBasketCommand(string UserName) : IRequest<CheckedBasket?>;

/// <param name="CheckoutId">The same for every checkout of the same basket. Ordering uses it to skip repeats.</param>
/// <param name="TotalPrice">The sum of the prices that the check read.</param>
public record CheckedBasket(Guid CheckoutId, decimal TotalPrice);

/// <summary>Removes the ordered basket. A basket that the customer saved in the meantime stays.</summary>
public record RemoveOrderedBasketCommand(string UserName, Guid CheckoutId) : IRequest<Unit>;
