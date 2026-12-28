namespace FoyarrCompanion.Core;

/// <summary>Where Seerr is. The only place outside the configuration file that holds the key.</summary>
public sealed record SeerrConnection(Uri Address, string ApiKey)
{
    /// <summary>Never print the key, not even by accident.</summary>
    public override string ToString() => nameof(SeerrConnection);
}

public sealed record CompanionSettings
{
    public SeerrConnection? Seerr { get; init; }

    /// <summary>Requests and downloads.</summary>
    public TimeSpan ProgressCache { get; init; } = TimeSpan.FromSeconds(30);

    public TimeSpan SearchCache { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>The discover rows.</summary>
    public TimeSpan RowsCache { get; init; } = TimeSpan.FromHours(1);

    /// <summary>Names, descriptions and release dates of titles.</summary>
    public TimeSpan TitlesCache { get; init; } = TimeSpan.FromHours(24);

    public TimeSpan TrendsCache { get; init; } = TimeSpan.FromHours(24);
}

public interface ISettingsSource
{
    event Action? Changed;

    CompanionSettings Current { get; }
}
