using System.ComponentModel.DataAnnotations;

namespace PortalSantaCasa.Server.DTOs;

public record SipatCandidateDto(int Id, string Name, string Position, string PhotoUrl);
public record SipatAdminCandidateDto(int Id, string Name, string Position, string PhotoUrl, int VoteCount);
public record SipatEmployeeDto(string Chapa, string Name);
public record SipatElectionDto(int Id, string Title, DateTime StartsAtUtc, DateTime EndsAtUtc);
public record SipatAdminElectionDto(int Id, string Title, DateTime StartsAtUtc, DateTime EndsAtUtc, string Status, int CandidateCount, int VoteCount);
public record SipatAvailabilityDto(SipatElectionDto? Election, DateTime ServerTime, DateTime? NextChangeAt);
public record SipatVoterHistoryEntryDto(string Chapa, string? Name, string? Sector);
public record SipatVoterHistoryDto(SipatElectionDto Election, IReadOnlyList<SipatVoterHistoryEntryDto> Voters, bool DirectoryUnavailable);

public class SipatElectionInputDto
{
    [Required, StringLength(160)] public string Title { get; set; } = "";
    [Required] public string StartsAt { get; set; } = "";
    [Required] public string EndsAt { get; set; } = "";
}

public class SipatIdentificationDto
{
    [Range(1, int.MaxValue)] public int ElectionId { get; set; }
    [Required, StringLength(50)] public string Chapa { get; set; } = "";
}

public class SipatVoteDto : SipatIdentificationDto
{
    [Range(1, int.MaxValue)] public int CandidateId { get; set; }
}

public class SipatCandidateInputDto
{
    [Required, StringLength(160)] public string Name { get; set; } = "";
    [Required, StringLength(120)] public string Position { get; set; } = "";
    public IFormFile? Photo { get; set; }
}
