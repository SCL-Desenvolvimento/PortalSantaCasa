using System.ComponentModel.DataAnnotations;

namespace PortalSantaCasa.Server.Entities;

public class SipatVoter
{
    public int ElectionId { get; set; }
    [MaxLength(50)] public string Chapa { get; set; } = "";
}
