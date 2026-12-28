namespace ShortDramaCN.Services;

public interface IDramaProvider
{
    Task<IReadOnlyList<DramaCard>> SearchAsync(string keyword, CancellationToken cancellationToken = default);
    Task<CatalogPage> BrowseAsync(CatalogQuery query, string cursor, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<CatalogFilterGroup>> GetFiltersAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<DramaCard>> GetRelatedAsync(DramaCard drama, CancellationToken cancellationToken = default);
    Task<DramaDetail> ResolveAsync(string input, CancellationToken cancellationToken = default);
}

public interface IDramaLinkProvider
{
    Task<DramaLinkExpansion> ExpandLinkAsync(string input, CancellationToken cancellationToken = default);
}

public sealed record DramaLinkExpansion(IReadOnlyList<DramaCard> Dramas, bool IsProfile = false)
{
    public DramaDetail? Detail { get; init; }
}
