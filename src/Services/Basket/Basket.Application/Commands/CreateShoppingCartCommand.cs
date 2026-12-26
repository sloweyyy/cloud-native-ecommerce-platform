using Basket.Application.Pricing;
using Basket.Application.Responses;
using Common.Mediator;

namespace Basket.Application.Commands;

/// <summary>
/// Saves the whole basket. A client can also send names and prices. They have no field here, so
/// they are ignored.
/// </summary>
public class CreateShoppingCartCommand : IRequest<ShoppingCartResponse>
{
    public string UserName { get; set; }
    public List<BasketLine>? Items { get; set; }

    public CreateShoppingCartCommand(string username, List<BasketLine>? items)
    {
        UserName = username;
        Items = items;
    }
}
