using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Domain.Mandanten;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Mandanten;

internal sealed class MandantAccessService(AppDbContext context) : IMandantAccessService
{
    public async Task<IReadOnlyList<MandantSummary>> ListForUserAsync(Guid userId, CancellationToken cancellationToken) =>
        await ForUser(userId)
            .OrderBy(mandant => mandant.Name)
            .Select(mandant => new MandantSummary(mandant.Id, mandant.Name, mandant.Type))
            .ToListAsync(cancellationToken);

    public async Task<MandantSummary?> FindForUserAsync(Guid userId, Guid mandantId, CancellationToken cancellationToken) =>
        await ForUser(userId)
            .Where(mandant => mandant.Id == mandantId)
            .Select(mandant => new MandantSummary(mandant.Id, mandant.Name, mandant.Type))
            .SingleOrDefaultAsync(cancellationToken);

    private IQueryable<Mandant> ForUser(Guid userId) =>
        context.Mandanten.AsNoTracking()
            .Where(mandant => context.MandantAccess.Any(access => access.MandantId == mandant.Id && access.UserId == userId));
}
