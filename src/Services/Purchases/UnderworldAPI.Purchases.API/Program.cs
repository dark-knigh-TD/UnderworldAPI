using Azure.Identity;
using Microsoft.EntityFrameworkCore;
using Scalar.AspNetCore;
using UnderworldAPI.Purchases.API.DependencyInjection;
using UnderworldAPI.Purchases.API.Middleware;
using UnderworldAPI.Purchases.Application.DependencyInjection;
using UnderworldAPI.Purchases.Infrastructure.DependencyInjection;
using UnderworldAPI.Purchases.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

/// ── Azure Key Vault ───────────────────────────────────────────
// Mismo patrón que Sales — orden de prioridad:
// 1. Variable de entorno AZURE_KEYVAULT_URI (launch.json en F5, Container App en Azure)
// 2. AzureKeyVault:Uri desde appsettings.json (fallback, normalmente vacío)
// Si ninguno está configurado, se omite Key Vault — los secrets vienen de appsettings.Development.json
var keyVaultUri = Environment.GetEnvironmentVariable("AZURE_KEYVAULT_URI")
    ?? builder.Configuration["AzureKeyVault:Uri"];
if (!string.IsNullOrEmpty(keyVaultUri))
{
    builder.Configuration.AddAzureKeyVault(
        new Uri(keyVaultUri),
        new DefaultAzureCredential(new DefaultAzureCredentialOptions
        {
            ExcludeVisualStudioCredential = true,
            ExcludeVisualStudioCodeCredential = true,
            ExcludeAzurePowerShellCredential = true,
            ExcludeInteractiveBrowserCredential = true,
            ExcludeAzureCliCredential = false
        }));
}

// ── JWT — se agrega después de Key Vault para que lea JwtSecretKey ──
builder.Services.AddJwtAuthentication(builder.Configuration);


// ── Services ──────────────────────────────────────────────────
builder.Services.AddApiServices();
builder.Services.AddApplicationServices();
builder.Services.AddInfrastructureServices(builder.Configuration);

// builder.Services.AddControllers();
// // Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
// builder.Services.AddOpenApi();

builder.Services.AddHealthChecks();
    //.AddDbContextCheck<PurchasesDbContext>("purchases-db");
    
var app = builder.Build();

app.UseMiddleware<ExceptionHandlingMiddleware>();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference(options =>
    {
        options.Title = "UnderworldAPI — Purchases";
        options.Theme = ScalarTheme.DeepSpace;
    });// /scalar/v1  ← UI visual
}

app.UseHttpsRedirection();
app.UseAuthentication(); // ← antes de Authorization
app.UseAuthorization();
app.MapControllers();
app.MapHealthChecks("/health");

if (app.Environment.IsDevelopment())
{
    using var scope = app.Services.CreateScope();
    var dbContext = scope.ServiceProvider.GetRequiredService<PurchasesDbContext>();
    await dbContext.Database.MigrateAsync();
}

app.Run();
