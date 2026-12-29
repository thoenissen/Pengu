using Pengu.Components;
using Pengu.Infrastructure.Bot;
using Pengu.Infrastructure.Health;
using Pengu.Infrastructure.Hosting;
using Pengu.Localization;

var builder = WebApplication.CreateBuilder(args);

builder.AddPenguLogging();
builder.Services.AddPenguForwardedHeaders();
builder.Services.AddPenguHealthChecks();
builder.Services.AddPenguLocalization();
builder.Services.AddPenguBot();
builder.Services.AddRazorComponents()
                .AddInteractiveServerComponents();

var app = builder.Build();

app.UseForwardedHeaders();

if (app.Environment.IsDevelopment() == false)
{
    app.UseExceptionHandler("/error", createScopeForErrors: true);
}

app.UseRequestLocalization();
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);

app.MapStaticAssets();
app.MapPenguHealthChecks();
app.MapRazorComponents<App>()
   .AddInteractiveServerRenderMode();

await app.RunAsync();