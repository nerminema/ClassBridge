using System.Security.Claims;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace ClassBridge.Services;

/// <summary>Adds the person's name to their sign-in, for the greeting and the account menu.</summary>
public sealed class FullNameClaims(
    UserManager<ApplicationUser> users,
    RoleManager<IdentityRole> roles,
    IOptions<IdentityOptions> options)
    : UserClaimsPrincipalFactory<ApplicationUser, IdentityRole>(users, roles, options)
{
    public const string ClaimType = "FullName";

    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(ApplicationUser user)
    {
        var identity = await base.GenerateClaimsAsync(user);
        if (!string.IsNullOrWhiteSpace(user.FullName))
            identity.AddClaim(new Claim(ClaimType, user.FullName.Trim()));
        return identity;
    }

    /// <summary>
    /// What the browser gets to know about the signed-in person: the usual
    /// name and roles, plus the full name. Nothing else from the cookie.
    /// </summary>
    public static ValueTask<AuthenticationStateData?> Serialize(AuthenticationState state)
    {
        if (state.User.Identity is not ClaimsIdentity { IsAuthenticated: true } identity)
            return ValueTask.FromResult<AuthenticationStateData?>(null);

        var data = new AuthenticationStateData
        {
            NameClaimType = identity.NameClaimType,
            RoleClaimType = identity.RoleClaimType,
        };
        foreach (var claim in state.User.Claims)
            if (claim.Type == identity.NameClaimType || claim.Type == identity.RoleClaimType || claim.Type == ClaimType)
                data.Claims.Add(new ClaimData(claim));
        return ValueTask.FromResult<AuthenticationStateData?>(data);
    }
}
