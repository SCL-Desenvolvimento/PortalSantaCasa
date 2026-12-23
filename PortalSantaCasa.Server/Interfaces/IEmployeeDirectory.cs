using PortalSantaCasa.Server.DTOs;

namespace PortalSantaCasa.Server.Interfaces;

public interface IEmployeeDirectory
{
    Task<EmployeeIdentityDto?> FindAsync(string chapa, CancellationToken cancellationToken = default);
    Task<IReadOnlyDictionary<string, EmployeeIdentityDto>> FindManyAsync(IReadOnlyCollection<string> chapas, CancellationToken cancellationToken = default);
}
