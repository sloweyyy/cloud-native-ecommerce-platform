using Basket.Application.Commands;
using Basket.Application.Mappers;
using Basket.Application.Pricing;
using Basket.Application.Responses;
using Basket.Core.Entities;
using Basket.Core.Repositories;
using Common.Mediator;

namespace Basket.Application.Handlers;

public class CreateShoppingCartCommandHandler(IBasketRepository basketRepository, BasketPricing pricing)
    : IRequestHandler<CreateShoppingCartCommand, ShoppingCartResponse>
{
    public async Task<ShoppingCartResponse> Handle(CreateShoppingCartCommand request,
        CancellationToken cancellationToken)
    {
        // Without a discount the customer sees a higher price, never a lower one. The checkout
        // asks Discount again.
        var priced = await pricing.Price(request.Items ?? [], false, cancellationToken);
        if (priced.Unavailable.Count > 0) throw BasketErrors.UnknownProduct(priced.Unavailable);

        var shoppingCart = await basketRepository.UpdateBasket(new ShoppingCart(request.UserName) { Items = priced.Items });
        return BasketMapper.Instance.ToShoppingCartResponse(shoppingCart);
    }
}
