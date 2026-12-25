using System.Text.Json;

namespace Rupiq.Core;

public abstract class AuditedEntity
{
    public DateTimeOffset CreatedAt
    {
        get; private set;
    }
    public string CreatedBy { get; private set; } = null!;
    public DateTimeOffset UpdatedAt
    {
        get; private set;
    }
    public string UpdatedBy { get; private set; } = null!;
    public JsonElement? Metadata
    {
        get; set;
    }
}
