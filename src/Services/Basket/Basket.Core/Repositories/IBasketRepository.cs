using Basket.Core.Entities;

namespace Basket.Core.Repositories;

public interface IBasketRepository
{
    Task<ShoppingCart?> GetBasket(string userName);

    /// <summary>Saves the basket of the customer. It gets a new checkout id.</summary>
    Task<ShoppingCart> UpdateBasket(ShoppingCart shoppingCart);

    /// <summary>Saves only if the stored basket still has this checkout id. Does not change the new id.</summary>
    Task<bool> ReplaceBasket(ShoppingCart shoppingCart, Guid expectedCheckoutId);

    Task DeleteBasket(string userName);

    /// <summary>Deletes only if the stored basket still has this checkout id.</summary>
    Task<bool> DeleteBasket(string userName, Guid expectedCheckoutId);
}
