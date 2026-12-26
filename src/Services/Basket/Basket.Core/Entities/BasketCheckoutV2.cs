namespace Basket.Core.Entities;

public class BasketCheckoutV2
{
    /// <summary>Optional. The service takes the owner from the token.</summary>
    public string? UserName { get; set; }
    public decimal TotalPrice { get; set; }
}