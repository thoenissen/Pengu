using Pengu.Components;
using Pengu.Features.Twitch;
using Pengu.Infrastructure.Access;
using Pengu.Infrastructure.Bot;
using Pengu.Infrastructure.Database;
using Pengu.Infrastructure.Health;
using Pengu.Infrastructure.Hosting;

var builder = WebApplication.CreateBuilder(args);

builder.AddPenguLogging();
builder.Services.AddPenguRequiredSettings();
builder.Services.AddPenguForwardedHeaders();
builder.Services.AddPenguDatabase();
builder.Services.AddPenguHealthChecks();
builder.Services.AddPenguBot();
builder.Services.AddPenguAccess();
builder.Services.AddPenguTwitch();
builder.Services.AddRazorComponents()
                .AddInteractiveServerComponents();

var app = builder.Build();

app.UseForwardedHeaders();

if (app.Environment.IsDevelopment() == false)
{
    app.UseExceptionHandler("/error", createScopeForErrors: true);
}

app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);

// Without these explicit calls the framework authenticates before the forwarded headers are applied, and the redirect
// address of the sign-in would contain the internal host.
app.UseAuthentication();
app.UseAuthorization();
app.UseMiddleware<AccessMonitoringMiddleware>();
app.UseAntiforgery();

app.MapStaticAssets()
   .AllowAnonymous();
app.MapPenguHealthChecks();
app.MapPenguAccess();
app.MapRazorComponents<App>()
   .AddInteractiveServerRenderMode();

await app.RunAsync();