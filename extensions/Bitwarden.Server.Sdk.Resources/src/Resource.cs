namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// A resource object: the thing that appears under a document's <c>data</c>.
/// </summary>
/// <remarks>
/// Declare a resource's fields as ordinary properties; on the wire they are under
/// <c>attributes</c>. <see cref="Type"/> comes from the record's name (<c>User</c> gives
/// <c>user</c>) unless <see cref="ResourceTypeAttribute"/> overrides it.
/// </remarks>
public abstract record Resource
{
    /// <summary>
    /// Derives <see cref="Type"/> from the runtime type of the resource being constructed.
    /// </summary>
    protected Resource() => Type = ResourceTypes.For(GetType());

    /// <summary>
    /// The resource's identifier. Absent on a resource being created, where the server assigns it.
    /// </summary>
    public string? Id { get; init; }

    /// <summary>
    /// The resource type: the singular name of the resource, such as <c>user</c>.
    /// </summary>
    public string Type { get; init; }

    /// <summary>
    /// The date and time the resource was created, in ISO 8601.
    /// </summary>
    [ReadOnly]
    public DateTimeOffset? CreatedAt { get; init; }

    /// <summary>
    /// The ID of the user that created the resource.
    /// </summary>
    [ReadOnly]
    public string? CreatedBy { get; init; }

    /// <summary>
    /// The date and time the resource was deleted, in ISO 8601.
    /// </summary>
    [ReadOnly]
    public DateTimeOffset? DeletedAt { get; init; }

    /// <summary>
    /// The ID of the user that deleted the resource.
    /// </summary>
    [ReadOnly]
    public string? DeletedBy { get; init; }

    /// <summary>
    /// The date and time the resource was last updated, in ISO 8601.
    /// </summary>
    [ReadOnly]
    public DateTimeOffset? UpdatedAt { get; init; }

    /// <summary>
    /// The ID of the user that last updated the resource.
    /// </summary>
    [ReadOnly]
    public string? UpdatedBy { get; init; }

    /// <summary>
    /// The current version of the resource.
    /// </summary>
    public string? Version { get; init; }
}
