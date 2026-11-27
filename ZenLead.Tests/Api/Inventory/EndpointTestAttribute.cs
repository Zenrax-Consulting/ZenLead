namespace ZenLead.Tests.Api.Inventory;

/// <summary>
/// Marks a test method as an HTTP contract test for an inventory row, e.g. <c>[EndpointTest("GET /api/v1/leads/{id}")]</c>.
/// The key is <c>METHOD /route</c> exactly as in <c>endpoint-inventory.json</c> (route constraints dropped). One method may cover several
/// rows. <c>EndpointInventoryTests</c> fails when a row has no test, or when a key names a row that doesn't exist.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class EndpointTestAttribute(string key) : Attribute
{
    public string Key { get; } = key;
}
