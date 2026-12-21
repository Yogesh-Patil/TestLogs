using System.Security.Cryptography;
using System.Text;

namespace Commerce.Orders.Api.Features;

public static class OrderRequestFingerprint
{
    /// <summary>
    /// Stable SHA-256 fingerprint of the semantic order request. Item order is ignored;
    /// the same idempotency key with a different payload is a conflict.
    /// </summary>
    public static string Compute(Guid userId, IReadOnlyList<CreateOrderItemRequest> items)
    {
        var canonical = new StringBuilder();
        canonical.Append(userId.ToString("N"));

        foreach (var item in items.OrderBy(candidate => candidate.ProductId))
        {
            canonical.Append('|')
                .Append(item.ProductId.ToString("N"))
                .Append(':')
                .Append(item.Quantity);
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical.ToString())));
    }
}
