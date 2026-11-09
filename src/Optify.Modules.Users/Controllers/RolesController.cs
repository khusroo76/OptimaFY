using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Optify.Modules.Users.Domain;

namespace Optify.Modules.Users.Controllers;

/// <summary>
/// Administrative endpoints for managing roles.
/// All endpoints are POST requests and require the <c>SystemAdmin</c> role.
/// </summary>
[ApiController]
[Route("api/roles")]
[Authorize(Policy = "AdminOnly")]
public sealed class RolesController : ControllerBase
{
    private readonly RoleManager<ApplicationRole> _roleManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="RolesController"/> class.
    /// </summary>
    /// <param name="roleManager">Injected Identity role manager.</param>
    public RolesController(RoleManager<ApplicationRole> roleManager)
    {
        _roleManager = roleManager;
    }

    /// <summary>
    /// Retrieves a list of all roles in the system.
    /// </summary>
    /// <returns>
    /// <c>200 OK</c> with a list of role details.
    /// </returns>
    [HttpPost("get-all")]
    public async Task<IActionResult> GetRoles()
    {
        var roles = await _roleManager.Roles
            .Select(r => new { r.Id, r.Name, r.Description })
            .ToListAsync();
        return Ok(roles);
    }

    /// <summary>
    /// Creates a new custom role.
    /// </summary>
    /// <param name="request">The role creation payload.</param>
    /// <returns>
    /// <c>200 OK</c> with the new role ID on success.
    /// <br/>
    /// <c>400 Bad Request</c> if the role already exists or creation fails.
    /// </returns>
    [HttpPost("create")]
    public async Task<IActionResult> CreateRole([FromBody] CreateRoleRequest request)
    {
        if (await _roleManager.RoleExistsAsync(request.Name))
            return BadRequest(new { error = "Role already exists" });

        var role = new ApplicationRole
        {
            Name = request.Name,
            Description = request.Description
        };

        var result = await _roleManager.CreateAsync(role);
        
        if (!result.Succeeded)
            return BadRequest(new { error = string.Join("; ", result.Errors.Select(e => e.Description)) });

        return Ok(new { roleId = role.Id });
    }
}

// ============================================================================
// DATA TRANSFER OBJECTS (DTOs)
// ============================================================================

/// <summary>Payload for creating a new role.</summary>
/// <param name="Name">The name of the role (e.g., "Auditor").</param>
/// <param name="Description">An optional description of the role's purpose.</param>
public sealed record CreateRoleRequest(string Name, string? Description);