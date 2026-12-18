using Chat.HistoryWorker;
using Chat.Infrastructure.Messaging;
using Chat.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

var builder = Host.CreateApplicationBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("ChatDb")
    ?? throw new InvalidOperationException("ConnectionStrings:ChatDb is required.");

builder.Services.AddDbContext<ChatDbContext>(opt => opt.UseNpgsql(connectionString));
builder.Services.Configure<RabbitMqOptions>(builder.Configuration.GetSection(RabbitMqOptions.SectionName));
builder.Services.AddHostedService<HistoryConsumerWorker>();

var host = builder.Build();
host.Run();
