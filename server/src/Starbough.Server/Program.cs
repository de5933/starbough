using Starbough.Server.Hosting;
using Starbough.Server.Networking;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<SimulationOptions>(builder.Configuration.GetSection("Simulation"));
builder.Services.AddSingleton<ConnectionRegistry>();
builder.Services.AddSingleton<SimulationHost>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<SimulationHost>());

var app = builder.Build();

app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(15) });

app.MapGet("/health", (SimulationHost sim, ConnectionRegistry connections) =>
    Results.Ok(new { status = "ok", tick = sim.Host.Clock.Tick, clients = connections.Count }));

app.Map("/ws", WebSocketEndpoint.HandleAsync);

app.Run();

/// <summary>Exposed for WebApplicationFactory in integration tests.</summary>
public partial class Program;
