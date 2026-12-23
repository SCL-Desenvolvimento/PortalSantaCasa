using System.ComponentModel.DataAnnotations;

namespace PortalSantaCasa.Server.Entities;

public class SipatCandidate
{
    public int Id { get; set; }
    public int ElectionId { get; set; }
    [MaxLength(160)] public string Name { get; set; } = "";
    [MaxLength(120)] public string Position { get; set; } = "";
    [MaxLength(255)] public string PhotoUrl { get; set; } = "";
    public int VoteCount { get; set; }
}
