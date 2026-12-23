using Microsoft.EntityFrameworkCore;
using System.Data;
using System.Data.Common;
using System.Globalization;
using PortalSantaCasa.Server.Context;
using PortalSantaCasa.Server.DTOs;
using PortalSantaCasa.Server.Entities;
using PortalSantaCasa.Server.Interfaces;
using PortalSantaCasa.Server.Utils;

namespace PortalSantaCasa.Server.Services;

public class SipatVotingException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

public class SipatVotingService(PortalSantaCasaDbContext context, IEmployeeDirectory employees, TimeProvider? clock = null)
{
    private const string PhotoDirectory = "Sipat";
    private static readonly TimeZoneInfo BrasiliaTimeZone = TimeZoneInfo.FindSystemTimeZoneById("E. South America Standard Time");
    private readonly TimeProvider timeProvider = clock ?? TimeProvider.System;
    private DateTime Now => timeProvider.GetUtcNow().UtcDateTime;

    public async Task<SipatAvailabilityDto> GetAvailabilityAsync(CancellationToken cancellationToken)
    {
        var now = Now;
        var next = await context.SipatElections.AsNoTracking().Where(e => e.EndsAtUtc > now)
            .OrderBy(e => e.StartsAtUtc).FirstOrDefaultAsync(cancellationToken);
        var open = next is not null && next.StartsAtUtc <= now;
        return new(open ? ToElectionDto(next!) : null, now,
            next is null ? null : AsUtc(open ? next.EndsAtUtc : next.StartsAtUtc));
    }

    public async Task<List<SipatAdminElectionDto>> GetAdminElectionsAsync(CancellationToken cancellationToken)
    {
        var now = Now;
        var elections = await context.SipatElections.AsNoTracking().OrderByDescending(e => e.StartsAtUtc)
            .Select(e => new
            {
                Election = e,
                CandidateCount = context.SipatCandidates.Count(c => c.ElectionId == e.Id),
                VoteCount = context.SipatVoters.Count(v => v.ElectionId == e.Id)
            }).ToListAsync(cancellationToken);
        return elections.Select(e => ToAdminElectionDto(e.Election, now, e.CandidateCount, e.VoteCount)).ToList();
    }

    public async Task<SipatAdminElectionDto?> SaveElectionAsync(int? electionId, SipatElectionInputDto dto, CancellationToken cancellationToken)
    {
        var title = dto.Title.Trim();
        if (title.Length is < 1 or > 160) throw new ArgumentException("Informe o nome da votação.");
        var startsAt = ParseBrasiliaTime(dto.StartsAt);
        var endsAt = ParseBrasiliaTime(dto.EndsAt);
        if (endsAt <= startsAt) throw new ArgumentException("A data e hora de término devem ser posteriores ao início.");

        try
        {
            // Serializable isolation protects the interval check against simultaneous scheduling changes.
            await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
            var election = electionId is int id ? await context.SipatElections.FindAsync([id], cancellationToken) : new SipatElection();
            if (election is null) return null;
            var now = Now;
            if (electionId is not null && startsAt > now && (election.StartsAtUtc <= now ||
                await context.SipatVoters.AnyAsync(v => v.ElectionId == electionId, cancellationToken)))
                throw new SipatVotingException("election_started", "Uma votação que já iniciou não pode ter o início adiado para uma data futura.");
            if (await HasOverlapAsync(electionId, startsAt, endsAt, cancellationToken)) throw OverlappingElection();

            election.Title = title;
            election.StartsAtUtc = startsAt;
            election.EndsAtUtc = endsAt;
            if (electionId is null) context.SipatElections.Add(election);
            await context.SaveChangesAsync(cancellationToken);
            var candidateCount = await context.SipatCandidates.CountAsync(c => c.ElectionId == election.Id, cancellationToken);
            var voteCount = await context.SipatVoters.CountAsync(v => v.ElectionId == election.Id, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return ToAdminElectionDto(election, Now, candidateCount, voteCount);
        }
        catch (Exception ex) when (ex is DbUpdateException or DbException)
        {
            context.ChangeTracker.Clear();
            if (await HasOverlapAsync(electionId, startsAt, endsAt, cancellationToken)) throw OverlappingElection();
            throw;
        }
    }

    public async Task<List<SipatCandidateDto>> GetCandidatesAsync(int electionId, CancellationToken cancellationToken)
    {
        await RequireOpenAsync(electionId, cancellationToken);
        return await context.SipatCandidates.AsNoTracking().Where(c => c.ElectionId == electionId).OrderBy(c => c.Name).ThenBy(c => c.Id)
            .Select(c => new SipatCandidateDto(c.Id, c.Name, c.Position, c.PhotoUrl))
            .ToListAsync(cancellationToken);
    }

    public async Task<bool> DeleteElectionAsync(int electionId, CancellationToken cancellationToken)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var elections = context.SipatElections.Where(e => e.Id == electionId);
        if (!await elections.AnyAsync(cancellationToken)) return false;

        var candidates = context.SipatCandidates.Where(c => c.ElectionId == electionId);
        var photos = await candidates.Select(c => c.PhotoUrl).Distinct().ToListAsync(cancellationToken);
        await context.SipatVoters.Where(v => v.ElectionId == electionId).ExecuteDeleteAsync(cancellationToken);
        await candidates.ExecuteDeleteAsync(cancellationToken);
        await elections.ExecuteDeleteAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        foreach (var photo in photos) UploadStorage.DeleteIfExists(photo, PhotoDirectory);
        return true;
    }

    public async Task<List<SipatAdminCandidateDto>> GetAdminCandidatesAsync(int electionId, CancellationToken cancellationToken) =>
        await context.SipatCandidates.AsNoTracking().Where(c => c.ElectionId == electionId).OrderBy(c => c.Name).ThenBy(c => c.Id)
            .Select(c => new SipatAdminCandidateDto(c.Id, c.Name, c.Position, c.PhotoUrl, c.VoteCount))
            .ToListAsync(cancellationToken);

    public async Task<SipatVoterHistoryDto?> GetVoterHistoryAsync(int electionId, CancellationToken cancellationToken)
    {
        var election = await context.SipatElections.AsNoTracking().SingleOrDefaultAsync(e => e.Id == electionId, cancellationToken);
        if (election is null) return null;

        var chapas = await context.SipatVoters.AsNoTracking().Where(v => v.ElectionId == electionId)
            .OrderBy(v => v.Chapa).Select(v => v.Chapa).ToListAsync(cancellationToken);
        IReadOnlyDictionary<string, EmployeeIdentityDto> directory = new Dictionary<string, EmployeeIdentityDto>();
        var directoryUnavailable = false;
        if (chapas.Count > 0)
        {
            try { directory = await employees.FindManyAsync(chapas, cancellationToken); }
            catch (EmployeeDirectoryUnavailableException) { directoryUnavailable = true; }
        }

        var voters = chapas.Select(chapa =>
        {
            var employee = directory.GetValueOrDefault(chapa);
            return new SipatVoterHistoryEntryDto(chapa, employee?.Name, string.IsNullOrWhiteSpace(employee?.Sector) ? null : employee.Sector);
        }).ToList();
        return new SipatVoterHistoryDto(ToElectionDto(election), voters, directoryUnavailable);
    }

    public async Task<SipatEmployeeDto> IdentifyAsync(int electionId, string chapa, CancellationToken cancellationToken)
    {
        await RequireOpenAsync(electionId, cancellationToken);
        chapa = chapa.Trim();
        if (chapa.Length is < 1 or > 50 || chapa.Any(c => c < '0' || c > '9'))
            throw new ArgumentException("Informe uma chapa válida, somente com números.");

        var employee = await employees.FindAsync(chapa, cancellationToken)
            ?? throw new SipatVotingException("employee_not_found", "Chapa não encontrada no RH.");

        await RequireOpenAsync(electionId, cancellationToken);

        // Use the canonical chapa returned by TOTVS, preserving leading zeroes.
        if (await context.SipatVoters.AnyAsync(v => v.ElectionId == electionId && v.Chapa == employee.RE, cancellationToken))
            throw AlreadyVoted();

        return new SipatEmployeeDto(employee.RE, employee.Name);
    }

    public async Task VoteAsync(SipatVoteDto dto, CancellationToken cancellationToken)
    {
        var employee = await IdentifyAsync(dto.ElectionId, dto.Chapa, cancellationToken);
        var voter = new SipatVoter { ElectionId = dto.ElectionId, Chapa = employee.Chapa };

        try
        {
            // One transaction consumes the chapa and increments only the aggregate count.
            // The participation record contains no candidate, timestamp, or vote identifier.
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            context.SipatVoters.Add(voter);
            await context.SaveChangesAsync(cancellationToken);

            var now = Now;
            var updated = await context.SipatCandidates.Where(c => c.Id == dto.CandidateId && c.ElectionId == dto.ElectionId &&
                    context.SipatElections.Any(e => e.Id == c.ElectionId && e.StartsAtUtc <= now && e.EndsAtUtc > now))
                .ExecuteUpdateAsync(setters => setters.SetProperty(c => c.VoteCount, c => c.VoteCount + 1), cancellationToken);
            await RequireOpenAsync(dto.ElectionId, cancellationToken);
            if (updated == 0)
                throw new SipatVotingException("candidate_not_found", "Este candidato não está mais disponível. Escolha outro candidato.");

            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // The unique primary key also blocks simultaneous submissions from different devices.
            context.Entry(voter).State = EntityState.Detached;
            if (await context.SipatVoters.AnyAsync(v => v.ElectionId == dto.ElectionId && v.Chapa == employee.Chapa, cancellationToken))
                throw AlreadyVoted();
            await RequireOpenAsync(dto.ElectionId, cancellationToken);
            throw;
        }
        finally
        {
            context.Entry(voter).State = EntityState.Detached;
        }
    }

    public async Task<SipatAdminCandidateDto> CreateAsync(int electionId, SipatCandidateInputDto dto, CancellationToken cancellationToken)
    {
        ValidateCandidate(dto);
        await RequireCandidateListEditableAsync(electionId, cancellationToken);
        if (dto.Photo is null) throw new ArgumentException("Selecione uma foto do candidato.");

        var candidate = new SipatCandidate { ElectionId = electionId, Name = dto.Name.Trim(), Position = dto.Position.Trim() };
        candidate.PhotoUrl = await SavePhotoAsync(dto.Photo, cancellationToken);
        try
        {
            await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
            await RequireCandidateListEditableAsync(electionId, cancellationToken);
            context.SipatCandidates.Add(candidate);
            await context.SaveChangesAsync(cancellationToken);
            await RequireCandidateListEditableAsync(electionId, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch
        {
            context.Entry(candidate).State = EntityState.Detached;
            UploadStorage.DeleteIfExists(candidate.PhotoUrl, PhotoDirectory);
            throw;
        }
        return ToAdminDto(candidate);
    }

    public async Task<SipatAdminCandidateDto?> UpdateAsync(int electionId, int id, SipatCandidateInputDto dto, CancellationToken cancellationToken)
    {
        ValidateCandidate(dto);
        var candidate = await context.SipatCandidates.SingleOrDefaultAsync(c => c.Id == id && c.ElectionId == electionId, cancellationToken);
        if (candidate is null) return null;

        var previousPhoto = candidate.PhotoUrl;
        var newPhoto = dto.Photo is not null ? await SavePhotoAsync(dto.Photo, cancellationToken) : previousPhoto;
        candidate.Name = dto.Name.Trim();
        candidate.Position = dto.Position.Trim();
        candidate.PhotoUrl = newPhoto;
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            if (newPhoto != previousPhoto) UploadStorage.DeleteIfExists(newPhoto, PhotoDirectory);
            throw new SipatVotingException("candidate_changed", "O candidato foi alterado. Atualize a lista e tente novamente.");
        }
        catch
        {
            if (newPhoto != previousPhoto) UploadStorage.DeleteIfExists(newPhoto, PhotoDirectory);
            throw;
        }
        if (newPhoto != previousPhoto) UploadStorage.DeleteIfExists(previousPhoto, PhotoDirectory);
        return ToAdminDto(candidate);
    }

    public async Task<bool> DeleteAsync(int electionId, int id, CancellationToken cancellationToken)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        await RequireCandidateListEditableAsync(electionId, cancellationToken);
        var candidate = await context.SipatCandidates.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id && c.ElectionId == electionId, cancellationToken);
        if (candidate is null) return false;

        var deleted = await context.SipatCandidates
            .Where(c => c.Id == id && c.ElectionId == electionId && c.VoteCount == 0 && c.PhotoUrl == candidate.PhotoUrl)
            .ExecuteDeleteAsync(cancellationToken);
        if (deleted == 0)
            throw new SipatVotingException("candidate_in_use", "Não é possível excluir um candidato que já recebeu votos ou foi alterado. Atualize a lista.");

        await RequireCandidateListEditableAsync(electionId, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        UploadStorage.DeleteIfExists(candidate.PhotoUrl, PhotoDirectory);
        return true;
    }

    private static void ValidateCandidate(SipatCandidateInputDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Name) || dto.Name.Trim().Length > 160 ||
            string.IsNullOrWhiteSpace(dto.Position) || dto.Position.Trim().Length > 120)
            throw new ArgumentException("Informe o nome e o cargo do candidato.");
    }

    private static async Task<string> SavePhotoAsync(IFormFile photo, CancellationToken cancellationToken)
    {
        var extension = FileUploadValidator.EnsureImageAndGetExtension(photo);
        var directory = Path.Combine("Uploads", PhotoDirectory);
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, Guid.NewGuid() + extension).Replace('\\', '/');
        try
        {
            await using var stream = new FileStream(path, FileMode.CreateNew);
            await photo.CopyToAsync(stream, cancellationToken);
            return path;
        }
        catch
        {
            UploadStorage.DeleteIfExists(path, PhotoDirectory);
            throw;
        }
    }

    private static SipatAdminCandidateDto ToAdminDto(SipatCandidate c) => new(c.Id, c.Name, c.Position, c.PhotoUrl, c.VoteCount);
    private static SipatVotingException AlreadyVoted() => new("already_voted", "Este colaborador já votou nesta votação.");

    private async Task RequireCandidateListEditableAsync(int electionId, CancellationToken cancellationToken)
    {
        var startsAt = await context.SipatElections.AsNoTracking().Where(e => e.Id == electionId)
            .Select(e => (DateTime?)e.StartsAtUtc).SingleOrDefaultAsync(cancellationToken);
        if (startsAt is null)
            throw new SipatVotingException("election_not_found", "Votação não encontrada.");
        if (startsAt <= Now || await context.SipatVoters.AnyAsync(v => v.ElectionId == electionId, cancellationToken))
            throw new SipatVotingException("candidate_list_locked", "Não é possível adicionar ou excluir candidatos após o início da votação.");
    }

    private async Task RequireOpenAsync(int electionId, CancellationToken cancellationToken)
    {
        var now = Now;
        if (!await context.SipatElections.AnyAsync(e => e.Id == electionId && e.StartsAtUtc <= now && e.EndsAtUtc > now, cancellationToken))
            throw new SipatVotingException("election_closed", "Esta votação está fora do período de votação.");
    }

    private Task<bool> HasOverlapAsync(int? electionId, DateTime startsAt, DateTime endsAt, CancellationToken cancellationToken) =>
        context.SipatElections.AnyAsync(e => e.Id != electionId && e.StartsAtUtc < endsAt && e.EndsAtUtc > startsAt, cancellationToken);

    private static SipatVotingException OverlappingElection() => new("election_overlap", "Já existe outra votação nesse período. Escolha datas e horários que não se sobreponham.");

    private static DateTime ParseBrasiliaTime(string value)
    {
        if (!DateTime.TryParseExact(value, "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var local) ||
            BrasiliaTimeZone.IsInvalidTime(local) || BrasiliaTimeZone.IsAmbiguousTime(local))
            throw new ArgumentException("Informe uma data e hora válidas, no horário de Brasília.");
        return TimeZoneInfo.ConvertTimeToUtc(local, BrasiliaTimeZone);
    }

    private static DateTime AsUtc(DateTime date) => DateTime.SpecifyKind(date, DateTimeKind.Utc);
    private static SipatElectionDto ToElectionDto(SipatElection e) => new(e.Id, e.Title, AsUtc(e.StartsAtUtc), AsUtc(e.EndsAtUtc));
    private static SipatAdminElectionDto ToAdminElectionDto(SipatElection e, DateTime now, int candidateCount, int voteCount) =>
        new(e.Id, e.Title, AsUtc(e.StartsAtUtc), AsUtc(e.EndsAtUtc), now < e.StartsAtUtc ? "scheduled" : now >= e.EndsAtUtc ? "closed" : "open", candidateCount, voteCount);
}
