namespace Orders.Api.Domain;

public sealed class OrderItem
{
    public string Sku { get; private set; } = null!;
    public int Quantity { get; private set; }
    public decimal UnitPrice { get; private set; }

    public decimal LineTotal => Quantity * UnitPrice;

    private OrderItem()
    {
    }

    public OrderItem(string sku, int quantity, decimal unitPrice)
    {
        if (string.IsNullOrWhiteSpace(sku))
        {
            throw new InvalidOrderException("An item must have a SKU.");
        }

        if (quantity <= 0)
        {
            throw new InvalidOrderException($"Quantity of '{sku}' must be positive.");
        }

        if (unitPrice <= 0)
        {
            throw new InvalidOrderException($"Unit price of '{sku}' must be positive.");
        }

        if (decimal.Round(unitPrice, 2) != unitPrice)
        {
            throw new InvalidOrderException($"Unit price of '{sku}' cannot have more than two decimal places.");
        }

        Sku = sku.Trim();
        Quantity = quantity;
        UnitPrice = unitPrice;
    }
}
