using ClassBridge.Client.Services;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
Console.WriteLine(
    $"Google ClientId configured: " +
    $"{!string.IsNullOrWhiteSpace(builder.Configuration["GoogleForms:ClientId"])}");

// The layout checks for the Student role on every page; don't log each "no" to
// the browser console. (WebAssembly ignores the Logging section in appsettings.)
builder.Logging.AddFilter("Microsoft.AspNetCore.Authorization", LogLevel.Warning);

builder.Services.AddAuthorizationCore();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddAuthenticationStateDeserialization();

builder.Services.AddScoped<HttpClient>(_ => new HttpClient
{
    BaseAddress = new Uri(builder.HostEnvironment.BaseAddress)
});

builder.Services.AddScoped<IGroupGateway, HttpGroupGateway>();
builder.Services.AddScoped<IStudentWorkGateway, HttpStudentWorkGateway>();
builder.Services.AddScoped<IStudentGateway, HttpStudentGateway>();
builder.Services.AddScoped<IWorkspaceGateway, HttpWorkspaceGateway>();
builder.Services.AddScoped<IParentGateway, HttpParentGateway>();
builder.Services.AddScoped<IAdminGateway, HttpAdminGateway>();
builder.Services.AddScoped<IAssignmentGateway, HttpAssignmentGateway>();
builder.Services.AddScoped<ISubmissionGateway, HttpSubmissionGateway>();
builder.Services.AddScoped<IQuizGateway, HttpQuizGateway>();
builder.Services.AddScoped<IQuizQuestionGateway, HttpQuizQuestionGateway>();
builder.Services.AddScoped<IQuizAttemptGateway, HttpQuizAttemptGateway>();
builder.Services.AddScoped<IQuestionBankGateway, HttpQuestionBankGateway>();
builder.Services.AddScoped<IQuestionBankImportGateway, HttpQuestionBankImportGateway>();
builder.Services.AddScoped<IAttemptReviewGateway, HttpAttemptReviewGateway>();
builder.Services.AddScoped<IGradebookGateway, HttpGradebookGateway>();
builder.Services.AddScoped<IGradePublishGateway, HttpGradePublishGateway>();
builder.Services.AddScoped<IGradeRevisionGateway, HttpGradeRevisionGateway>();
builder.Services.AddScoped<IQuizPublishGateway, HttpQuizPublishGateway>();
builder.Services.AddScoped<ISessionGateway, HttpSessionGateway>();
builder.Services.AddScoped<ILessonGateway, HttpLessonGateway>();
builder.Services.AddScoped<IMaterialGateway, HttpMaterialGateway>();
builder.Services.AddScoped<IAnnouncementGateway, HttpAnnouncementGateway>();
builder.Services.AddScoped<INotificationGateway, HttpNotificationGateway>();
builder.Services.AddScoped<INotificationPreferenceGateway, HttpNotificationPreferenceGateway>();
builder.Services.AddScoped<INotificationDeliveryGateway, HttpNotificationDeliveryGateway>();
builder.Services.AddScoped<IConversationGateway, HttpConversationGateway>();
builder.Services.AddScoped<IComplaintGateway, HttpComplaintGateway>();
builder.Services.AddScoped<IAttendanceGateway, HttpAttendanceGateway>();
builder.Services.AddScoped<IMessagingLimitGateway, HttpMessagingLimitGateway>();

await builder.Build().RunAsync();