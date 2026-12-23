using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PortalSantaCasa.Server.DTOs;
using PortalSantaCasa.Server.Services;

namespace PortalSantaCasa.Server.Controllers;

[ApiController]
[Route("api/cipa")]
[Route("api/sipat")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class CipaController(CipaVotingService service) : ControllerBase
{
    [AllowAnonymous]
    [HttpGet("status")]
    public async Task<IActionResult> GetAvailability(CancellationToken cancellationToken) =>
        Ok(await service.GetAvailabilityAsync(cancellationToken));

    [AllowAnonymous]
    [HttpGet("elections/{electionId:int}/candidates")]
    public async Task<IActionResult> GetCandidates(int electionId, CancellationToken cancellationToken)
    {
        try { return Ok(await service.GetCandidatesAsync(electionId, cancellationToken)); }
        catch (CipaVotingException ex) { return VotingError(ex); }
    }

    [AllowAnonymous]
    [HttpPost("identify")]
    public async Task<IActionResult> Identify(CipaIdentificationDto dto, CancellationToken cancellationToken)
    {
        try { return Ok(await service.IdentifyAsync(dto.ElectionId, dto.Chapa, cancellationToken)); }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
        catch (EmployeeDirectoryUnavailableException ex) { return StatusCode(503, new { error = ex.Message }); }
        catch (CipaVotingException ex) { return VotingError(ex); }
    }

    [AllowAnonymous]
    [HttpPost("vote")]
    public async Task<IActionResult> Vote(CipaVoteDto dto, CancellationToken cancellationToken)
    {
        try
        {
            await service.VoteAsync(dto, cancellationToken);
            return NoContent();
        }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
        catch (EmployeeDirectoryUnavailableException ex) { return StatusCode(503, new { error = ex.Message }); }
        catch (CipaVotingException ex) { return VotingError(ex); }
    }

    [Authorize(Roles = "admin,Admin")]
    [HttpGet("admin/elections")]
    public async Task<IActionResult> GetAdminElections(CancellationToken cancellationToken) =>
        Ok(await service.GetAdminElectionsAsync(cancellationToken));

    [Authorize(Roles = "admin,Admin")]
    [HttpPost("admin/elections")]
    public async Task<IActionResult> CreateElection(CipaElectionInputDto dto, CancellationToken cancellationToken)
    {
        try { return StatusCode(201, await service.SaveElectionAsync(null, dto, cancellationToken)); }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
        catch (CipaVotingException ex) { return VotingError(ex); }
    }

    [Authorize(Roles = "admin,Admin")]
    [HttpPut("admin/elections/{electionId:int}")]
    public async Task<IActionResult> UpdateElection(int electionId, CipaElectionInputDto dto, CancellationToken cancellationToken)
    {
        try
        {
            var election = await service.SaveElectionAsync(electionId, dto, cancellationToken);
            return election is null ? NotFound() : Ok(election);
        }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
        catch (CipaVotingException ex) { return VotingError(ex); }
    }

    [Authorize(Roles = "admin,Admin")]
    [HttpGet("admin/elections/{electionId:int}/candidates")]
    public async Task<IActionResult> GetAdminCandidates(int electionId, CancellationToken cancellationToken) =>
        Ok(await service.GetAdminCandidatesAsync(electionId, cancellationToken));

    [Authorize(Roles = "superadmin,SuperAdmin")]
    [HttpDelete("admin/elections/{electionId:int}")]
    public async Task<IActionResult> DeleteElection(int electionId, CancellationToken cancellationToken) =>
        await service.DeleteElectionAsync(electionId, cancellationToken) ? NoContent() : NotFound(new { error = "Votação não encontrada." });

    [Authorize(Roles = "admin,Admin")]
    [HttpGet("admin/elections/{electionId:int}/voters")]
    public async Task<IActionResult> GetVoterHistory(int electionId, CancellationToken cancellationToken)
    {
        var history = await service.GetVoterHistoryAsync(electionId, cancellationToken);
        return history is null ? NotFound(new { error = "Votação não encontrada." }) : Ok(history);
    }

    [Authorize(Roles = "admin,Admin")]
    [HttpPost("admin/elections/{electionId:int}/candidates")]
    public async Task<IActionResult> Create(int electionId, [FromForm] CipaCandidateInputDto dto, CancellationToken cancellationToken)
    {
        try { return StatusCode(201, await service.CreateAsync(electionId, dto, cancellationToken)); }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
        catch (CipaVotingException ex) { return VotingError(ex); }
    }

    [Authorize(Roles = "admin,Admin")]
    [HttpPut("admin/elections/{electionId:int}/candidates/{id:int}")]
    public async Task<IActionResult> Update(int electionId, int id, [FromForm] CipaCandidateInputDto dto, CancellationToken cancellationToken)
    {
        try
        {
            var candidate = await service.UpdateAsync(electionId, id, dto, cancellationToken);
            return candidate is null ? NotFound() : Ok(candidate);
        }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
        catch (CipaVotingException ex) { return VotingError(ex); }
    }

    [Authorize(Roles = "admin,Admin")]
    [HttpDelete("admin/elections/{electionId:int}/candidates/{id:int}")]
    public async Task<IActionResult> Delete(int electionId, int id, CancellationToken cancellationToken)
    {
        try { return await service.DeleteAsync(electionId, id, cancellationToken) ? NoContent() : NotFound(); }
        catch (CipaVotingException ex) { return VotingError(ex); }
    }

    private IActionResult VotingError(CipaVotingException ex) => ex.Code is "employee_not_found" or "election_not_found"
        ? NotFound(new { error = ex.Message, code = ex.Code })
        : Conflict(new { error = ex.Message, code = ex.Code });
}
