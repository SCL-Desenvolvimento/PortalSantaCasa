using System.Data;
using Microsoft.Data.SqlClient;
using PortalSantaCasa.Server.DTOs;
using PortalSantaCasa.Server.Interfaces;

namespace PortalSantaCasa.Server.Services;

public class EmployeeDirectoryUnavailableException : Exception
{
    public EmployeeDirectoryUnavailableException(string message = "Não foi possível consultar o RH. Tente novamente mais tarde.") : base(message) { }
}

public class RhEmployeeDirectory(IConfiguration configuration, ILogger<RhEmployeeDirectory> logger) : IEmployeeDirectory
{
    private const string EmployeeQuery = """
        SELECT PF.CHAPA, PP.NOME, SE.DESCRICAO
        FROM PFUNC PF
        INNER JOIN PPESSOA PP ON PP.CODIGO = PF.CODPESSOA
        """;

    public async Task<EmployeeIdentityDto?> FindAsync(string chapa, CancellationToken cancellationToken = default)
    {
        chapa = chapa?.Trim() ?? "";
        if (chapa.Length is < 1 or > 50 || chapa.Any(c => c < '0' || c > '9'))
            throw new ArgumentException("Informe uma chapa válida, somente com números.");

        var connectionString = configuration.GetConnectionString("RhConnectionString");
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new EmployeeDirectoryUnavailableException();

        try
        {
            await using var connection = new SqlConnection(connectionString);
            await connection.OpenAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandTimeout = 15;
            command.CommandText = EmployeeQuery + "\nINNER JOIN PSECAO SE ON SE.CODIGO = PF.CODSECAO\nWHERE PF.CHAPA = @Chapa";
            command.Parameters.Add("@Chapa", SqlDbType.VarChar, 50).Value = chapa;
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken)) return null;
            if (reader.IsDBNull(0) || reader.IsDBNull(1) || reader.IsDBNull(2))
                throw new ArgumentException("O cadastro no RH está incompleto. Entre em contato com o suporte.");
            var employee = new EmployeeIdentityDto(reader.GetString(0).Trim(), reader.GetString(1).Trim(), reader.GetString(2).Trim());
            if (await reader.ReadAsync(cancellationToken))
                throw new ArgumentException("A chapa possui mais de um cadastro no RH. Entre em contato com o suporte.");
            if (string.IsNullOrWhiteSpace(employee.Name) || string.IsNullOrWhiteSpace(employee.Sector))
                throw new ArgumentException("O cadastro no RH está sem nome ou setor. Entre em contato com o suporte.");
            return employee;
        }
        catch (SqlException ex)
        {
            logger.LogWarning("Consulta ao RH falhou. Código SQL: {Number}", ex.Number);
            throw new EmployeeDirectoryUnavailableException();
        }
    }

    public async Task<IReadOnlyDictionary<string, EmployeeIdentityDto>> FindManyAsync(IReadOnlyCollection<string> chapas, CancellationToken cancellationToken = default)
    {
        var uniqueChapas = chapas.Where(chapa => chapa.Length is >= 1 and <= 50 && chapa.All(c => c is >= '0' and <= '9'))
            .Distinct(StringComparer.Ordinal).ToArray();
        var employees = new Dictionary<string, EmployeeIdentityDto>(StringComparer.Ordinal);
        if (uniqueChapas.Length == 0) return employees;

        var connectionString = configuration.GetConnectionString("RhConnectionString");
        if (string.IsNullOrWhiteSpace(connectionString)) throw new EmployeeDirectoryUnavailableException();

        try
        {
            await using var connection = new SqlConnection(connectionString);
            await connection.OpenAsync(cancellationToken);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var batch in uniqueChapas.Chunk(500))
            {
                await using var command = connection.CreateCommand();
                command.CommandTimeout = 15;
                var parameters = new string[batch.Length];
                for (var index = 0; index < batch.Length; index++)
                {
                    parameters[index] = $"@Chapa{index}";
                    command.Parameters.Add(parameters[index], SqlDbType.VarChar, 50).Value = batch[index];
                }
                command.CommandText = EmployeeQuery + $"\nLEFT JOIN PSECAO SE ON SE.CODCOLIGADA = PF.CODCOLIGADA AND SE.CODIGO = PF.CODSECAO\nWHERE PF.CHAPA IN ({string.Join(", ", parameters)})";
                await using var reader = await command.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken))
                {
                    if (reader.IsDBNull(0)) continue;
                    var chapa = reader.GetString(0).Trim();
                    // Ambiguous RH records must never be attributed to a voter.
                    if (!seen.Add(chapa))
                    {
                        employees.Remove(chapa);
                        continue;
                    }
                    if (reader.IsDBNull(1)) continue;
                    var name = reader.GetString(1).Trim();
                    var sector = reader.IsDBNull(2) ? "" : reader.GetString(2).Trim();
                    if (!string.IsNullOrWhiteSpace(name))
                        employees[chapa] = new EmployeeIdentityDto(chapa, name, sector);
                }
            }
            return employees;
        }
        catch (SqlException ex)
        {
            logger.LogWarning("Consulta ao RH falhou. Código SQL: {Number}", ex.Number);
            throw new EmployeeDirectoryUnavailableException();
        }
    }
}
