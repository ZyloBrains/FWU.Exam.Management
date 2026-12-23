using FWU.Exam.Management.Application.Interfaces;
using FWU.Exam.Management.Domain.Entities.Permissions;

namespace FWU.Exam.Management.Infrastructure.Tests;

/// <summary>
/// A permission service for controller tests: every user holds the permissions given to
/// the constructor (all of them when none is given). Nothing is read or written.
/// </summary>
public sealed class TestPermissionService(params string[] granted) : IPermissionService
{
    private readonly HashSet<string> _granted = new(granted, StringComparer.OrdinalIgnoreCase);
    private bool GrantsEverything => _granted.Count == 0;

    public Task<bool> HasPermissionAsync(string userId, string permission) =>
        Task.FromResult(GrantsEverything || _granted.Contains(permission));

    public Task<List<string>> GetUserPermissionsAsync(string userId) => Task.FromResult(_granted.ToList());

    public Task<List<string>> GetUserPermissionsAsync(string userId, string group) =>
        Task.FromResult(_granted.Where(p => p.StartsWith(group + ".", StringComparison.OrdinalIgnoreCase)).ToList());

    public Task<bool> HasAnyPermissionAsync(string userId, params string[] permissions) =>
        Task.FromResult(GrantsEverything || permissions.Any(_granted.Contains));

    public Task InvalidateCacheAsync(string userId) => Task.CompletedTask;

    public Task<List<(string RoleId, string RoleName)>> GetAllRolesWithPermissionAsync(string permission) =>
        Task.FromResult(new List<(string, string)>());

    public Task UpdateRolePermissionsAsync(string roleId, List<int> permissionIds) => Task.CompletedTask;

    public Task<List<Permission>> GetAllPermissionsAsync() => Task.FromResult(new List<Permission>());

    public Task<List<int>> GetRolePermissionIdsAsync(string roleId) => Task.FromResult(new List<int>());

    public Task<List<string>> GetRolePermissionsAsync(string roleId) => Task.FromResult(_granted.ToList());
}
