using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Optify.Api.Contracts;
using Optify.Api.Services;
using Optify.Api.Startup;
using Optify.Modules.Case.Infrastructure;
using Optify.Modules.Case.Services;
using Optify.Modules.Hub.Infrastructure;
using Optify.Modules.Spokes.Infrastructure;
using Optify.Modules.Spokes.Services;
using Optify.Modules.Users.Domain;
using Optify.Modules.Users.Infrastructure;
using Optify.Modules.Users.Services;
using Optify.Shared.Errors;
using Optify.Shared.Results; // <-- FIX: Added for StatusDto and ValidationErrorDto
using Optify.Shared.States;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

/// <summary>
/// Configures Controllers and overrides the default model validation response
/// to return a custom error envelope.
/// </summary>
builder.Services.AddControllers()
    .ConfigureApiBehaviorOptions(options =>
    {
        options.InvalidModelStateResponseFactory = context =>
        {
            var receiptId = $"RCPT-{DateTime.UtcNow.Year}-{new Random().Next(1000, 9999)}-ERR";

            var errors = context.ModelState
                .Where(e => e.Value!.Errors.Count > 0)
                .SelectMany(e => e.Value!.Errors.Select(error => new ValidationErrorDto
                {
                    Code = (int)ErrorCode.RequiredFieldMissing,
                    CodeString = ErrorCodes.GetString(ErrorCode.RequiredFieldMissing),
                    Field = e.Key,
                    Message = string.IsNullOrWhiteSpace(error.ErrorMessage) 
                        ? "The input format is invalid." 
                        : error.ErrorMessage
                }))
                .ToList();

            var isCaseController = context.ActionDescriptor.RouteValues["controller"] == "Cases";

            if (isCaseController)
            {
                return new BadRequestObjectResult(new CreateCaseResponse
                {
                    ReceiptId = receiptId,
                    Status = new StatusDto { Success = false, Message = "Validation failed.", Errors = errors },
                    CaseAcknowledgement = null
                });
            }

            return new BadRequestObjectResult(new ApiErrorResponse
            {
                Status = new StatusDto { Success = false, Message = "Validation failed.", Errors = errors }
            });
        };
    });

var cs = builder.Configuration.GetConnectionString("DefaultConnection");

builder.Services.AddDbContext<CaseDbContext>(o => o.UseSqlServer(cs));
builder.Services.AddDbContext<HubDbContext>(o => o.UseSqlServer(cs));
builder.Services.AddDbContext<SpokeDbContext>(o => o.UseSqlServer(cs));
builder.Services.AddDbContext<UserDbContext>(o => o.UseSqlServer(cs));

builder.Services
    .AddIdentityCore<ApplicationUser>(options =>
    {
        options.Password.RequiredLength = 10;
        options.Password.RequireNonAlphanumeric = true;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.User.RequireUniqueEmail = true;
    })
    .AddRoles<ApplicationRole>()
    .AddEntityFrameworkStores<UserDbContext>()
    .AddDefaultTokenProviders();

builder.Services.AddScoped<IEmailService, MockEmailService>(); 
builder.Services.AddScoped<UserService>();
builder.Services.AddScoped<UserAdminService>();
builder.Services.AddScoped<TokenService>();

builder.Services.AddScoped<CaseCreationService>();
builder.Services.AddScoped<DataValidationService>();

builder.Services.AddSingleton<CatalogHolder>();
builder.Services.AddScoped<CaseTransitionService>();
builder.Services.AddScoped<CheckTransitionService>();
builder.Services.AddScoped<CaseProgressService>();
builder.Services.AddScoped<VerificationOrchestrator>();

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

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("ExternalOnly", p => p.RequireRole("Applicant", "CorporateClient"));
    options.AddPolicy("InternalStaff", p => p.RequireRole("Verifier", "QAReviewer", "Executive", "SystemAdmin"));
    options.AddPolicy("CanVerify", p => p.RequireRole("Verifier", "SystemAdmin"));
    options.AddPolicy("CanQA", p => p.RequireRole("QAReviewer", "SystemAdmin"));
    options.AddPolicy("ExecutiveAccess", p => p.RequireRole("Executive", "SystemAdmin"));
    options.AddPolicy("AdminOnly", p => p.RequireRole("SystemAdmin"));
});

var app = builder.Build();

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

using (var scope = app.Services.CreateScope())
{
    var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<ApplicationRole>>();
    var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

    var roles = new[] { "Applicant", "CorporateClient", "Verifier", "QAReviewer", "Executive", "SystemAdmin" };

    foreach (var role in roles)
    {
        if (!await roleManager.RoleExistsAsync(role))
            await roleManager.CreateAsync(new ApplicationRole { Name = role });
    }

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
            MustChangePassword = true
        };
        
        var createResult = await userManager.CreateAsync(admin, adminPassword);
        if (createResult.Succeeded)
        {
            await userManager.AddToRoleAsync(admin, "SystemAdmin");
        }
    }
}

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

app.Run();