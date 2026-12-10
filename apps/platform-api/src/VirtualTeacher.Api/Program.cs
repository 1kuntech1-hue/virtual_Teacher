var builder = WebApplication.CreateBuilder(args);
builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks();
var app = builder.Build();
app.UseExceptionHandler();
app.MapHealthChecks("/health/live");
app.MapGet("/health/ready", () => Results.Ok(new {
    status = "ready", service = "platform-api", environment = app.Environment.EnvironmentName
}));
app.MapGet("/api/v1/platform/info", () => Results.Ok(new {
    name = "Virtual Teacher & Interviewer SaaS", version = "0.1.0", phase = "foundation",
    note = "Authentication, tenant authorization and business modules are not enabled yet."
}));
app.Run();
public partial class Program { }
