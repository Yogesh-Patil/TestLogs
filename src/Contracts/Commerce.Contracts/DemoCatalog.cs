namespace Commerce.Contracts;

/// <summary>
/// Stable identifiers for the deterministic demo fixtures. Order history seeding uses
/// the same identifiers as the user and product seeders without sharing databases.
/// </summary>
public static class DemoIds
{
    public static Guid User(int index) => Create(0x1000, index);

    public static Guid Product(int index) => Create(0x2000, index);

    private static Guid Create(int prefix, int index)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(index, 1);
        return Guid.Parse($"00000000-0000-4000-8000-{prefix:D4}{index:D8}");
    }
}

public sealed record DemoProduct(
    int Index,
    string Sku,
    string Name,
    string Category,
    decimal Price);

/// <summary>
/// Curated home-utility catalogue. Prices are in USD. The products service uses this
/// as the source of truth when seeding; the orders seeder uses it for historical snapshots.
/// </summary>
public static class DemoCatalog
{
    public static IReadOnlyList<DemoProduct> Products { get; } =
    [
        new(1, "KIT-001", "Rapid-Boil Electric Kettle", "Kitchen", 39.99m),
        new(2, "KIT-002", "Brushed Steel Toaster", "Kitchen", 49.99m),
        new(3, "KIT-003", "Immersion Hand Blender", "Kitchen", 34.50m),
        new(4, "KIT-004", "Digital Kitchen Scale", "Kitchen", 21.00m),
        new(5, "KIT-005", "Pour-Over Coffee Set", "Kitchen", 42.00m),
        new(6, "KIT-006", "Nonstick Crepe Pan", "Kitchen", 29.00m),
        new(7, "KIT-007", "Vacuum Food Sealer", "Kitchen", 64.00m),
        new(8, "KIT-008", "Bamboo Knife Block Set", "Kitchen", 58.00m),
        new(9, "CLN-001", "Cordless Stick Vacuum", "Cleaning", 189.00m),
        new(10, "CLN-002", "Microfiber Mop System", "Cleaning", 36.00m),
        new(11, "CLN-003", "HEPA Canister Vacuum", "Cleaning", 229.00m),
        new(12, "CLN-004", "Steam Mop Deluxe", "Cleaning", 84.00m),
        new(13, "CLN-005", "Lint Roller Refill Pack", "Cleaning", 12.50m),
        new(14, "CLN-006", "Robot Mop and Sweeper", "Cleaning", 279.00m),
        new(15, "CLM-001", "Tower Fan with Remote", "Climate", 79.99m),
        new(16, "CLM-002", "Ceramic Space Heater", "Climate", 59.99m),
        new(17, "CLM-003", "Ultrasonic Humidifier", "Climate", 44.00m),
        new(18, "CLM-004", "HEPA Air Purifier", "Climate", 159.00m),
        new(19, "CLM-005", "Evaporative Cooler", "Climate", 119.00m),
        new(20, "CLM-006", "Smart Thermostat", "Climate", 129.00m),
        new(21, "LGT-001", "Warm LED Desk Lamp", "Lighting", 28.00m),
        new(22, "LGT-002", "Dimmable Floor Lamp", "Lighting", 89.00m),
        new(23, "LGT-003", "Motion-Sensor Night Light", "Lighting", 15.00m),
        new(24, "LGT-004", "Solar Path Light Set", "Lighting", 32.00m),
        new(25, "LGT-005", "Smart Bulb Starter Kit", "Lighting", 54.00m),
        new(26, "LGT-006", "Under-Cabinet Light Bar", "Lighting", 26.50m),
        new(27, "LDR-001", "Foldable Laundry Hamper", "Laundry", 24.00m),
        new(28, "LDR-002", "Garment Steamer", "Laundry", 47.00m),
        new(29, "LDR-003", "Fabric Shaver", "Laundry", 16.00m),
        new(30, "LDR-004", "Drying Rack", "Laundry", 33.00m),
        new(31, "LDR-005", "Ironing Board with Storage", "Laundry", 41.00m),
        new(32, "LDR-006", "Wool Dryer Balls", "Laundry", 11.50m),
        new(33, "ORG-001", "Stackable Storage Bin", "Organization", 18.00m),
        new(34, "ORG-002", "Over-Door Hook Rack", "Organization", 14.00m),
        new(35, "ORG-003", "Drawer Divider Set", "Organization", 19.50m),
        new(36, "ORG-004", "Shoe Rack Bench", "Organization", 72.00m),
        new(37, "ORG-005", "Adjustable Shelf Organizer", "Organization", 23.00m),
        new(38, "ORG-006", "Cable Management Tray", "Organization", 17.00m)
    ];

    public static DemoProduct Get(int index) => Products[index - 1];
}

/// <summary>Header and values for the development-only fault-injection harness.</summary>
public static class DemoScenario
{
    public const string Header = "X-Demo-Scenario";

    public const string SlowProduct = "slow-product";
    public const string ProductError = "product-error";
    public const string SlowOrder = "slow-order";
    public const string OrderError = "order-error";

    public static IReadOnlySet<string> Valid { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        SlowProduct,
        ProductError,
        SlowOrder,
        OrderError
    };

    public static bool IsValid(string? value) => value is not null && Valid.Contains(value);
}

public sealed record UserLookupRequest(Guid UserId);

public sealed record UserLookupResponse(Guid Id, string Name);

public sealed record ProductLookupRequest(IReadOnlyList<Guid> ProductIds);

public sealed record ProductLookupItem(
    Guid Id,
    string Sku,
    string Name,
    string Category,
    decimal UnitPrice,
    bool IsActive);

public sealed record ProductLookupResponse(IReadOnlyList<ProductLookupItem> Products);
