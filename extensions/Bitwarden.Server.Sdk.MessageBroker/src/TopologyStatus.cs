namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// The outcomes checking or provisioning can have for one object.
/// </summary>
internal enum TopologyStatus
{
    /// <summary>
    /// It was already there.
    /// </summary>
    Ready,

    /// <summary>
    /// The service created it.
    /// </summary>
    Created,

    /// <summary>
    /// It is missing, the service may not use it, or it couldn't be created.
    /// </summary>
    Failed,

    /// <summary>
    /// It needs something another service hasn't created yet.
    /// </summary>
    Waiting,

    /// <summary>
    /// It lacks something the service may not add, and is left to whoever made it.
    /// </summary>
    LeftAsIs,

    /// <summary>
    /// This broker has no way to check it with the service's rights.
    /// </summary>
    Unchecked,
}
