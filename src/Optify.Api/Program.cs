using Microsoft.EntityFrameworkCore;
using Optify.Modules.Case.Infrastructure;
using Optify.Modules.Hub.Infrastructure;
using Optify.Modules.Spokes.Infrastructure;
using Optify.Shared.States;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();

var cs = builder.Configuration.GetConnectionString("DefaultConnection");

builder.Services.AddDbContext<CaseDbContext>(o => o.UseSqlServer(cs));
builder.Services.AddDbContext<HubDbContext>(o => o.UseSqlServer(cs));
builder.Services.AddDbContext<SpokeDbContext>(o => o.UseSqlServer(cs));

// Load state catalog at startup
builder.Services.AddSingleton<StateCatalog>(sp =>
{
    using var scope = sp.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<CaseDbContext>();
    var states = db.CaseStates.Where(s => s.IsActive).Select(s => new StateDefinition
    {
        StateId = s.StateId,
        StateCode = s.StateCode,
        DisplayNameEn = s.DisplayNameEn,
        DisplayNameAr = s.DisplayNameAr,
        IsTerminal = s.IsTerminal,
        DisplayOrder = s.DisplayOrder,
        Level = Enum.Parse<StateLevel>(s.Level, ignoreCase: true)
    }).ToList();
    var transitions = db.CaseStateTransitions
        .Select(t => new ValueTuple<byte, byte>(t.FromStateId, t.ToStateId))
        .ToList();
    return new StateCatalog(states, transitions);
});

var app = builder.Build();
app.MapControllers();
app.Run();