using Plenum.Edge;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddOptions<EdgeOptions>().BindConfiguration("Edge").ValidateDataAnnotations().ValidateOnStart();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<Outbox>();
builder.Services.AddSingleton<IBuildingNetwork, BacnetNetwork>();
builder.Services.AddSingleton<ICloud, IotHubCloud>();
builder.Services.AddSingleton<Poller>();
builder.Services.AddHostedService(services => services.GetRequiredService<Poller>());
builder.Services.AddHostedService<Sender>();
await builder.Build().RunAsync();
