using Azure.Data.Tables;
using Azure.Messaging.EventHubs.Primitives;
using Azure.Storage.Blobs;
using Microsoft.Extensions.Options;
using MongoDB.Driver;
using Plenum.Data;
using Plenum.Ingest;

var builder = Host.CreateApplicationBuilder(args);
string Connection(string name) => builder.Configuration.GetConnectionString(name)
    ?? throw new InvalidOperationException($"ConnectionStrings:{name} is missing.");

builder.Services.AddOptions<IngestOptions>().BindConfiguration("Ingest");
builder.Services.AddOptions<ComfortOptions>().BindConfiguration("Comfort").ValidateDataAnnotations().ValidateOnStart();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(new TelemetryStore(new TableServiceClient(Connection("Storage"))));
builder.Services.AddSingleton(new StateStore(new MongoClient(Connection("Mongo")).GetDatabase("plenum")));
builder.Services.AddSingleton(new AlarmStore(Connection("Sql")));
builder.Services.AddSingleton(new GatewayDirectory(Connection("Sql"), TimeProvider.System));
builder.Services.AddSingleton(new BlobContainerClient(Connection("Storage"), "checkpoints"));
builder.Services.AddSingleton<MessageHandler>();
builder.Services.AddSingleton(services => new EventReader(
    new BlobCheckpointStore(services.GetRequiredService<BlobContainerClient>()), Connection("EventHub"),
    services.GetRequiredService<IOptions<IngestOptions>>(), services.GetRequiredService<MessageHandler>(),
    services.GetRequiredService<ILogger<EventReader>>()));
builder.Services.AddHostedService<IngestService>();
builder.Services.AddHostedService<OfflineMonitor>();
await builder.Build().RunAsync();
