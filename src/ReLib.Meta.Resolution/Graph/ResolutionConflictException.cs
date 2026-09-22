namespace ReLib.Meta.Resolution.Graph;

/// <summary>Thrown when two root components require different versions of the same uid via 'equals'.</summary>
internal sealed class ResolutionConflictException : Exception
{
    /// <summary>The conflicting component UID.</summary>
    public string Uid { get; }

    /// <summary>First conflicting version.</summary>
    public string VersionA { get; }

    /// <summary>Second conflicting version.</summary>
    public string VersionB { get; }

    /// <summary>Creates a new resolution conflict exception.</summary>
    public ResolutionConflictException(string uid, string verA, string verB, string? message = null)
        : base(message ?? $"Conflict for '{uid}': '{verA}' vs '{verB}'")
    {
        Uid = uid;
        VersionA = verA;
        VersionB = verB;
    }
}
