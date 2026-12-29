# Pengu

Pengu is a self-hosted multi-purpose Discord bot with a web interface.

> [!NOTE]
> Pengu is in early development. So far it contains the foundation: a bot with a `/ping` command and a start page that shows the state of the bot.

## Technology

- .NET 11, ASP.NET Core
- Blazor Web App with server interactivity
- PostgreSQL with Entity Framework Core
- [Discord.Net](https://github.com/discord-net/Discord.Net) with slash commands
- Docker image published to GitHub Container Registry

The bot and the web interface run in one application.

## Documentation

- [Project concept](docs/concept.md): scope, architecture and domain rules
- [Discord application](docs/discord.md): create the bot, token, invitation
- [Operations](docs/operations.md): container, configuration, database, backup, health and updates

## Development

The application needs a PostgreSQL database, for example a local container:

```shell
docker run --name pengu-database -d -p 127.0.0.1:5432:5432 -e POSTGRES_DB=pengu -e POSTGRES_USER=pengu -e POSTGRES_PASSWORD=pengu postgres:18
dotnet user-secrets set "ConnectionStrings:Database" "Host=localhost;Database=pengu;Username=pengu;Password=pengu" --project src/Pengu
dotnet user-secrets set "Discord:Token" "<token>" --project src/Pengu
dotnet run --project src/Pengu
```

The web interface is available at `http://localhost:5090`. The database is required; the schema is created on startup. Without a token the application starts as well, but the bot stays offline.

## Contributing

Development conventions for contributors and coding agents are described in [AGENTS.md](AGENTS.md).

## License

Pengu is licensed under the [MIT License](LICENSE).
