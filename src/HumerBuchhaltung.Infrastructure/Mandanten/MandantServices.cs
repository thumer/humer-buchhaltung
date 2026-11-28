using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Domain.Mandanten;
using HumerBuchhaltung.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HumerBuchhaltung.Infrastructure.Mandanten;

internal sealed class MandantDirectory(AppDbContext context) : IMandantDirectory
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

internal sealed class MandantAdministration(AppDbContext context, TimeProvider time) : IMandantAdministration
{
    public async Task<IReadOnlyList<MandantWithAccess>> ListAsync(CancellationToken cancellationToken)
    {
        var mandanten = await context.Mandanten.AsNoTracking().OrderBy(mandant => mandant.Name).ToListAsync(cancellationToken);
        var access = await context.MandantAccess.AsNoTracking().ToListAsync(cancellationToken);
        var usersByMandant = access.ToLookup(entry => entry.MandantId, entry => entry.UserId);
        return [.. mandanten.Select(mandant => ToView(mandant, [.. usersByMandant[mandant.Id]]))];
    }

    public async Task<MandantAdminResult> CreateAsync(MandantInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (Validate(input) is { } error)
        {
            return MandantAdminResult.Failed(error);
        }

        var mandant = Mandant.Create(Guid.CreateVersion7(), Mandant.NormalizeName(input.Name)!, input.Type!.Value, time.GetUtcNow());
        context.Mandanten.Add(mandant);
        await context.SaveChangesAsync(cancellationToken);
        return new MandantAdminResult(ToView(mandant, []), null);
    }

    public async Task<MandantAdminResult> UpdateAsync(Guid id, MandantInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var mandant = await context.Mandanten.SingleOrDefaultAsync(entry => entry.Id == id, cancellationToken);
        if (mandant is null)
        {
            return MandantAdminResult.Failed(MandantAdminError.NotFound);
        }

        if (Validate(input) is { } error)
        {
            return MandantAdminResult.Failed(error);
        }

        mandant.Change(Mandant.NormalizeName(input.Name)!, input.Type!.Value);
        await context.SaveChangesAsync(cancellationToken);
        return new MandantAdminResult(ToView(mandant, await UserIdsAsync(id, cancellationToken)), null);
    }

    public async Task<MandantAdminResult> SetUsersAsync(Guid id, IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(userIds);
        var mandant = await context.Mandanten.AsNoTracking().SingleOrDefaultAsync(entry => entry.Id == id, cancellationToken);
        if (mandant is null)
        {
            return MandantAdminResult.Failed(MandantAdminError.NotFound);
        }

        var wanted = userIds.ToHashSet();
        var known = await context.Users.CountAsync(user => wanted.Contains(user.Id), cancellationToken);
        if (known != wanted.Count)
        {
            return MandantAdminResult.Failed(MandantAdminError.UnknownUser);
        }

        var current = await context.MandantAccess.Where(access => access.MandantId == id).ToListAsync(cancellationToken);
        context.MandantAccess.RemoveRange(current.Where(access => !wanted.Contains(access.UserId)));
        var now = time.GetUtcNow();
        foreach (var userId in wanted.Except(current.Select(access => access.UserId)))
        {
            context.MandantAccess.Add(MandantAccess.Grant(id, userId, now));
        }

        await context.SaveChangesAsync(cancellationToken);
        return new MandantAdminResult(ToView(mandant, await UserIdsAsync(id, cancellationToken)), null);
    }

    private static MandantAdminError? Validate(MandantInput input)
    {
        if (Mandant.NormalizeName(input.Name) is null)
        {
            return MandantAdminError.InvalidName;
        }

        return input.Type is { } type && Enum.IsDefined(type) ? null : MandantAdminError.InvalidType;
    }

    private async Task<List<Guid>> UserIdsAsync(Guid mandantId, CancellationToken cancellationToken) =>
        await context.MandantAccess.AsNoTracking()
            .Where(access => access.MandantId == mandantId)
            .Select(access => access.UserId)
            .ToListAsync(cancellationToken);

    private static MandantWithAccess ToView(Mandant mandant, IReadOnlyList<Guid> userIds) =>
        new(mandant.Id, mandant.Name, mandant.Type, userIds);
}
