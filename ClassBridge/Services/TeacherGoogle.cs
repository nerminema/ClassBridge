using ClassBridge.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Json;

namespace ClassBridge.Services;

public sealed class TeacherGoogle(IConfiguration config, IDataProtectionProvider protection,
    IHttpClientFactory clients, IDbContextFactory<ApplicationDbContext> factory)
{
    public const string Scheme = "TeacherForms";
    public const string Page = "/settings/google-forms";
    private const string Body = "https://www.googleapis.com/auth/forms.body.readonly";
    private const string Responses = "https://www.googleapis.com/auth/forms.responses.readonly";
    private const string Endpoint = "https://oauth2.googleapis.com/token";
    public static bool Enabled(IConfiguration c) =>
        !string.IsNullOrWhiteSpace(c["GoogleForms:ClientId"]) &&
        !string.IsNullOrWhiteSpace(c["GoogleForms:ClientSecret"]);

    private IDataProtector Protector(string id) =>
        protection.CreateProtector("ClassBridge.GoogleForms.v1").CreateProtector(id);

    public static void Register(IServiceCollection services, IConfiguration config)
    {
        services.AddSingleton<TeacherGoogle>();
        if (!Enabled(config)) return;
        services.AddAuthentication().AddOAuth(Scheme, o =>
        {
            o.ClientId = config["GoogleForms:ClientId"]!;
            o.ClientSecret = config["GoogleForms:ClientSecret"]!;
            o.CallbackPath = "/oauth/google-forms/callback";
            o.AuthorizationEndpoint = "https://accounts.google.com/o/oauth2/v2/auth";
            o.TokenEndpoint = Endpoint;
            o.SignInScheme = IdentityConstants.ExternalScheme;
            o.UsePkce = true;
            o.Scope.Add(Body);
            o.Scope.Add(Responses);
            o.Scope.Add("email");
            o.Scope.Add("openid");
            o.Events.OnRedirectToAuthorizationEndpoint = ctx =>
            {
                ctx.Response.Redirect(QueryHelpers.AddQueryString(ctx.RedirectUri,
                    new Dictionary<string,string?> { ["access_type"] = "offline", ["prompt"] = "consent select_account" }));
                return Task.CompletedTask;
            };
            o.Events.OnCreatingTicket = async ctx =>
            {
                var auth = await ctx.HttpContext.AuthenticateAsync(IdentityConstants.ApplicationScheme);
                var id = auth.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
                if (string.IsNullOrEmpty(id) || !auth.Principal!.IsInRole(AppRoles.Teacher) ||
                    !ctx.Properties.Items.TryGetValue("teacher", out var original) || original != id ||
                    string.IsNullOrEmpty(ctx.RefreshToken) || string.IsNullOrEmpty(ctx.AccessToken))
                    throw new InvalidOperationException("Teacher authorization expired.");
                var scopes = ctx.TokenResponse.Response!.RootElement.GetProperty("scope").GetString()!.Split(' ');
                if (!scopes.Contains(Body) || !scopes.Contains(Responses))
                    throw new InvalidOperationException("Missing Google Forms consent.");
                using var request = new HttpRequestMessage(HttpMethod.Get, "https://openidconnect.googleapis.com/v1/userinfo");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ctx.AccessToken);
                using var result = await ctx.Backchannel.SendAsync(request, ctx.HttpContext.RequestAborted);
                result.EnsureSuccessStatusCode();
                var profile = await result.Content.ReadFromJsonAsync<JsonElement>();
                if (!profile.GetProperty("email_verified").GetBoolean()) throw new InvalidOperationException();
                var service = ctx.HttpContext.RequestServices.GetRequiredService<TeacherGoogle>();
                await service.Store(id, profile.GetProperty("email").GetString()!, ctx.RefreshToken);
            };
            // Linking a Google account must never replace the local sign-in.
            o.Events.OnTicketReceived = ctx =>
            {
                ctx.HandleResponse();
                ctx.Response.Redirect(Page + "?result=linked");
                return Task.CompletedTask;
            };
            o.Events.OnRemoteFailure = ctx =>
            {
                ctx.HandleResponse();
                ctx.Response.Redirect(Page + "?result=failed");
                return Task.CompletedTask;
            };
        });
    }

    private async Task Store(string id, string email, string token)
    {
        await using var db = await factory.CreateDbContextAsync();
        if (!await db.Users.AnyAsync(x => x.Id == id && !x.IsDisabled)) throw new UnauthorizedAccessException();
        var row = await db.TeacherGoogleConnections.FindAsync(id);
        if (row == null)
        {
            row = new TeacherGoogleConnection { TeacherId = id };
            db.TeacherGoogleConnections.Add(row);
        }
        row.Email = email;
        row.Version = Guid.NewGuid();
        row.ProtectedRefreshToken = Protector(id).Protect(token);
        await db.SaveChangesAsync();
    }

    internal async Task<(FormsReader Reader, Guid Version)> Open(string id, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var row = await db.TeacherGoogleConnections.AsNoTracking()
            .SingleOrDefaultAsync(x => x.TeacherId == id && !x.Teacher.IsDisabled, ct);
        if (row == null || !Enabled(config)) throw new InvalidOperationException("Connect Google first.");
        using var client = clients.CreateClient("ClassBridgeForms");
        using var request = new FormUrlEncodedContent(new Dictionary<string,string>
        {
            ["grant_type"] = "refresh_token", ["client_id"] = config["GoogleForms:ClientId"]!,
            ["client_secret"] = config["GoogleForms:ClientSecret"]!,
            ["refresh_token"] = Protector(id).Unprotect(row.ProtectedRefreshToken)
        });
        using var response = await client.PostAsync(Endpoint, request, ct);
        response.EnsureSuccessStatusCode();
        var data = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: ct);
        var token = data.GetProperty("access_token").GetString();
        if (string.IsNullOrWhiteSpace(token)) throw new InvalidOperationException();
        return (new FormsReader(clients, token), row.Version);
    }
}
