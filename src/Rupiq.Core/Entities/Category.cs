namespace Rupiq.Core;

public sealed class Category : AuditedEntity
{
    public int Id
    {
        get; set;
    }
    public required string Name
    {
        get; set;
    }
}
