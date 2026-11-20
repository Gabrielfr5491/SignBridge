namespace SignBridge.Core.Geometry;

/// <summary>
/// Anatomical torso and head regions evaluated by medical communication-support collision detection.
/// </summary>
public enum AnatomicalRegion
{
    /// <summary>
    /// Hand is outside every monitored anatomical proximity sphere.
    /// </summary>
    None = 0,

    /// <summary>
    /// Cranial / facial region.
    /// </summary>
    Head = 1,

    /// <summary>
    /// Left pectoral / upper thoracic region.
    /// </summary>
    LeftChest = 2,

    /// <summary>
    /// Right pectoral / upper thoracic region.
    /// </summary>
    RightChest = 3,

    /// <summary>
    /// Abdominal region.
    /// </summary>
    Abdomen = 4,
}

