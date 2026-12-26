using Basket.Application.Commands;
using Basket.Application.Pricing;
using Basket.Core.Entities;
using Basket.Core.Repositories;
using Common.Mediator;

namespace Basket.Application.Handlers;

public class CheckBasketCommandHandler(IBasketRepository repository, BasketPricing pricing)
    : IRequestHandler<CheckBasketCommand, CheckedBasket?>
{
    public async Task<CheckedBasket?> Handle(CheckBasketCommand request, CancellationToken cancellationToken)
    {
        var basket = await ReadWithCheckoutId(request.UserName);
        if (basket is null || basket.Items.Count == 0) return null;

        var current = await pricing.Price(
            basket.Items.Select(item => new BasketLine(item.ProductId, item.Quantity)), true, cancellationToken);
        if (current.Unavailable.Count > 0)
            throw BasketErrors.ProductIsGone(current.Unavailable, basket.Items
                .Where(item => current.Unavailable.Contains(item.ProductId?.ToLowerInvariant() ?? ""))
                .Select(item => item.ProductName).Distinct());

        var changed = basket.Items.Where(old => !HasPriceOf(old, current.Items)).Select(item => item.ProductId)
            .Distinct().ToList();
        if (changed.Count > 0)
        {
            // The checkout id stays. If another checkout of this basket is already on its way,
            // Ordering skips the second order. A newer basket is not overwritten.
            await repository.ReplaceBasket(
                new ShoppingCart(request.UserName) { CheckoutId = basket.CheckoutId, Items = current.Items },
                basket.CheckoutId);
            throw BasketErrors.PricesHaveChanged(changed);
        }

        return new CheckedBasket(basket.CheckoutId, current.Items.Sum(item => item.Price * item.Quantity));
    }

    private static bool HasPriceOf(ShoppingCartItem old, List<ShoppingCartItem> items)
    {
        var now = items.Single(item => string.Equals(item.ProductId, old.ProductId, StringComparison.OrdinalIgnoreCase));
        return now.Price == old.Price && now.OriginalPrice == old.OriginalPrice &&
               now.DiscountAmount == old.DiscountAmount;
    }

    /// <summary>
    /// A basket from an older version has no checkout id. It gets one before the check, and only
    /// one of two requests at the same time can set it.
    /// </summary>
    private async Task<ShoppingCart?> ReadWithCheckoutId(string userName)
    {
        while (true)
        {
            var basket = await repository.GetBasket(userName);
            if (basket is null || basket.CheckoutId != Guid.Empty) return basket;
            basket.CheckoutId = Guid.NewGuid();
            if (await repository.ReplaceBasket(basket, Guid.Empty)) return basket;
        }
    }
}
