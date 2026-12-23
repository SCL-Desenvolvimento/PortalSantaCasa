using System.ComponentModel.DataAnnotations;

namespace PortalSantaCasa.Server.DTOs;

public record CipaCandidateDto(int Id, string Name, string Position, string PhotoUrl);
public record CipaAdminCandidateDto(int Id, string Name, string Position, string PhotoUrl, int VoteCount);
public record CipaEmployeeDto(string Chapa, string Name);
public record CipaElectionDto(int Id, string Title, DateTime StartsAtUtc, DateTime EndsAtUtc);
public record CipaAdminElectionDto(int Id, string Title, DateTime StartsAtUtc, DateTime EndsAtUtc, string Status, int CandidateCount, int VoteCount);
public record CipaAvailabilityDto(CipaElectionDto? Election, DateTime ServerTime, DateTime? NextChangeAt);
public record CipaVoterHistoryEntryDto(string Chapa, string? Name, string? Sector);
public record CipaVoterHistoryDto(CipaElectionDto Election, IReadOnlyList<CipaVoterHistoryEntryDto> Voters, bool DirectoryUnavailable);

public class CipaElectionInputDto
{
    [Required, StringLength(160)] public string Title { get; set; } = "";
    [Required] public string StartsAt { get; set; } = "";
    [Required] public string EndsAt { get; set; } = "";
}

public class CipaIdentificationDto
{
    [Range(1, int.MaxValue)] public int ElectionId { get; set; }
    [Required, StringLength(50)] public string Chapa { get; set; } = "";
}

public class CipaVoteDto : CipaIdentificationDto
{
    [Range(1, int.MaxValue)] public int CandidateId { get; set; }
}

public class CipaCandidateInputDto
{
    [Required, StringLength(160)] public string Name { get; set; } = "";
    [Required, StringLength(120)] public string Position { get; set; } = "";
    public IFormFile? Photo { get; set; }
}
