namespace Ordering.Core.Common;

/// <summary>Who creates or changes a row now.</summary>
public interface IAuditUser
{
    /// <summary>The name for changes without a caller, such as orders from the queue.</summary>
    public const string Service = "ordering-service";

    string Name { get; }
}
