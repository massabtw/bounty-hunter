using BountyHunter.Domain.Entities;

namespace BountyHunter.Domain.Interfaces;

public interface ILocalPlacesService
{
    Task<IReadOnlyList<LocalBusinessCandidate>> SearchAsync(
        string niche,
        string location,
        CancellationToken ct = default);
}
