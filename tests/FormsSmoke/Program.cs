using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using ClassBridge.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using System.ComponentModel.DataAnnotations;

var builder = WebApplication.CreateBuilder();
builder.WebHost.UseTestServer();
builder.Logging.ClearProviders();
builder.Configuration["GoogleForms:ClientId"] = "local-test";
builder.Configuration["GoogleForms:ClientSecret"] = "local-test";
var services = builder.Services;
services.AddAuthentication(IdentityConstants.ApplicationScheme)
    .AddCookie(IdentityConstants.ApplicationScheme).AddCookie(IdentityConstants.ExternalScheme);
services.AddDbContextFactory<ApplicationDbContext>(o => o.UseInMemoryDatabase("test").ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning)));
services.AddHttpClient("ClassBridgeForms").ConfigurePrimaryHttpMessageHandler(() => new FakeGoogle());
TeacherGoogle.Register(services, builder.Configuration);
services.Configure<OAuthOptions>(TeacherGoogle.Scheme, o => o.Backchannel = new HttpClient(new FakeGoogle()));
await using var app = builder.Build();
app.UseAuthentication();
ClaimsPrincipal Teacher(string id) => new(new ClaimsIdentity(new[] {
    new Claim(ClaimTypes.NameIdentifier,id), new Claim(ClaimTypes.Role,"Teacher")
}, "local"));
app.MapGet("/login/{id}", async (string id, HttpContext ctx) =>
    await ctx.SignInAsync(IdentityConstants.ApplicationScheme, Teacher(id)));
app.MapGet("/link", async (HttpContext ctx) => {
    var properties = new AuthenticationProperties { RedirectUri = TeacherGoogle.Page };
    properties.Items["teacher"] = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier);
    await ctx.ChallengeAsync(TeacherGoogle.Scheme, properties);
});
await app.StartAsync();
var factory = app.Services.GetRequiredService<IDbContextFactory<ApplicationDbContext>>();
await using var db = await factory.CreateDbContextAsync();
foreach (var id in new[] { "one", "two" })
{
    db.Users.Add(new ApplicationUser { Id = id });
    db.Workspaces.Add(new Workspace { OwnerUserId = id, Members = [new WorkspaceMember { UserId = id }] });
}
await db.SaveChangesAsync();
using var client = app.GetTestClient();
client.BaseAddress = new Uri("https://localhost");
static string Cookie(HttpResponseMessage r) => r.Headers.GetValues("Set-Cookie").First().Split(';')[0];
static void Check(bool valid, string name)
{
    if (!valid) throw new Exception(name);
    Console.WriteLine("PASS " + name);
}
var one = Cookie(await client.GetAsync("/login/one"));
var two = Cookie(await client.GetAsync("/login/two"));
async Task Link(string callbackCookie, bool expected)
{
    var start = await client.SendAsync(new HttpRequestMessage(HttpMethod.Get,"/link"){ Headers = {{"Cookie",one}} });
    var query = QueryHelpers.ParseQuery(start.Headers.Location!.Query);
    Check(query["access_type"] == "offline" && query.ContainsKey("code_challenge"), "Offline + PKCE");
    var callback = QueryHelpers.AddQueryString("/oauth/google-forms/callback?code=test","state",query["state"].ToString());
    var end = await client.SendAsync(new HttpRequestMessage(HttpMethod.Get,callback) {
        Headers = {{"Cookie",callbackCookie + "; " + Cookie(start)}} });
    Check(end.Headers.Location?.ToString().EndsWith(expected ? "=linked" : "=failed") == true, "Callback account binding");
}
await Link(two,false);
Check(!await db.TeacherGoogleConnections.AnyAsync(), "No cross-account link");
await Link(one,true);
var saved = await db.TeacherGoogleConnections.SingleAsync();
Check(saved.TeacherId == "one" && saved.ProtectedRefreshToken != "mock-refresh", "Protected teacher credential");
var service = new AssignmentService(app.Services.GetRequiredService<TeacherGoogle>(), factory);
SaveAssignmentRequest Input() => new() { Title = "Test", IsPublished = true, MaxScore = 20, GoogleEditorUrl = "https://docs.google.com/forms/d/test123/edit#settings",
    DueAtUtc = DateTime.UtcNow.AddDays(1), Instructions = "Complete this quiz." };
var item = await service.CreateAssignmentAsync(Teacher("one"), Input());
Check(item.Instructions.Contains("/viewform") && !item.Instructions.Contains("/edit"), "Responder URL only in instructions");
Check(await service.GetAssignmentAsync(Teacher("two"),item.Id) == null, "Workspace isolation");
try { await service.CreateAssignmentAsync(Teacher("two"),Input()); throw new Exception("Unexpected access"); }
catch (ValidationException) { Console.WriteLine("PASS No service account fallback"); }
var workspace = await db.Workspaces.SingleAsync(x => x.OwnerUserId == "one");
db.Users.Add(new ApplicationUser { Id = "student", Email = "pupil@example.org", NormalizedEmail = "PUPIL@EXAMPLE.ORG" });
db.Students.Add(new Student { UserId = "student", WorkspaceId = workspace.Id, FullName = "Test" });
await db.SaveChangesAsync();
var worker = new GoogleFormsSync(factory, new FormsReader(app.Services.GetRequiredService<IHttpClientFactory>()),
    app.Services.GetRequiredService<TeacherGoogle>(), builder.Configuration,
    app.Services.GetRequiredService<ILogger<GoogleFormsSync>>());
await worker.Poll(default);
await worker.Poll(default);
var submission = await db.HomeworkSubmissions.AsNoTracking().SingleAsync();
Check(submission.Score == 16 && submission.PublishedAtUtc == null &&
    submission.ResponseText.Contains("Capital: Cairo"), "Import once, scale draft grade and store answer");
db.TeacherGoogleConnections.Remove(saved);
await db.SaveChangesAsync();
var reads = FakeGoogle.Reads;
await worker.Poll(default);
Check(FakeGoogle.Reads == reads, "Disconnected account stops imports");
var manual = Input();
manual.GoogleEditorUrl = null;
await service.UpdateAssignmentAsync(Teacher("one"),item.Id,manual);
Check((await db.Assignments.SingleAsync()).GoogleFormId == null, "Remove automatic sync");

sealed class FakeGoogle : HttpMessageHandler
{
    public static int Reads;
    private static readonly DateTimeOffset Submitted = DateTimeOffset.UtcNow.AddMinutes(1);
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Reads++;
        object payload = request.RequestUri!.Host switch
        {
            "oauth2.googleapis.com" => new { access_token = "mock-access", refresh_token = "mock-refresh",
                token_type = "Bearer", scope = "https://www.googleapis.com/auth/forms.body.readonly https://www.googleapis.com/auth/forms.responses.readonly" },
            "openidconnect.googleapis.com" => new { email = "teacher@example.org", email_verified = true },
            "forms.googleapis.com" when request.RequestUri.AbsolutePath.EndsWith("/responses") =>
                new { responses = new[] { new { responseId = "r", respondentEmail = "pupil@example.org",
                    lastSubmittedTime = Submitted, totalScore = 8, answers = new { q = new { textAnswers = new {
                        answers = new[] { new { value = "Cairo" } } } } } } } },
            "forms.googleapis.com" when request.Headers.Authorization?.Parameter == "mock-access" =>
                new { responderUri = "https://docs.google.com/forms/d/e/public123/viewform", settings = new { emailCollectionType = "VERIFIED", quizSettings = new { isQuiz = true } },
                    items = new[] { new { title = "Capital", questionItem = new { question = new { questionId = "q",
                        grading = new { pointValue = 10 } } } } } },
            _ => throw new Exception("Unexpected request")
        };
        return Task.FromResult(new HttpResponseMessage { Content = JsonContent.Create(payload) });
    }
}
