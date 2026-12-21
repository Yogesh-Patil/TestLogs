using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Commerce.Orders.Api.Features;

public sealed class OrdersTelemetry
{
    public const string Name = "Commerce.Orders";

    public static readonly ActivitySource ActivitySource = new(Name, "1.0.0");

    private static readonly Meter Meter = new(Name, "1.0.0");

    private static readonly Counter<long> OrdersCreated = Meter.CreateCounter<long>(
        "commerce.orders.created",
        unit: "{order}",
        description: "Orders created successfully.");

    private static readonly Counter<long> OrdersRejected = Meter.CreateCounter<long>(
        "commerce.orders.rejected",
        unit: "{order}",
        description: "Order attempts rejected with a business or dependency failure.");

    private static readonly Histogram<double> OrderCreationDuration = Meter.CreateHistogram<double>(
        "commerce.orders.creation.duration",
        unit: "s",
        description: "Duration of an order creation attempt, including dependency calls and persistence.");

    public void RecordCreated() => OrdersCreated.Add(1);

    public void RecordRejected(string reason) =>
        OrdersRejected.Add(1, new KeyValuePair<string, object?>("failure.reason", reason));

    public void RecordDuration(double seconds, string outcome) =>
        OrderCreationDuration.Record(seconds, new KeyValuePair<string, object?>("order.outcome", outcome));
}
