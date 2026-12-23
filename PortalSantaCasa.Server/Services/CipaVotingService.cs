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

public class CipaVotingException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

public class CipaVotingService(PortalSantaCasaDbContext context, IEmployeeDirectory employees, TimeProvider? clock = null)
{
    private const string PhotoDirectory = "Cipa";
    private const string LegacyPhotoDirectory = "Sipat";
    private static readonly TimeZoneInfo BrasiliaTimeZone = TimeZoneInfo.FindSystemTimeZoneById("E. South America Standard Time");
    private readonly TimeProvider timeProvider = clock ?? TimeProvider.System;
    private DateTime Now => timeProvider.GetUtcNow().UtcDateTime;

    public async Task<CipaAvailabilityDto> GetAvailabilityAsync(CancellationToken cancellationToken)
    {
        var now = Now;
        var next = await context.CipaElections.AsNoTracking().Where(e => e.EndsAtUtc > now)
            .OrderBy(e => e.StartsAtUtc).FirstOrDefaultAsync(cancellationToken);
        var open = next is not null && next.StartsAtUtc <= now;
        return new(open ? ToElectionDto(next!) : null, now,
            next is null ? null : AsUtc(open ? next.EndsAtUtc : next.StartsAtUtc));
    }

    public async Task<List<CipaAdminElectionDto>> GetAdminElectionsAsync(CancellationToken cancellationToken)
    {
        var now = Now;
        var elections = await context.CipaElections.AsNoTracking().OrderByDescending(e => e.StartsAtUtc)
            .Select(e => new
            {
                Election = e,
                CandidateCount = context.CipaCandidates.Count(c => c.ElectionId == e.Id),
                VoteCount = context.CipaVoters.Count(v => v.ElectionId == e.Id)
            }).ToListAsync(cancellationToken);
        return elections.Select(e => ToAdminElectionDto(e.Election, now, e.CandidateCount, e.VoteCount)).ToList();
    }

    public async Task<CipaAdminElectionDto?> SaveElectionAsync(int? electionId, CipaElectionInputDto dto, CancellationToken cancellationToken)
    {
        var title = NormalizeTitle(dto.Title.Trim());
        if (title.Length is < 1 or > 160) throw new ArgumentException("Informe o nome da votação.");
        var startsAt = ParseBrasiliaTime(dto.StartsAt);
        var endsAt = ParseBrasiliaTime(dto.EndsAt);
        if (endsAt <= startsAt) throw new ArgumentException("A data e hora de término devem ser posteriores ao início.");

        try
        {
            // Serializable isolation protects the interval check against simultaneous scheduling changes.
            await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
            var election = electionId is int id ? await context.CipaElections.FindAsync([id], cancellationToken) : new CipaElection();
            if (election is null) return null;
            var now = Now;
            if (electionId is not null && startsAt > now && (election.StartsAtUtc <= now ||
                await context.CipaVoters.AnyAsync(v => v.ElectionId == electionId, cancellationToken)))
                throw new CipaVotingException("election_started", "Uma votação que já iniciou não pode ter o início adiado para uma data futura.");
            if (await HasOverlapAsync(electionId, startsAt, endsAt, cancellationToken)) throw OverlappingElection();

            election.Title = title;
            election.StartsAtUtc = startsAt;
            election.EndsAtUtc = endsAt;
            if (electionId is null) context.CipaElections.Add(election);
            await context.SaveChangesAsync(cancellationToken);
            var candidateCount = await context.CipaCandidates.CountAsync(c => c.ElectionId == election.Id, cancellationToken);
            var voteCount = await context.CipaVoters.CountAsync(v => v.ElectionId == election.Id, cancellationToken);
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

    public async Task<List<CipaCandidateDto>> GetCandidatesAsync(int electionId, CancellationToken cancellationToken)
    {
        await RequireOpenAsync(electionId, cancellationToken);
        return await context.CipaCandidates.AsNoTracking().Where(c => c.ElectionId == electionId).OrderBy(c => c.Name).ThenBy(c => c.Id)
            .Select(c => new CipaCandidateDto(c.Id, c.Name, c.Position, c.PhotoUrl))
            .ToListAsync(cancellationToken);
    }

    public async Task<bool> DeleteElectionAsync(int electionId, CancellationToken cancellationToken)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var elections = context.CipaElections.Where(e => e.Id == electionId);
        if (!await elections.AnyAsync(cancellationToken)) return false;

        var candidates = context.CipaCandidates.Where(c => c.ElectionId == electionId);
        var photos = await candidates.Select(c => c.PhotoUrl).Distinct().ToListAsync(cancellationToken);
        await context.CipaVoters.Where(v => v.ElectionId == electionId).ExecuteDeleteAsync(cancellationToken);
        await candidates.ExecuteDeleteAsync(cancellationToken);
        await elections.ExecuteDeleteAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        foreach (var photo in photos) DeletePhoto(photo);
        return true;
    }

    public async Task<List<CipaAdminCandidateDto>> GetAdminCandidatesAsync(int electionId, CancellationToken cancellationToken) =>
        await context.CipaCandidates.AsNoTracking().Where(c => c.ElectionId == electionId).OrderBy(c => c.Name).ThenBy(c => c.Id)
            .Select(c => new CipaAdminCandidateDto(c.Id, c.Name, c.Position, c.PhotoUrl, c.VoteCount))
            .ToListAsync(cancellationToken);

    public async Task<CipaVoterHistoryDto?> GetVoterHistoryAsync(int electionId, CancellationToken cancellationToken)
    {
        var election = await context.CipaElections.AsNoTracking().SingleOrDefaultAsync(e => e.Id == electionId, cancellationToken);
        if (election is null) return null;

        var chapas = await context.CipaVoters.AsNoTracking().Where(v => v.ElectionId == electionId)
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
            return new CipaVoterHistoryEntryDto(chapa, employee?.Name, string.IsNullOrWhiteSpace(employee?.Sector) ? null : employee.Sector);
        }).ToList();
        return new CipaVoterHistoryDto(ToElectionDto(election), voters, directoryUnavailable);
    }

    public async Task<CipaEmployeeDto> IdentifyAsync(int electionId, string chapa, CancellationToken cancellationToken)
    {
        await RequireOpenAsync(electionId, cancellationToken);
        chapa = chapa.Trim();
        if (chapa.Length is < 1 or > 50 || chapa.Any(c => c < '0' || c > '9'))
            throw new ArgumentException("Informe uma chapa válida, somente com números.");

        var employee = await employees.FindAsync(chapa, cancellationToken)
            ?? throw new CipaVotingException("employee_not_found", "Chapa não encontrada no RH.");

        await RequireOpenAsync(electionId, cancellationToken);

        // Use the canonical chapa returned by TOTVS, preserving leading zeroes.
        if (await context.CipaVoters.AnyAsync(v => v.ElectionId == electionId && v.Chapa == employee.RE, cancellationToken))
            throw AlreadyVoted();

        return new CipaEmployeeDto(employee.RE, employee.Name);
    }

    public async Task VoteAsync(CipaVoteDto dto, CancellationToken cancellationToken)
    {
        var employee = await IdentifyAsync(dto.ElectionId, dto.Chapa, cancellationToken);
        var voter = new CipaVoter { ElectionId = dto.ElectionId, Chapa = employee.Chapa };

        try
        {
            // One transaction consumes the chapa and increments only the aggregate count.
            // The participation record contains no candidate, timestamp, or vote identifier.
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            context.CipaVoters.Add(voter);
            await context.SaveChangesAsync(cancellationToken);

            var now = Now;
            var updated = await context.CipaCandidates.Where(c => c.Id == dto.CandidateId && c.ElectionId == dto.ElectionId &&
                    context.CipaElections.Any(e => e.Id == c.ElectionId && e.StartsAtUtc <= now && e.EndsAtUtc > now))
                .ExecuteUpdateAsync(setters => setters.SetProperty(c => c.VoteCount, c => c.VoteCount + 1), cancellationToken);
            await RequireOpenAsync(dto.ElectionId, cancellationToken);
            if (updated == 0)
                throw new CipaVotingException("candidate_not_found", "Este candidato não está mais disponível. Escolha outro candidato.");

            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // The unique primary key also blocks simultaneous submissions from different devices.
            context.Entry(voter).State = EntityState.Detached;
            if (await context.CipaVoters.AnyAsync(v => v.ElectionId == dto.ElectionId && v.Chapa == employee.Chapa, cancellationToken))
                throw AlreadyVoted();
            await RequireOpenAsync(dto.ElectionId, cancellationToken);
            throw;
        }
        finally
        {
            context.Entry(voter).State = EntityState.Detached;
        }
    }

    public async Task<CipaAdminCandidateDto> CreateAsync(int electionId, CipaCandidateInputDto dto, CancellationToken cancellationToken)
    {
        ValidateCandidate(dto);
        await RequireCandidateListEditableAsync(electionId, cancellationToken);
        if (dto.Photo is null) throw new ArgumentException("Selecione uma foto do candidato.");

        var candidate = new CipaCandidate { ElectionId = electionId, Name = dto.Name.Trim(), Position = dto.Position.Trim() };
        candidate.PhotoUrl = await SavePhotoAsync(dto.Photo, cancellationToken);
        try
        {
            await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
            await RequireCandidateListEditableAsync(electionId, cancellationToken);
            context.CipaCandidates.Add(candidate);
            await context.SaveChangesAsync(cancellationToken);
            await RequireCandidateListEditableAsync(electionId, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch
        {
            context.Entry(candidate).State = EntityState.Detached;
            DeletePhoto(candidate.PhotoUrl);
            throw;
        }
        return ToAdminDto(candidate);
    }

    public async Task<CipaAdminCandidateDto?> UpdateAsync(int electionId, int id, CipaCandidateInputDto dto, CancellationToken cancellationToken)
    {
        ValidateCandidate(dto);
        var candidate = await context.CipaCandidates.SingleOrDefaultAsync(c => c.Id == id && c.ElectionId == electionId, cancellationToken);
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
            if (newPhoto != previousPhoto) DeletePhoto(newPhoto);
            throw new CipaVotingException("candidate_changed", "O candidato foi alterado. Atualize a lista e tente novamente.");
        }
        catch
        {
            if (newPhoto != previousPhoto) DeletePhoto(newPhoto);
            throw;
        }
        if (newPhoto != previousPhoto) DeletePhoto(previousPhoto);
        return ToAdminDto(candidate);
    }

    public async Task<bool> DeleteAsync(int electionId, int id, CancellationToken cancellationToken)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        await RequireCandidateListEditableAsync(electionId, cancellationToken);
        var candidate = await context.CipaCandidates.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id && c.ElectionId == electionId, cancellationToken);
        if (candidate is null) return false;

        var deleted = await context.CipaCandidates
            .Where(c => c.Id == id && c.ElectionId == electionId && c.VoteCount == 0 && c.PhotoUrl == candidate.PhotoUrl)
            .ExecuteDeleteAsync(cancellationToken);
        if (deleted == 0)
            throw new CipaVotingException("candidate_in_use", "Não é possível excluir um candidato que já recebeu votos ou foi alterado. Atualize a lista.");

        await RequireCandidateListEditableAsync(electionId, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        DeletePhoto(candidate.PhotoUrl);
        return true;
    }

    private static void ValidateCandidate(CipaCandidateInputDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Name) || dto.Name.Trim().Length > 160 ||
            string.IsNullOrWhiteSpace(dto.Position) || dto.Position.Trim().Length > 120)
            throw new ArgumentException("Informe o nome e o cargo do candidato.");
    }

    private static void DeletePhoto(string path)
    {
        // Existing candidates may still reference the original upload folder.
        if (UploadStorage.TryResolve(path, PhotoDirectory, out _)) UploadStorage.DeleteIfExists(path, PhotoDirectory);
        else UploadStorage.DeleteIfExists(path, LegacyPhotoDirectory);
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

    private static CipaAdminCandidateDto ToAdminDto(CipaCandidate c) => new(c.Id, c.Name, c.Position, c.PhotoUrl, c.VoteCount);
    private static CipaVotingException AlreadyVoted() => new("already_voted", "Este colaborador já votou nesta votação.");

    private async Task RequireCandidateListEditableAsync(int electionId, CancellationToken cancellationToken)
    {
        var startsAt = await context.CipaElections.AsNoTracking().Where(e => e.Id == electionId)
            .Select(e => (DateTime?)e.StartsAtUtc).SingleOrDefaultAsync(cancellationToken);
        if (startsAt is null)
            throw new CipaVotingException("election_not_found", "Votação não encontrada.");
        if (startsAt <= Now || await context.CipaVoters.AnyAsync(v => v.ElectionId == electionId, cancellationToken))
            throw new CipaVotingException("candidate_list_locked", "Não é possível adicionar ou excluir candidatos após o início da votação.");
    }

    private async Task RequireOpenAsync(int electionId, CancellationToken cancellationToken)
    {
        var now = Now;
        if (!await context.CipaElections.AnyAsync(e => e.Id == electionId && e.StartsAtUtc <= now && e.EndsAtUtc > now, cancellationToken))
            throw new CipaVotingException("election_closed", "Esta votação está fora do período de votação.");
    }

    private Task<bool> HasOverlapAsync(int? electionId, DateTime startsAt, DateTime endsAt, CancellationToken cancellationToken) =>
        context.CipaElections.AnyAsync(e => e.Id != electionId && e.StartsAtUtc < endsAt && e.EndsAtUtc > startsAt, cancellationToken);

    private static CipaVotingException OverlappingElection() => new("election_overlap", "Já existe outra votação nesse período. Escolha datas e horários que não se sobreponham.");

    private static DateTime ParseBrasiliaTime(string value)
    {
        if (!DateTime.TryParseExact(value, "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var local) ||
            BrasiliaTimeZone.IsInvalidTime(local) || BrasiliaTimeZone.IsAmbiguousTime(local))
            throw new ArgumentException("Informe uma data e hora válidas, no horário de Brasília.");
        return TimeZoneInfo.ConvertTimeToUtc(local, BrasiliaTimeZone);
    }

    private static DateTime AsUtc(DateTime date) => DateTime.SpecifyKind(date, DateTimeKind.Utc);
    private static string NormalizeTitle(string title) => title.Replace("SIPAT", "CIPA", StringComparison.OrdinalIgnoreCase);
    private static CipaElectionDto ToElectionDto(CipaElection e) => new(e.Id, NormalizeTitle(e.Title), AsUtc(e.StartsAtUtc), AsUtc(e.EndsAtUtc));
    private static CipaAdminElectionDto ToAdminElectionDto(CipaElection e, DateTime now, int candidateCount, int voteCount) =>
        new(e.Id, NormalizeTitle(e.Title), AsUtc(e.StartsAtUtc), AsUtc(e.EndsAtUtc), now < e.StartsAtUtc ? "scheduled" : now >= e.EndsAtUtc ? "closed" : "open", candidateCount, voteCount);
}
