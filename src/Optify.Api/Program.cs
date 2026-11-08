using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Optify.Api.Startup;
using Optify.Modules.Case.Infrastructure;
using Optify.Modules.Case.Services;
using Optify.Modules.Hub.Infrastructure;
using Optify.Modules.Spokes.Infrastructure;
using Optify.Modules.Spokes.Services;
using Optify.Modules.Users.Domain;
using Optify.Modules.Users.Infrastructure;
using Optify.Modules.Users.Services;
using Optify.Shared.States;

// ============================================================================
// Application Builder Configuration
// ============================================================================

/// <summary>
/// The main entry point for the Optify API application.
/// Configures services, dependency injection, authentication, authorization,
/// middleware pipeline, and startup data seeding.
/// </summary>
var builder = WebApplication.CreateBuilder(args);

// ----------------------------------------------------------------------------
// 1. Core Services & API Documentation
// ----------------------------------------------------------------------------
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var cs = builder.Configuration.GetConnectionString("DefaultConnection");

// ----------------------------------------------------------------------------
// 2. Database Contexts (Modular Monolith)
// ----------------------------------------------------------------------------
/// <summary>
/// Registers the Entity Framework Core DbContexts for each module.
/// All contexts share the same connection string but maintain isolated schemas and migrations.
/// </summary>
builder.Services.AddDbContext<CaseDbContext>(o => o.UseSqlServer(cs));
builder.Services.AddDbContext<HubDbContext>(o => o.UseSqlServer(cs));
builder.Services.AddDbContext<SpokeDbContext>(o => o.UseSqlServer(cs));
builder.Services.AddDbContext<UserDbContext>(o => o.UseSqlServer(cs));

// ----------------------------------------------------------------------------
// 3. ASP.NET Core Identity
// ----------------------------------------------------------------------------
/// <summary>
/// Configures ASP.NET Core Identity for user management, password hashing,
/// lockout policies, and 2FA support.
/// </summary>
builder.Services
    .AddIdentityCore<ApplicationUser>(options =>
    {
        // Password complexity
        options.Password.RequiredLength = 10;
        options.Password.RequireNonAlphanumeric = true;
        
        // Lockout settings
        options.Lockout.MaxFailedAccessAttempts = 5;
        
        // User settings
        options.User.RequireUniqueEmail = true;
    })
    .AddRoles<ApplicationRole>()
    .AddEntityFrameworkStores<UserDbContext>()
    .AddDefaultTokenProviders(); // Required for password resets and OTP generation

// ----------------------------------------------------------------------------
// 4. Custom Application Services
// ----------------------------------------------------------------------------
/// <summary>
/// Registers domain services and infrastructure implementations.
/// </summary>

// Users Module
builder.Services.AddScoped<IEmailService, MockEmailService>(); 
builder.Services.AddScoped<UserService>();
builder.Services.AddScoped<UserAdminService>();
builder.Services.AddScoped<TokenService>();

// Spokes & Case Modules
builder.Services.AddSingleton<CatalogHolder>();
builder.Services.AddScoped<CaseTransitionService>();
builder.Services.AddScoped<CheckTransitionService>();
builder.Services.AddScoped<CaseProgressService>();
builder.Services.AddScoped<VerificationOrchestrator>();

// ----------------------------------------------------------------------------
// 5. JWT Authentication
// ----------------------------------------------------------------------------
/// <summary>
/// Configures JWT Bearer authentication. 
/// Validates the issuer, audience, and signing key from the application configuration.
/// </summary>
var jwt = builder.Configuration.GetSection("Jwt");
builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwt["Issuer"],
            ValidateAudience = true,
            ValidAudience = jwt["Audience"],
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(jwt["Key"]!)),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(1)
        };
    });

// ----------------------------------------------------------------------------
// 6. Authorization Policies (Enterprise Boundaries)
// ----------------------------------------------------------------------------
/// <summary>
/// Defines role-based authorization policies based on the enterprise context diagram.
/// Separates external (BFF) access from internal (VPN/WRAP) access.
/// </summary>
builder.Services.AddAuthorization(options =>
{
    // External Access (via Public BFF)
    // Roles: Applicant, CorporateClient
    options.AddPolicy("ExternalOnly", p => 
        p.RequireRole("Applicant", "CorporateClient"));

    // Internal Access (via WRAP/VPN)
    // Roles: Verifier, QAReviewer, Executive, SystemAdmin
    options.AddPolicy("InternalStaff", p => 
        p.RequireRole("Verifier", "QAReviewer", "Executive", "SystemAdmin"));

    // Specific Internal Functions
    options.AddPolicy("CanVerify", p => 
        p.RequireRole("Verifier", "SystemAdmin"));
        
    options.AddPolicy("CanQA", p => 
        p.RequireRole("QAReviewer", "SystemAdmin"));
        
    options.AddPolicy("ExecutiveAccess", p => 
        p.RequireRole("Executive", "SystemAdmin"));

    // System Administration (User & Role Management)
    options.AddPolicy("AdminOnly", p => 
        p.RequireRole("SystemAdmin"));
});

// ============================================================================
// Application Pipeline Configuration
// ============================================================================
var app = builder.Build();

// ----------------------------------------------------------------------------
// 7. Startup Task: Load State Catalogs
// ----------------------------------------------------------------------------
/// <summary>
/// Loads the stage and status lookup tables into the singleton <see cref="CatalogHolder"/>.
/// This ensures state machine transitions are validated against the latest database configuration.
/// </summary>
using (var scope = app.Services.CreateScope())
{
    try
    {
        var (stage, status) = await CatalogLoader.LoadAsync(scope.ServiceProvider);
        var holder = scope.ServiceProvider.GetRequiredService<CatalogHolder>();
        holder.Stage = stage;
        holder.Status = status;
    }
    catch (Exception ex)
    {
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
        logger.LogCritical(ex, "Failed to load state catalogs. Ensure the database is migrated and seeded.");
        throw;
    }
}

// ----------------------------------------------------------------------------
// 8. Startup Task: Seed Roles & Initial Admin User
// ----------------------------------------------------------------------------
/// <summary>
/// Ensures the enterprise roles exist in the database and creates a default 
/// SystemAdmin account if no users exist.
/// </summary>
using (var scope = app.Services.CreateScope())
{
    var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<ApplicationRole>>();
    var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

    // Seed Enterprise Roles
    var roles = new[] 
    { 
        "Applicant", 
        "CorporateClient", 
        "Verifier", 
        "QAReviewer", 
        "Executive", 
        "SystemAdmin" 
    };

    foreach (var role in roles)
    {
        if (!await roleManager.RoleExistsAsync(role))
            await roleManager.CreateAsync(new ApplicationRole { Name = role });
    }

    // Seed Default Admin
    const string adminEmail = "admin@optify.local";
    const string adminPassword = "Admin!Passw0rd";
    
    if (await userManager.FindByEmailAsync(adminEmail) is null)
    {
        var admin = new ApplicationUser
        {
            UserName = adminEmail,
            Email = adminEmail,
            EmailConfirmed = true,
            DisplayNameEn = "System Administrator",
            UserType = UserType.Internal,
            IsActive = true,
            MustChangePassword = true // Force password change on first login
        };
        
        var createResult = await userManager.CreateAsync(admin, adminPassword);
        if (createResult.Succeeded)
        {
            await userManager.AddToRoleAsync(admin, "SystemAdmin");
        }
    }
}

// ----------------------------------------------------------------------------
// 9. HTTP Request Pipeline
// ----------------------------------------------------------------------------
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();

app.UseAuthentication(); // Must precede UseAuthorization
app.UseAuthorization();

app.MapControllers();

app.Run();