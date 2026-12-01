// Lab.Dashboard: il laboratorio di resilienza.
// Genera N richieste al secondo verso Lab.Backend e mostra cosa succede
// al variare di due leve: la pipeline di resilienza e il guasto del backend.

using Lab.Dashboard.Engine;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls("http://localhost:5091");
builder.WebHost.UseStaticWebAssets();   // serve CSS e script di Blazor anche con "dotnet run" fuori da Development
builder.AddLabTelemetry();

builder.Services.AddRazorComponents().AddInteractiveServerComponents();

builder.Services.AddSingleton<LabStats>();
builder.Services.AddLabPipelines();

builder.Services.AddHttpClient(BackendControl.ClientName, client =>
{
    client.BaseAddress = new Uri(Pipelines.BackendUrl);
    client.Timeout = TimeSpan.FromSeconds(2);
});
builder.Services.AddSingleton<BackendControl>();
builder.Services.AddHostedService(services => services.GetRequiredService<BackendControl>());

builder.Services.AddSingleton<LoadGenerator>();
builder.Services.AddHostedService(services => services.GetRequiredService<LoadGenerator>());

var app = builder.Build();

app.UseAntiforgery();
app.MapStaticAssets();
app.MapRazorComponents<Lab.Dashboard.Components.App>().AddInteractiveServerRenderMode();

app.Run();
