using System.ComponentModel.DataAnnotations;

namespace PortalSantaCasa.Server.Entities;

public class SipatElection
{
    public int Id { get; set; }
    [MaxLength(160)] public string Title { get; set; } = "";
    public DateTime StartsAtUtc { get; set; }
    public DateTime EndsAtUtc { get; set; }
}
