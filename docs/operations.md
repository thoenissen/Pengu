# Operations

This guide describes how to run Pengu with Docker behind a reverse proxy.

## Configuration

All settings are required. Without one of them, the application stops and names every missing variable.

| Variable | Required | Purpose |
|---|---|---|
| `ConnectionStrings__Database` | yes | PostgreSQL connection string, for example `Host=database;Database=pengu;Username=pengu;Password=<password>`. |
| `Discord__Token` | yes | Token of the bot, see [discord.md](discord.md) |
| `Discord__ServerId` | yes | ID of the Discord server, see [discord.md](discord.md#copy-the-server-id) |
| `Discord__ClientSecret` | yes | OAuth2 client secret for the sign-in, see [discord.md](discord.md#set-up-the-sign-in) |

The credentials of the Twitch application are not environment variables. An administrator enters the client ID and the client secret on the *Settings* page of the web interface; they apply without a restart. [twitch.md](twitch.md) describes how to create the application.

## Container

```yaml
services:
  pengu:
    image: ghcr.io/thoenissen/pengu:latest
    container_name: pengu
    restart: unless-stopped
    environment:
      ConnectionStrings__Database: "Host=database;Database=pengu;Username=pengu;Password=${PENGU_DATABASE_PASSWORD}"
      Discord__Token: "${PENGU_DISCORD_TOKEN}"
      Discord__ServerId: "${PENGU_DISCORD_SERVER_ID}"
      Discord__ClientSecret: "${PENGU_DISCORD_CLIENT_SECRET}"
    networks:
      - database
      - proxy

  database:
    image: postgres:18
    restart: unless-stopped
    environment:
      POSTGRES_DB: pengu
      POSTGRES_USER: pengu
      POSTGRES_PASSWORD: "${PENGU_DATABASE_PASSWORD}"
    volumes:
      - database:/var/lib/postgresql
    networks:
      - database

volumes:
  database:

networks:
  database:
  proxy:
    external: true
```

Put the token, the server ID, the client secret and the database password into an `.env` file next to the Compose file and restrict access to that file. Use only letters and digits in the password, because other characters can have a special meaning in the connection string.

- The container listens on port `8080`, runs as a non-root user and contains no shell.
- Run exactly one instance per token.
- The container needs outgoing connections to Discord and, for the Twitch notifications, to `id.twitch.tv`, `api.twitch.tv` and `eventsub.wss.twitch.tv` (WebSocket). It also connects to `static-cdn.jtvnw.net` to check whether the images of an announcement exist; without this connection, the messages contain no images. Twitch needs no access to the container.

## Database

Pengu creates and updates its schema on startup, before the bot and the web interface start.

- While the database is not reachable, Pengu waits, logs a warning after every failed attempt and tries again five seconds later. It does not listen on its port until the schema is complete.
- A wrong password or a malformed connection string stops the application, because waiting does not fix it.

### Backup

```shell
docker compose exec -T database pg_dump -U pengu -Fc pengu > pengu.dump
```

Create a backup before every update. It contains the encrypted settings together with the unencrypted Data Protection keys that decrypt them, so protect it like a secret.

### Restore

This replaces the current database with the backup:

```shell
docker compose stop pengu
docker compose exec -T database dropdb -U pengu --force pengu
docker compose exec -T database createdb -U pengu pengu
docker compose exec -T database pg_restore -U pengu -d pengu --exit-on-error < pengu.dump
docker compose start pengu
```

A backup of an older version works as well; Pengu updates its schema on startup.

## Reverse proxy

- Forward the domain, for example `pengu.example.com`, to port `8080` and terminate TLS in the proxy.
- Forward WebSocket connections; interactive components use them.
- Forward the original scheme and host as `X-Forwarded-Proto` and `X-Forwarded-Host`. Pengu builds the redirect address of the sign-in from them, and Discord rejects an address that is not registered.
- Pengu trusts the `X-Forwarded-*` headers of any proxy, so do not expose its port to the internet directly.

## Access

Only the owner and members with the *Administrator* permission on the configured server can use the web interface. A sign-in ends after 14 days without use. Somebody who loses the permission loses access within five minutes.

While Discord is not reachable, nobody can sign in, and signed-in administrators lose access after a few minutes, because their permission cannot be checked.

## Health and logs

- `GET /health` answers `200` while the web application runs and the database is reachable, and `503` when the database is lost. It does not cover the connections to Discord and Twitch; the overview page shows their states.
- Until the database is reachable for the first time after a start, the port is closed, so the reverse proxy answers with its own error, usually `502`.
- Logs are written to the console as structured JSON.

## Updates

Create a [backup](#backup) first.

```shell
docker compose pull
docker compose up -d
```

`latest` follows `main`. Pin a version tag to update deliberately.
