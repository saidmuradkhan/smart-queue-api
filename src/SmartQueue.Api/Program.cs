using Microsoft.EntityFrameworkCore;
using Scalar.AspNetCore;
using SmartQueue.Api.Data;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddOpenApi();

// The connection string is read when the DbContext is created, so tests can override it.
builder.Services.AddDbContext<AppDbContext>((sp, options) =>
    options.UseSqlite(sp.GetRequiredService<IConfiguration>().GetConnectionString("Default")));

var app = builder.Build();

// Creates the database file and applies migrations on startup.
using (var scope = app.Services.CreateScope())
{
    scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.Migrate();
}

app.MapOpenApi();
app.MapScalarApiReference(o => o.WithTitle("Smart Queue API"));
app.MapGet("/", () => Results.Redirect("/scalar")).ExcludeFromDescription();

app.MapControllers();

app.Run();

public partial class Program;
