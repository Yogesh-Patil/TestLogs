namespace Commerce.Orders.Api.Data;

public sealed class Order
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public string IdempotencyKey { get; set; } = string.Empty;

    public string RequestHash { get; set; } = string.Empty;

    public decimal TotalAmount { get; set; }

    public string Currency { get; set; } = "USD";

    public DateTime CreatedAtUtc { get; set; }

    public List<OrderItem> Items { get; set; } = [];
}
