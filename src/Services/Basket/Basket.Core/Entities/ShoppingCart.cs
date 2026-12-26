namespace Basket.Core.Entities;

public class ShoppingCart
{
    public string UserName { get; set; }

    /// <summary>
    /// Names one saved basket. Every checkout of it sends this id, and Ordering makes only one
    /// order for it. Empty in baskets from older versions.
    /// </summary>
    public Guid CheckoutId { get; set; }

    public List<ShoppingCartItem> Items { get; set; } = new();

    public ShoppingCart()
    {
    }

    public ShoppingCart(string userName)
    {
        UserName = userName;
    }
}