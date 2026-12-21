using System.Net;
using System.Net.Http.Json;
using Commerce.Contracts;

namespace Commerce.Orders.Api.Clients;

public sealed class UserDirectoryClient(HttpClient httpClient)
{
    public async Task<UserLookupResponse?> LookupAsync(Guid userId, CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            "/internal/users/lookup",
            new UserLookupRequest(userId),
            cancellationToken);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<UserLookupResponse>(cancellationToken)
            ?? throw new InvalidOperationException("The users service returned an empty lookup response.");
    }
}

public sealed class ProductCatalogClient(HttpClient httpClient)
{
    public async Task<ProductLookupResponse> LookupAsync(
        IReadOnlyList<Guid> productIds,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            "/internal/products/lookup",
            new ProductLookupRequest(productIds),
            cancellationToken);

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<ProductLookupResponse>(cancellationToken)
            ?? throw new InvalidOperationException("The products service returned an empty lookup response.");
    }
}
