using Microsoft.FluentUI.AspNetCore.Components;
using Rupiq.Web.Components;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.Services.AddFluentUIComponents();
builder.Services.AddScoped<ChatSession>();
builder.Services.AddScoped<Rupiq.Web.Workspace>();
builder.Services.AddDataProtection();
builder.Services.AddHttpClient("api", client => client.BaseAddress = new Uri("https+http://api"));

// Add services to the container.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

var app = builder.Build();
app.MapHealthChecks("/health");

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();

app.UseAntiforgery();
app.UseWebSockets();
Rupiq.Web.Workspace.Configure(app);
app.MapVoiceRelay();

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
