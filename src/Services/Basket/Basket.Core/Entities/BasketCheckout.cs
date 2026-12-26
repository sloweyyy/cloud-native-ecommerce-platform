namespace Basket.Core.Entities;

public class BasketCheckout
{
    /// <summary>Optional. The service takes the owner from the token.</summary>
    public string? UserName { get; set; }
    public decimal TotalPrice { get; set; }

    public string FirstName { get; set; }
    public string LastName { get; set; }
    public string EmailAddress { get; set; }
    public string AddressLine { get; set; }
    public string Country { get; set; }
    public string State { get; set; }
    public string ZipCode { get; set; }
    public int PaymentMethod { get; set; }
}