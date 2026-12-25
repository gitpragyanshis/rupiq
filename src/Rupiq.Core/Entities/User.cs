namespace Rupiq.Core;

public sealed class User : AuditedEntity
{
    public Guid Id
    {
        get; set;
    }
    public required string DisplayName
    {
        get; set;
    }
}
